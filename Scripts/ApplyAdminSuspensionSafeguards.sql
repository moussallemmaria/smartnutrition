-- FR-077 System Administration, Part 6A: self-suspension and last-active-Admin protection (database level).
-- Docs/implementation/system-administration-fr077.md (to be written after verification).
--
-- Deployment order (isolated project oyfkgluxjnflnppkijyb only, never the shared or production project):
--   1. Stop the API and the background workers (refused while a session of smartnutrition_trusted or
--      smartnutrition_api is connected).
--   2. Run this script once as the database owner (postgres) with psql -v ON_ERROR_STOP=1. One transaction.
-- Requires Scripts/ApplyUserAccountSuspension.sql (FR-077 Part 5). Re-running it changes nothing.
--
-- What it does: replaces only the body of public.protect_user_account_status() (CREATE OR REPLACE keeps the
-- function, its privileges and the ENABLE ALWAYS trigger users_protect_account_status). The new body adds:
--   - the declared actor must be an *active* System Administrator (a suspended Admin cannot act);
--   - account_cannot_suspend_self: an administrator never suspends their own account;
--   - account_last_active_admin: suspending an Admin is refused when no other active Admin would remain.
--     Admin suspensions are serialized with pg_advisory_xact_lock(770601) (the same key the API service takes) and
--     the other active Admin rows are locked FOR UPDATE, so two concurrent requests cannot leave zero active Admins.
-- Everything else is unchanged: reactivation, the database-set time and administrator, the role rule, new accounts
-- starting Active, every Users row, the audit log, protect_user_role, privileges, policies and every trigger.
-- No row is created or changed. Rollback: Scripts/RollbackAdminSuspensionSafeguards.sql (restores the Part 5 body).
-- Not covered here (BR-107: the API changes no roles): a role change or account deletion of the last Admin.

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr077 6a: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
END
$api_stopped$;

DO $preconditions$
DECLARE
    problems text := '';
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'AccountStatus') THEN
        problems := problems || 'Users.AccountStatus (Scripts/ApplyUserAccountSuspension.sql); ';
    END IF;
    IF to_regprocedure('public.protect_user_account_status()') IS NULL OR NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'users_protect_account_status' AND tgrelid = 'public."Users"'::regclass
          AND tgfoid = 'public.protect_user_account_status()'::regprocedure AND tgenabled = 'A' AND NOT tgisinternal
    ) THEN
        problems := problems || 'trigger users_protect_account_status (ENABLE ALWAYS); ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 6a: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

-- Writes to Users wait until this transaction ends.
LOCK TABLE public."Users" IN SHARE ROW EXCLUSIVE MODE;
CREATE TEMP TABLE fr077_6a_before ON COMMIT DROP AS
SELECT
    (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(e)::text, ',' ORDER BY e."AuditEntryID"), '')) FROM public."AdminAuditLog" AS e) AS audit_hash,
    (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
     FROM pg_proc AS p
     WHERE p.pronamespace = 'public'::regnamespace
       AND p.proname IN ('protect_user_role', 'is_trusted_backend', 'session_actor_user_id',
                         'protect_admin_audit_entry', 'admin_audit_has_sensitive_key')) AS function_hash,
    (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) AS users_acl,
    (SELECT string_agg(tgrelid::regclass::text || '.' || tgname || '=' || tgenabled::text, ',' ORDER BY tgrelid::regclass::text, tgname)
     FROM pg_trigger WHERE NOT tgisinternal AND tgrelid IN ('public."Users"'::regclass, 'public."AdminAuditLog"'::regclass)) AS triggers,
    (SELECT md5(coalesce(string_agg(format('%s:%s:%s:%s', polname, polcmd, pg_get_expr(polqual, polrelid), pg_get_expr(polwithcheck, polrelid)), ',' ORDER BY polname), ''))
     FROM pg_policy WHERE polrelid = 'public."Users"'::regclass) AS users_policies;

