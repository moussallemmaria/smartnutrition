-- FR-077 System Administration, Part 5: account suspension fields on Users (BR-108, BR-110).
-- Docs/implementation/system-administration-fr077.md (to be written after verification).
--
-- Deployment order (isolated project oyfkgluxjnflnppkijyb only, never the shared or production project):
--   1. Stop the API and the background workers. This script refuses while any session of smartnutrition_trusted
--      or smartnutrition_api is connected.
--   2. Run this script once as the database owner (postgres) with psql -v ON_ERROR_STOP=1. It is one transaction:
--      either everything below is applied, or nothing is.
--   3. Start the FR-077 API build. This API build must not run without this schema: its EF model maps the three new
--      Users columns, so every query of Users fails until they exist.
-- Re-running the script after a successful application changes nothing and passes its checks again; existing
-- suspensions are kept (ADD COLUMN IF NOT EXISTS, constraints added only when missing).
--
-- Preconditions (checked first; on any failure nothing is changed):
--   - public.is_trusted_backend(), public.session_actor_user_id() and public."Users" exist;
--   - users_protect_role (protect_user_role) is installed and enabled. It is not changed by this script;
--   - the FR-077 audit log (Scripts/ApplyAdminAuditLog.sql) is installed with both triggers ENABLE ALWAYS. It is
--     not changed by this script, and its rows are verified unchanged.
--
-- What it does:
--   1. Users gains AccountStatus (Active or Suspended, NOT NULL, default Active: every existing account becomes
--      Active without any other value changing), SuspendedAt and SuspendedByUserID (references Users, RESTRICT).
--      CK_Users_Suspension: Suspended always carries both, Active carries neither. Indexes on AccountStatus and on
--      SuspendedByUserID.
--   2. protect_user_account_status (SECURITY DEFINER, fixed search_path), trigger users_protect_account_status,
--      ENABLE ALWAYS (it also fires under session_replication_role = replica):
--        INSERT: every new account starts Active, with no suspension values, for every login;
--        UPDATE that changes any of the three fields: only the trusted backend, for a declared actor
--        (smartnutrition.actor_user_id, actor_role Admin) whose stored role is Admin; the role and UserID must not
--        change in the same statement; Suspended -> Suspended may not rewrite the suspension values. Suspending
--        sets SuspendedAt := now() and SuspendedByUserID := the declared actor (client values are ignored);
--        reactivating clears both. A user, including one updating their own row, can never change them.
--      Self-suspension and the last active Admin are enforced in FR-077 Part 6.
--   3. EXECUTE on the function is revoked from PUBLIC and every client and API role. Users privileges and
--      row-level security policies are not changed.
--   4. Verifies the result: every existing Users value unchanged, every existing account Active, the audit log and
--      its triggers unchanged, protect_user_role unchanged.
-- It does not change any FR-068 to FR-077 Part 1 object or __EFMigrationsHistory. No row is created.
-- Rollback: Scripts/RollbackUserAccountSuspension.sql.
--
-- Remaining limitation (as for the audit log): the table owner can still alter or drop the schema itself (for
-- example DISABLE TRIGGER or DROP COLUMN), and a superuser can bypass any trigger. The migration guard and this
-- script's verification detect a trigger that is missing or no longer ENABLE ALWAYS.

BEGIN;

SET LOCAL lock_timeout = '10s';

-- 0a. The API and the workers must be stopped.
DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr077 suspension: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
END
$api_stopped$;

-- 0b. Preconditions.
DO $preconditions$
DECLARE
    problems text := '';
