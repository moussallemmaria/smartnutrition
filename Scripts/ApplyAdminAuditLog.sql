-- FR-077 System Administration, Part 1: permanent administrative audit log (BR-114).
-- Docs/implementation/system-administration-fr077.md (to be written after verification).
--
-- Deployment order (isolated project oyfkgluxjnflnppkijyb only, never the shared or production project):
--   1. Stop the API and the background workers. This script refuses while any session of smartnutrition_trusted
--      or smartnutrition_api is connected.
--   2. Run this script once as the database owner (postgres) with psql -v ON_ERROR_STOP=1. It is one transaction:
--      either everything below is applied, or nothing is.
--   3. Start the FR-077 API build. This API build must not run without this schema (its EF model maps the table).
-- Re-running the script after a successful application changes nothing and passes its checks again. Re-running it
-- over an earlier installation upgrades it in place: the table and its rows are kept (CREATE TABLE IF NOT EXISTS),
-- the functions are replaced, the two triggers are recreated, and the verification refuses if any audit row changed.
--
-- Preconditions (checked first; on any failure nothing is changed):
--   - public.is_trusted_backend(), public.session_actor_user_id() and public."Users" exist;
--   - users_protect_role (protect_user_role) is installed and enabled. It is not changed by this script.
--
-- What it does:
--   1. AdminAuditLog: one row per administrative change. ActorUserID references Users (RESTRICT). Action is a
--      lower-case dotted name (user.suspend, catalog.food.retire); ResourceType comes from a fixed list; ResourceID is
--      free text up to 100 characters (UUIDs or setting keys). BeforeValues/AfterValues are JSON objects of at most
--      16384 bytes, and at least one of them is present. Row-level security on, no policies, no client privileges:
--      only smartnutrition_trusted may SELECT and INSERT (no UPDATE, no DELETE).
--   2. admin_audit_has_sensitive_key(jsonb): true when any object key at any depth looks like a credential
--      (password, secret, token, api key, credential, authorization, service role, private key, connection string).
--   3. protect_admin_audit_entry (SECURITY DEFINER, fixed search_path) on AdminAuditLog:
--        INSERT only from the trusted backend, by a declared actor whose stored role is Admin (ActorUserID must be
--        that actor, smartnutrition.actor_role must be Admin); credential-like keys are refused; OccurredAt is set
--        by the database. UPDATE, DELETE and TRUNCATE are refused for every login, including the owner: the audit
--        history is permanent. Both triggers are ENABLE ALWAYS, so they also fire when a session sets
--        session_replication_role = replica (which the database owner may do; ordinary triggers are skipped then).
--   4. EXECUTE on both functions is revoked from PUBLIC and every client and API role.
--   5. Verifies the result and that every existing Users row and the Users privileges are unchanged.
-- It does not change protect_user_role, any FR-068 to FR-076 object, or __EFMigrationsHistory. No row is created.
-- Rollback: Scripts/RollbackAdminAuditLog.sql.
--
-- Remaining limitation (cannot be closed inside PostgreSQL): the table owner (postgres) can still change the schema
-- itself, for example ALTER TABLE ... DISABLE TRIGGER, ALTER TABLE ... ENABLE TRIGGER (back to ordinary), DROP
-- TRIGGER or DROP TABLE, and a superuser can bypass any trigger. The audit log is permanent against every data
-- operation of every login, not against schema changes by a privileged owner. Owner credentials must therefore stay
-- restricted to deployment, and FR-077's own checks (migration guard, this script's verification) detect a trigger
-- that is no longer ENABLE ALWAYS.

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
        RAISE EXCEPTION 'fr077: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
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
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