-- The protection function (CREATE OR REPLACE keeps its privileges and the trigger that uses it).
CREATE OR REPLACE FUNCTION public.protect_user_account_status()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    actor uuid;
    other_active_admins bigint;
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF NEW."AccountStatus" IS DISTINCT FROM 'Active' OR NEW."SuspendedAt" IS NOT NULL OR NEW."SuspendedByUserID" IS NOT NULL THEN
            RAISE EXCEPTION 'account_must_start_active';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW."AccountStatus" IS NOT DISTINCT FROM OLD."AccountStatus"
       AND NEW."SuspendedAt" IS NOT DISTINCT FROM OLD."SuspendedAt"
       AND NEW."SuspendedByUserID" IS NOT DISTINCT FROM OLD."SuspendedByUserID" THEN
        RETURN NEW;
    END IF;

    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'account_status_requires_trusted_backend';
    END IF;

    actor := public.session_actor_user_id();
    IF actor IS NULL
       OR current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'
       OR NOT EXISTS (SELECT 1 FROM public."Users" AS account
                      WHERE account."UserID" = actor AND account."Role" = 'Admin' AND account."AccountStatus" = 'Active') THEN
        RAISE EXCEPTION 'account_status_requires_system_administrator';
    END IF;

    IF NEW."Role" IS DISTINCT FROM OLD."Role" OR NEW."UserID" IS DISTINCT FROM OLD."UserID" THEN
        RAISE EXCEPTION 'account_status_change_must_preserve_role';
    END IF;

    IF NEW."AccountStatus" = 'Suspended' THEN
        IF OLD."AccountStatus" = 'Suspended' THEN
            RAISE EXCEPTION 'account_suspension_is_fixed';
        END IF;
        -- FR-077 Part 6A: an administrator never suspends their own account.
        IF NEW."UserID" = actor THEN
            RAISE EXCEPTION 'account_cannot_suspend_self';
        END IF;
        -- FR-077 Part 6A: at least one active System Administrator always remains. Suspensions of administrators are
        -- serialized by a transaction advisory lock, and the other active administrators are row-locked: under READ
        -- COMMITTED the count sees every committed suspension; under REPEATABLE READ or SERIALIZABLE a concurrent
        -- change to one of those rows is a serialization failure (fails closed).
        IF OLD."Role" = 'Admin' THEN
            PERFORM pg_advisory_xact_lock(770601);
            SELECT count(*) INTO other_active_admins
            FROM (
                SELECT 1 FROM public."Users" AS admin_account
                WHERE admin_account."Role" = 'Admin' AND admin_account."AccountStatus" = 'Active'
                  AND admin_account."UserID" <> NEW."UserID"
                FOR UPDATE
            ) AS locked_admins;
            IF other_active_admins = 0 THEN
                RAISE EXCEPTION 'account_last_active_admin';
            END IF;
        END IF;
        NEW."SuspendedAt" := now();
        NEW."SuspendedByUserID" := actor;
    ELSIF NEW."AccountStatus" = 'Active' THEN
        NEW."SuspendedAt" := NULL;
        NEW."SuspendedByUserID" := NULL;
    END IF;
    -- Any other status is refused by CK_Users_AccountStatus.

    RETURN NEW;
END;
$$;

DO $verify$
DECLARE
    problems text := '';
    before record;
    body text;
    client_role text;
BEGIN
    SELECT * INTO before FROM fr077_6a_before;
    SELECT prosrc INTO body FROM pg_proc WHERE oid = 'public.protect_user_account_status()'::regprocedure;
    IF position('account_cannot_suspend_self' IN body) = 0
       OR position('account_last_active_admin' IN body) = 0
       OR position('pg_advisory_xact_lock(770601)' IN body) = 0
       OR position('FOR UPDATE' IN body) = 0
       OR position('AND account."AccountStatus" = ' IN body) = 0
       OR position('account_status_requires_trusted_backend' IN body) = 0
       OR position('account_status_requires_system_administrator' IN body) = 0
       OR position('account_suspension_is_fixed' IN body) = 0
       OR position('account_status_change_must_preserve_role' IN body) = 0
       OR position('account_must_start_active' IN body) = 0 THEN
        problems := problems || 'protect_user_account_status body; ';
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_proc
        WHERE oid = 'public.protect_user_account_status()'::regprocedure
          AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
    ) THEN
        problems := problems || 'function security or search_path; ';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'users_protect_account_status' AND tgrelid = 'public."Users"'::regclass
          AND tgfoid = 'public.protect_user_account_status()'::regprocedure AND tgenabled = 'A' AND NOT tgisinternal
    ) THEN
        problems := problems || 'trigger users_protect_account_status (must stay ENABLE ALWAYS); ';
    END IF;
    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        IF has_function_privilege(client_role, 'public.protect_user_account_status()', 'EXECUTE') THEN
            problems := problems || format('%s can execute protect_user_account_status; ', client_role);
        END IF;
    END LOOP;

    IF (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before.user_hash THEN
        problems := problems || 'Users rows changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(e)::text, ',' ORDER BY e."AuditEntryID"), '')) FROM public."AdminAuditLog" AS e) <> before.audit_hash THEN
        problems := problems || 'audit entries changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
        FROM pg_proc AS p
        WHERE p.pronamespace = 'public'::regnamespace
          AND p.proname IN ('protect_user_role', 'is_trusted_backend', 'session_actor_user_id',
                            'protect_admin_audit_entry', 'admin_audit_has_sensitive_key')) <> before.function_hash THEN
        problems := problems || 'another protection function changed; ';
    END IF;
    IF (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) IS DISTINCT FROM before.users_acl THEN
        problems := problems || 'Users privileges changed; ';
    END IF;
    IF (SELECT string_agg(tgrelid::regclass::text || '.' || tgname || '=' || tgenabled::text, ',' ORDER BY tgrelid::regclass::text, tgname)
        FROM pg_trigger WHERE NOT tgisinternal AND tgrelid IN ('public."Users"'::regclass, 'public."AdminAuditLog"'::regclass)) <> before.triggers THEN
        problems := problems || 'triggers changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(format('%s:%s:%s:%s', polname, polcmd, pg_get_expr(polqual, polrelid), pg_get_expr(polwithcheck, polrelid)), ',' ORDER BY polname), ''))
        FROM pg_policy WHERE polrelid = 'public."Users"'::regclass) <> before.users_policies THEN
        problems := problems || 'Users policies changed; ';
    END IF;

    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 6a: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: self-suspension and last-active-Admin protection installed and verified';
END
$verify$;

COMMIT;