BEGIN
    IF to_regprocedure('public.is_trusted_backend()') IS NULL THEN problems := problems || 'is_trusted_backend(); '; END IF;
    IF to_regprocedure('public.session_actor_user_id()') IS NULL THEN problems := problems || 'session_actor_user_id(); '; END IF;
    IF to_regclass('public."Users"') IS NULL THEN problems := problems || 'Users; '; END IF;
    IF to_regprocedure('public.protect_user_role()') IS NULL OR NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'users_protect_role' AND tgrelid = 'public."Users"'::regclass
          AND tgfoid = 'public.protect_user_role()'::regprocedure AND tgenabled = 'O' AND NOT tgisinternal
    ) THEN
        problems := problems || 'trigger users_protect_role; ';
    END IF;
    IF to_regclass('public."AdminAuditLog"') IS NULL
       OR (SELECT count(*) FROM pg_trigger
           WHERE tgrelid = to_regclass('public."AdminAuditLog"') AND NOT tgisinternal AND tgenabled = 'A'
             AND tgname IN ('admin_audit_log_protect', 'admin_audit_log_no_truncate')) <> 2 THEN
        problems := problems || 'FR-077 audit log with ENABLE ALWAYS triggers (Scripts/ApplyAdminAuditLog.sql); ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 suspension: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