-- 0c. Fingerprints of everything that must not change, computed under the locks before any change.
LOCK TABLE public."Users" IN SHARE ROW EXCLUSIVE MODE;
-- An earlier installation's audit rows are fingerprinted too, so an upgrade provably keeps every entry.
CREATE TEMP TABLE fr077_audit_rows_before (entry_count bigint NOT NULL, entry_hash text NOT NULL) ON COMMIT DROP;
DO $audit_rows_before$
BEGIN
    IF to_regclass('public."AdminAuditLog"') IS NULL THEN
        INSERT INTO fr077_audit_rows_before VALUES (0, '');
    ELSE
        EXECUTE 'LOCK TABLE public."AdminAuditLog" IN ACCESS EXCLUSIVE MODE';
        EXECUTE 'INSERT INTO fr077_audit_rows_before SELECT count(*), '
             || 'md5(coalesce(string_agg(to_jsonb(entry)::text, '','' ORDER BY entry."AuditEntryID"), '''')) '
             || 'FROM public."AdminAuditLog" AS entry';
    END IF;
END
$audit_rows_before$;
CREATE TEMP TABLE fr077_audit_before ON COMMIT DROP AS
SELECT
    (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
     FROM pg_proc AS p
     WHERE p.pronamespace = 'public'::regnamespace
       AND p.proname IN ('protect_user_role', 'is_trusted_backend', 'session_actor_user_id')) AS function_hash,
    (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) AS users_acl;

-- 1. The audit table.
CREATE TABLE IF NOT EXISTS public."AdminAuditLog" (
    "AuditEntryID" uuid NOT NULL,
    "ActorUserID" uuid NOT NULL,
    "Action" character varying(80) NOT NULL,
    "ResourceType" character varying(40) NOT NULL,
    "ResourceID" character varying(100) NULL,
    "BeforeValues" jsonb NULL,
    "AfterValues" jsonb NULL,
    "OccurredAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_AdminAuditLog" PRIMARY KEY ("AuditEntryID"),
    CONSTRAINT "CK_AdminAuditLog_Action" CHECK ("Action" ~ '^[a-z]+(\.[a-z_]+){1,3}$'),
    CONSTRAINT "CK_AdminAuditLog_ResourceType" CHECK (
        "ResourceType" IN ('User', 'Clinic', 'Food', 'Meal', 'Restaurant', 'RestaurantDish', 'PlatformSetting')),
    CONSTRAINT "CK_AdminAuditLog_Values" CHECK (
        ("BeforeValues" IS NOT NULL OR "AfterValues" IS NOT NULL)
        AND ("BeforeValues" IS NULL OR (jsonb_typeof("BeforeValues") = 'object' AND octet_length("BeforeValues"::text) <= 16384))
        AND ("AfterValues" IS NULL OR (jsonb_typeof("AfterValues") = 'object' AND octet_length("AfterValues"::text) <= 16384))),
    CONSTRAINT "FK_AdminAuditLog_Users_ActorUserID" FOREIGN KEY ("ActorUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
);

CREATE INDEX IF NOT EXISTS "IX_AdminAuditLog_OccurredAt"
    ON public."AdminAuditLog" ("OccurredAt");
CREATE INDEX IF NOT EXISTS "IX_AdminAuditLog_ActorUserID_OccurredAt"
    ON public."AdminAuditLog" ("ActorUserID", "OccurredAt");
CREATE INDEX IF NOT EXISTS "IX_AdminAuditLog_ResourceType_ResourceID_OccurredAt"
    ON public."AdminAuditLog" ("ResourceType", "ResourceID", "OccurredAt");

-- 2. Credential-like keys at any depth (BR-114: no passwords, tokens or credentials in the audit trail).
CREATE OR REPLACE FUNCTION public.admin_audit_has_sensitive_key(value jsonb)
RETURNS boolean
LANGUAGE sql
IMMUTABLE
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT value IS NOT NULL AND EXISTS (
        SELECT 1
        FROM jsonb_path_query(value, 'strict $.**') AS node
        CROSS JOIN LATERAL jsonb_object_keys(CASE WHEN jsonb_typeof(node) = 'object' THEN node ELSE '{}'::jsonb END) AS key
        WHERE lower(key) ~ '(password|passwd|secret|token|api[_-]?key|credential|authorization|service[_-]?role|private[_-]?key|connection[_-]?string)'
    );
$$;

-- 3. Audit protection.
CREATE OR REPLACE FUNCTION public.protect_admin_audit_entry()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    actor uuid;
BEGIN
    IF TG_OP IN ('UPDATE', 'DELETE', 'TRUNCATE') THEN
        RAISE EXCEPTION 'admin_audit_log_is_permanent';
    END IF;

    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'admin_audit_log_requires_trusted_backend';
    END IF;

    actor := public.session_actor_user_id();
    IF actor IS NULL
       OR current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'
       OR NEW."ActorUserID" IS DISTINCT FROM actor
       OR NOT EXISTS (SELECT 1 FROM public."Users" AS account WHERE account."UserID" = actor AND account."Role" = 'Admin') THEN
        RAISE EXCEPTION 'admin_audit_log_requires_system_administrator';
    END IF;

    IF public.admin_audit_has_sensitive_key(NEW."BeforeValues") OR public.admin_audit_has_sensitive_key(NEW."AfterValues") THEN
        RAISE EXCEPTION 'admin_audit_log_sensitive_value';
    END IF;

    NEW."OccurredAt" := now();
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS admin_audit_log_protect ON public."AdminAuditLog";
CREATE TRIGGER admin_audit_log_protect
    BEFORE INSERT OR UPDATE OR DELETE ON public."AdminAuditLog"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_admin_audit_entry();

DROP TRIGGER IF EXISTS admin_audit_log_no_truncate ON public."AdminAuditLog";
CREATE TRIGGER admin_audit_log_no_truncate
    BEFORE TRUNCATE ON public."AdminAuditLog"
    FOR EACH STATEMENT
    EXECUTE FUNCTION public.protect_admin_audit_entry();

-- Fire even under session_replication_role = replica (an ordinary trigger is skipped in that mode).
ALTER TABLE public."AdminAuditLog" ENABLE ALWAYS TRIGGER admin_audit_log_protect;
ALTER TABLE public."AdminAuditLog" ENABLE ALWAYS TRIGGER admin_audit_log_no_truncate;

-- 4. Privileges.
ALTER TABLE public."AdminAuditLog" ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public."AdminAuditLog" FROM PUBLIC;
REVOKE ALL ON FUNCTION public.protect_admin_audit_entry() FROM PUBLIC;
REVOKE ALL ON FUNCTION public.admin_audit_has_sensitive_key(jsonb) FROM PUBLIC;
DO $revoke_clients$
DECLARE
    client_role text;
BEGIN
    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        EXECUTE format('REVOKE ALL ON TABLE public."AdminAuditLog" FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_admin_audit_entry() FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.admin_audit_has_sensitive_key(jsonb) FROM %I', client_role);
    END LOOP;
END
$revoke_clients$;
GRANT SELECT, INSERT ON TABLE public."AdminAuditLog" TO smartnutrition_trusted;

-- 5. Verification.
DO $verify$
DECLARE
    problems text := '';
    before record;
    audit_before record;
    expected record;
    client_role text;
    privilege text;
BEGIN
    SELECT * INTO before FROM fr077_audit_before;
    SELECT * INTO audit_before FROM fr077_audit_rows_before;

    -- The audit triggers must be ENABLE ALWAYS ('A'); users_protect_role is unchanged (ordinary, 'O').
    FOR expected IN
        SELECT * FROM (VALUES
            ('admin_audit_log_protect', 'public."AdminAuditLog"', 'public.protect_admin_audit_entry()', 'A'),
            ('admin_audit_log_no_truncate', 'public."AdminAuditLog"', 'public.protect_admin_audit_entry()', 'A'),
            ('users_protect_role', 'public."Users"', 'public.protect_user_role()', 'O')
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

    IF (SELECT count(*) FROM public."AdminAuditLog") <> audit_before.entry_count
       OR (audit_before.entry_count > 0 AND (
           SELECT md5(coalesce(string_agg(to_jsonb(entry)::text, ',' ORDER BY entry."AuditEntryID"), ''))
           FROM public."AdminAuditLog" AS entry) <> audit_before.entry_hash) THEN
        problems := problems || 'existing audit entries changed; ';
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_proc
        WHERE pronamespace = 'public'::regnamespace AND proname = 'protect_admin_audit_entry'
          AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
    ) THEN
        problems := problems || 'function protect_admin_audit_entry; ';
    END IF;
    IF to_regprocedure('public.admin_audit_has_sensitive_key(jsonb)') IS NULL THEN
        problems := problems || 'function admin_audit_has_sensitive_key; ';
    END IF;

    -- The credential check must catch nested keys and leave ordinary values alone.
    IF NOT public.admin_audit_has_sensitive_key('{"settings": {"ApiKey": "x"}}'::jsonb)
       OR NOT public.admin_audit_has_sensitive_key('{"items": [{"access_token": "x"}]}'::jsonb)
       OR public.admin_audit_has_sensitive_key('{"status": "Suspended", "name": "Clinic A"}'::jsonb)
       OR public.admin_audit_has_sensitive_key(NULL) THEN
        problems := problems || 'admin_audit_has_sensitive_key behaviour; ';
    END IF;

    FOR expected IN
        SELECT * FROM (VALUES ('PK_AdminAuditLog'), ('CK_AdminAuditLog_Action'), ('CK_AdminAuditLog_ResourceType'),
            ('CK_AdminAuditLog_Values'), ('FK_AdminAuditLog_Users_ActorUserID')) AS item(name)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_constraint
            WHERE conname = expected.name AND conrelid = 'public."AdminAuditLog"'::regclass AND convalidated
        ) THEN
            problems := problems || format('constraint %s; ', expected.name);
        END IF;
    END LOOP;

    FOR expected IN
        SELECT * FROM (VALUES ('IX_AdminAuditLog_OccurredAt'), ('IX_AdminAuditLog_ActorUserID_OccurredAt'),
            ('IX_AdminAuditLog_ResourceType_ResourceID_OccurredAt')) AS item(name)
    LOOP
        IF to_regclass(format('public.%I', expected.name)) IS NULL THEN
            problems := problems || format('index %s; ', expected.name);
        END IF;
    END LOOP;

    IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."AdminAuditLog"'::regclass)
       OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."AdminAuditLog"'::regclass) THEN
        problems := problems || 'row-level security or policies; ';
    END IF;

    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER'] LOOP
            IF has_table_privilege(client_role, 'public."AdminAuditLog"', privilege)
               <> (client_role = 'smartnutrition_trusted' AND privilege IN ('SELECT', 'INSERT')) THEN
                problems := problems || format('%s %s on AdminAuditLog; ', client_role, privilege);
            END IF;
        END LOOP;
        IF has_function_privilege(client_role, 'public.protect_admin_audit_entry()', 'EXECUTE')
           OR has_function_privilege(client_role, 'public.admin_audit_has_sensitive_key(jsonb)', 'EXECUTE') THEN
            problems := problems || format('%s can execute an FR-077 audit function; ', client_role);
        END IF;
    END LOOP;

    IF (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before.user_hash THEN
        problems := problems || 'Users rows changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
        FROM pg_proc AS p
        WHERE p.pronamespace = 'public'::regnamespace
          AND p.proname IN ('protect_user_role', 'is_trusted_backend', 'session_actor_user_id')) <> before.function_hash THEN
        problems := problems || 'an existing protection function changed; ';
    END IF;
    IF (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) IS DISTINCT FROM before.users_acl THEN
        problems := problems || 'Users privileges changed; ';
    END IF;

    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: AdminAuditLog and its protections are installed and verified';
END
$verify$;

COMMIT;
