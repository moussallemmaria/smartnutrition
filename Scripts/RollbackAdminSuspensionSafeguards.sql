-- FR-077 Part 6A rollback: restores the Part 5 body of public.protect_user_account_status() (identical to
-- Scripts/ApplyUserAccountSuspension.sql), removing the self-suspension and last-active-Admin rules. Run as the
-- database owner with psql -v ON_ERROR_STOP=1 after stopping the API, and only together with an API build without
-- Part 6A. The columns, the trigger, every Users row and the audit log are kept.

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
        RAISE EXCEPTION 'fr077 6a rollback: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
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
        RAISE EXCEPTION 'fr077 6a rollback: preconditions not met (%); nothing changed', problems;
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
       OR NOT EXISTS (SELECT 1 FROM public."Users" AS account WHERE account."UserID" = actor AND account."Role" = 'Admin') THEN
        RAISE EXCEPTION 'account_status_requires_system_administrator';
    END IF;

    IF NEW."Role" IS DISTINCT FROM OLD."Role" OR NEW."UserID" IS DISTINCT FROM OLD."UserID" THEN
        RAISE EXCEPTION 'account_status_change_must_preserve_role';
    END IF;

    IF NEW."AccountStatus" = 'Suspended' THEN
        IF OLD."AccountStatus" = 'Suspended' THEN
            RAISE EXCEPTION 'account_suspension_is_fixed';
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
    IF position('account_cannot_suspend_self' IN body) > 0
       OR position('account_last_active_admin' IN body) > 0
       OR position('account_status_requires_system_administrator' IN body) = 0 THEN
        problems := problems || 'protect_user_account_status body is not the Part 5 body; ';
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
        RAISE EXCEPTION 'fr077 6a rollback: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: Part 5 suspension protection restored';
END
$verify$;

COMMIT;