-- 0c. Fingerprints of everything that must not change, computed under the locks before any change.
LOCK TABLE public."Users" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."AdminAuditLog" IN SHARE MODE;
CREATE TEMP TABLE fr077_suspension_before ON COMMIT DROP AS
SELECT
    -- The original Users values only, so the hash is comparable before and after the new columns exist.
    (SELECT md5(coalesce(string_agg(jsonb_build_object(
         'UserID', u."UserID", 'FullName', u."FullName", 'Email', u."Email", 'Role', u."Role", 'CreatedAt', u."CreatedAt")::text,
         ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT count(*) FROM public."Users") AS user_count,
    (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
     FROM pg_proc AS p
     WHERE p.pronamespace = 'public'::regnamespace
       AND p.proname IN ('protect_user_role', 'is_trusted_backend', 'session_actor_user_id',
                         'protect_admin_audit_entry', 'admin_audit_has_sensitive_key')) AS function_hash,
    (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) AS users_acl,
    (SELECT md5(coalesce(string_agg(format('%s:%s:%s:%s', polname, polcmd, pg_get_expr(polqual, polrelid), pg_get_expr(polwithcheck, polrelid)), ',' ORDER BY polname), ''))
     FROM pg_policy WHERE polrelid = 'public."Users"'::regclass) AS users_policies,
    (SELECT count(*) FROM public."AdminAuditLog") AS audit_count,
    (SELECT md5(coalesce(string_agg(to_jsonb(entry)::text, ',' ORDER BY entry."AuditEntryID"), '')) FROM public."AdminAuditLog" AS entry) AS audit_hash;

-- A re-run keeps existing suspensions: fingerprint them when the columns already exist.
CREATE TEMP TABLE fr077_suspension_state_before (state_hash text NOT NULL) ON COMMIT DROP;
DO $state_before$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'AccountStatus') THEN
        EXECUTE 'INSERT INTO fr077_suspension_state_before SELECT md5(coalesce(string_agg(format(''%s:%s:%s:%s'', '
             || 'u."UserID", u."AccountStatus", u."SuspendedAt", u."SuspendedByUserID"), '','' ORDER BY u."UserID"), '''')) '
             || 'FROM public."Users" AS u';
    END IF;
END
$state_before$;

-- 1. Columns, constraints and indexes.
ALTER TABLE public."Users" ADD COLUMN IF NOT EXISTS "AccountStatus" character varying(20) NOT NULL DEFAULT 'Active';
ALTER TABLE public."Users" ADD COLUMN IF NOT EXISTS "SuspendedAt" timestamp with time zone NULL;
ALTER TABLE public."Users" ADD COLUMN IF NOT EXISTS "SuspendedByUserID" uuid NULL;

DO $constraints$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."Users"'::regclass AND conname = 'CK_Users_AccountStatus') THEN
        ALTER TABLE public."Users" ADD CONSTRAINT "CK_Users_AccountStatus"
            CHECK ("AccountStatus" IN ('Active', 'Suspended'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."Users"'::regclass AND conname = 'CK_Users_Suspension') THEN
        ALTER TABLE public."Users" ADD CONSTRAINT "CK_Users_Suspension"
            CHECK (("AccountStatus" = 'Active' AND "SuspendedAt" IS NULL AND "SuspendedByUserID" IS NULL)
                OR ("AccountStatus" = 'Suspended' AND "SuspendedAt" IS NOT NULL AND "SuspendedByUserID" IS NOT NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."Users"'::regclass AND conname = 'FK_Users_Users_SuspendedByUserID') THEN
        ALTER TABLE public."Users" ADD CONSTRAINT "FK_Users_Users_SuspendedByUserID"
            FOREIGN KEY ("SuspendedByUserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT;
    END IF;
END
$constraints$;

CREATE INDEX IF NOT EXISTS "IX_Users_AccountStatus" ON public."Users" ("AccountStatus");
CREATE INDEX IF NOT EXISTS "IX_Users_SuspendedByUserID" ON public."Users" ("SuspendedByUserID");

-- 2. Protection.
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

DROP TRIGGER IF EXISTS users_protect_account_status ON public."Users";
CREATE TRIGGER users_protect_account_status
    BEFORE INSERT OR UPDATE ON public."Users"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_user_account_status();

-- Fire even under session_replication_role = replica (an ordinary trigger is skipped in that mode).
ALTER TABLE public."Users" ENABLE ALWAYS TRIGGER users_protect_account_status;

-- 3. Privileges: the function only; Users privileges and policies are unchanged.
REVOKE ALL ON FUNCTION public.protect_user_account_status() FROM PUBLIC;
DO $revoke_clients$
DECLARE
    client_role text;
BEGIN
    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_user_account_status() FROM %I', client_role);
    END LOOP;
END
$revoke_clients$;

-- 4. Verification.
DO $verify$
DECLARE
    problems text := '';
    before record;
    state_before text;
    expected record;
    client_role text;
BEGIN
    SELECT * INTO before FROM fr077_suspension_before;
    SELECT state_hash INTO state_before FROM fr077_suspension_state_before;

    FOR expected IN
        SELECT * FROM (VALUES
            ('AccountStatus', 'character varying', 'NO', 20, '''Active''::character varying'),
            ('SuspendedAt', 'timestamp with time zone', 'YES', NULL, NULL),
            ('SuspendedByUserID', 'uuid', 'YES', NULL, NULL)
        ) AS item(column_name, data_type, is_nullable, max_length, column_default)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM information_schema.columns AS c
            WHERE c.table_schema = 'public' AND c.table_name = 'Users'
              AND c.column_name = expected.column_name AND c.data_type = expected.data_type
              AND c.is_nullable = expected.is_nullable
              AND c.character_maximum_length IS NOT DISTINCT FROM expected.max_length
              AND c.column_default IS NOT DISTINCT FROM expected.column_default
        ) THEN
            problems := problems || format('column %s; ', expected.column_name);
        END IF;
    END LOOP;

    FOR expected IN
        SELECT * FROM (VALUES ('CK_Users_AccountStatus'), ('CK_Users_Suspension'), ('FK_Users_Users_SuspendedByUserID')) AS item(name)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_constraint
            WHERE conname = expected.name AND conrelid = 'public."Users"'::regclass AND convalidated
        ) THEN
            problems := problems || format('constraint %s; ', expected.name);
        END IF;
    END LOOP;
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_Users_Users_SuspendedByUserID' AND confdeltype = 'r' AND confrelid = 'public."Users"'::regclass
    ) THEN
        problems := problems || 'FK_Users_Users_SuspendedByUserID must be ON DELETE RESTRICT; ';
    END IF;

    IF to_regclass('public."IX_Users_AccountStatus"') IS NULL THEN problems := problems || 'index IX_Users_AccountStatus; '; END IF;
    IF to_regclass('public."IX_Users_SuspendedByUserID"') IS NULL THEN problems := problems || 'index IX_Users_SuspendedByUserID; '; END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_proc
        WHERE pronamespace = 'public'::regnamespace AND proname = 'protect_user_account_status'
          AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
    ) THEN
        problems := problems || 'function protect_user_account_status; ';
    END IF;

    -- The new trigger is ENABLE ALWAYS; the existing ones keep their state.
    FOR expected IN
        SELECT * FROM (VALUES
            ('users_protect_account_status', 'public."Users"', 'public.protect_user_account_status()', 'A'),
            ('users_protect_role', 'public."Users"', 'public.protect_user_role()', 'O'),
            ('admin_audit_log_protect', 'public."AdminAuditLog"', 'public.protect_admin_audit_entry()', 'A'),
            ('admin_audit_log_no_truncate', 'public."AdminAuditLog"', 'public.protect_admin_audit_entry()', 'A')
        ) AS item(name, relation, function_signature, enabled)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_trigger
            WHERE tgname = expected.name AND tgrelid = to_regclass(expected.relation)
              AND tgfoid = to_regprocedure(expected.function_signature) AND tgenabled = expected.enabled AND NOT tgisinternal
        ) THEN
            problems := problems || format('trigger %s (expected tgenabled %s); ', expected.name, expected.enabled);
        END IF;
    END LOOP;

    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        IF has_function_privilege(client_role, 'public.protect_user_account_status()', 'EXECUTE') THEN
            problems := problems || format('%s can execute protect_user_account_status; ', client_role);
        END IF;
    END LOOP;
    IF EXISTS (
        SELECT 1 FROM pg_attribute
        WHERE attrelid = 'public."Users"'::regclass AND attnum > 0 AND NOT attisdropped AND attacl IS NOT NULL
    ) THEN
        problems := problems || 'Users has column-level privileges; ';
    END IF;

    IF (SELECT count(*) FROM public."Users") <> before.user_count
       OR (SELECT md5(coalesce(string_agg(jsonb_build_object(
               'UserID', u."UserID", 'FullName', u."FullName", 'Email', u."Email", 'Role', u."Role", 'CreatedAt', u."CreatedAt")::text,
               ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before.user_hash THEN
        problems := problems || 'Users rows changed; ';
    END IF;
    IF state_before IS NULL THEN
        -- First installation: every existing account is Active with no suspension values.
        IF EXISTS (SELECT 1 FROM public."Users"
                   WHERE "AccountStatus" <> 'Active' OR "SuspendedAt" IS NOT NULL OR "SuspendedByUserID" IS NOT NULL) THEN
            problems := problems || 'an existing account is not Active; ';
        END IF;
    ELSIF (SELECT md5(coalesce(string_agg(format('%s:%s:%s:%s', u."UserID", u."AccountStatus", u."SuspendedAt", u."SuspendedByUserID"),
               ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> state_before THEN
        problems := problems || 'existing suspensions changed; ';
    END IF;

    IF (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
        FROM pg_proc AS p
        WHERE p.pronamespace = 'public'::regnamespace
          AND p.proname IN ('protect_user_role', 'is_trusted_backend', 'session_actor_user_id',
                            'protect_admin_audit_entry', 'admin_audit_has_sensitive_key')) <> before.function_hash THEN
        problems := problems || 'an existing protection function changed; ';
    END IF;
    IF (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) IS DISTINCT FROM before.users_acl THEN
        problems := problems || 'Users privileges changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(format('%s:%s:%s:%s', polname, polcmd, pg_get_expr(polqual, polrelid), pg_get_expr(polwithcheck, polrelid)), ',' ORDER BY polname), ''))
        FROM pg_policy WHERE polrelid = 'public."Users"'::regclass) <> before.users_policies THEN
        problems := problems || 'Users policies changed; ';
    END IF;
    IF (SELECT count(*) FROM public."AdminAuditLog") <> before.audit_count
       OR (SELECT md5(coalesce(string_agg(to_jsonb(entry)::text, ',' ORDER BY entry."AuditEntryID"), '')) FROM public."AdminAuditLog" AS entry) <> before.audit_hash THEN
        problems := problems || 'audit entries changed; ';
    END IF;

    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 suspension: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: account suspension fields and their protection are installed and verified';
END
$verify$;

COMMIT;
