-- FR-077 System Administration, Part 10: AI settings are written only by the audited backend.
-- Docs/implementation/system-administration-fr077.md (to be written after verification).
--
-- Deployment order (isolated project oyfkgluxjnflnppkijyb only, never the shared or production project):
--   1. Stop the API and the background workers (refused while a session of smartnutrition_trusted or
--      smartnutrition_api is connected).
--   2. Run this script once as the database owner (postgres) with psql -v ON_ERROR_STOP=1. One transaction:
--      either everything below is applied, or nothing is. Re-running it changes nothing and passes its checks again.
-- No API change is needed: AdminAiSettingsService and AiRuntimeSettings use smartnutrition_trusted (BYPASSRLS).
--
-- Why: the existing permissive policy settings_admin (FOR ALL TO authenticated, is_admin()) lets an administrator's
-- own client session write any PlatformSettings row directly, which skips AdminAiSettingsService and its
-- platform.ai.update audit entry. Decision (FR-077 Part 10): AI settings keys are never written by a client
-- session, not even an administrator's.
--
-- AI settings keys: SettingKey starting with 'ai.assistant.' or 'ai.food_photo.' (compared in lower case, so other
-- spellings of the same prefix are covered too). Keys that only look similar, such as 'ai.assistant_note.x', are
-- not AI settings keys.
--
-- What it does:
--   1. Three RESTRICTIVE policies on public."PlatformSettings", TO PUBLIC (every role that is subject to row-level
--      security). PostgreSQL combines permissive policies with OR and then requires every restrictive policy of the
--      command (AND), so these narrow settings_admin and any permissive policy added later; they grant nothing:
--        settings_ai_keys_no_client_insert  FOR INSERT  WITH CHECK  new key is not an AI key
--        settings_ai_keys_no_client_update  FOR UPDATE  USING      old key is not an AI key
--                                                       WITH CHECK new key is not an AI key
--        settings_ai_keys_no_client_delete  FOR DELETE  USING      key is not an AI key
--      So a client session cannot insert an AI key (refused), update or delete one (the row is not touched), turn an
--      unrelated key into an AI key (refused), or turn an AI key into an unrelated key (the row is not touched).
--      Reads are unchanged: settings_admin still lets an administrator read every row, other users none.
--      Logins with BYPASSRLS are not subject to policies and are unaffected: smartnutrition_trusted (the audited
--      backend and the runtime settings reader), the owner postgres and service_role.
--   2. TRUNCATE ignores row-level security, and authenticated holds TRUNCATE (GRANT ALL). Function
--      protect_ai_platform_settings_truncate (SECURITY DEFINER, fixed search_path, not executable by PUBLIC or a
--      client role) and trigger platform_settings_ai_no_truncate (BEFORE TRUNCATE, ENABLE ALWAYS) refuse TRUNCATE
--      while any AI settings key exists, for every login.
-- Unchanged: settings_admin, every PlatformSettings row, every privilege on the table, row-level security being
-- enabled (not forced), the audit log and its triggers, is_admin(), is_trusted_backend().
-- Preconditions: row-level security is enabled on PlatformSettings and its only policies are settings_admin (exactly
-- as installed by Scripts/ProposedSupabaseAuthRlsAndStorage.sql) and, on a re-run, the three policies above. Any other
-- policy stops the script: its interaction has not been reviewed.
-- Rollback: Scripts/RollbackAiSettingsWriteProtection.sql (removes exactly these objects).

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
        RAISE EXCEPTION 'fr077 10: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
END
$api_stopped$;

DO $preconditions$
DECLARE
    problems text := '';
    unexpected text;
BEGIN
    IF to_regclass('public."PlatformSettings"') IS NULL THEN
        RAISE EXCEPTION 'fr077 10: preconditions not met (table PlatformSettings); nothing changed';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass AND relrowsecurity) THEN
        problems := problems || 'row-level security is not enabled on PlatformSettings; ';
    END IF;
    IF to_regprocedure('public.is_admin()') IS NULL OR to_regprocedure('public.is_trusted_backend()') IS NULL THEN
        problems := problems || 'is_admin() or is_trusted_backend(); ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_trusted' AND rolbypassrls) THEN
        problems := problems || 'smartnutrition_trusted must have BYPASSRLS (the audited backend writes AI settings); ';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_policy
        WHERE polrelid = 'public."PlatformSettings"'::regclass AND polname = 'settings_admin'
          AND polpermissive AND polcmd = '*' AND polroles = ARRAY['authenticated'::regrole::oid]
          AND pg_get_expr(polqual, polrelid) = 'is_admin()' AND pg_get_expr(polwithcheck, polrelid) = 'is_admin()'
    ) THEN
        problems := problems || 'policy settings_admin (FOR ALL TO authenticated USING/WITH CHECK is_admin()); ';
    END IF;
    SELECT string_agg(polname, ', ' ORDER BY polname) INTO unexpected
    FROM pg_policy
    WHERE polrelid = 'public."PlatformSettings"'::regclass
      AND polname NOT IN ('settings_admin', 'settings_ai_keys_no_client_insert',
                          'settings_ai_keys_no_client_update', 'settings_ai_keys_no_client_delete');
    IF unexpected IS NOT NULL THEN
        problems := problems || format('unreviewed policies on PlatformSettings (%s); ', unexpected);
    END IF;
    IF EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = 'public."PlatformSettings"'::regclass AND NOT tgisinternal
               AND tgname <> 'platform_settings_ai_no_truncate') THEN
        problems := problems || 'unexpected trigger on PlatformSettings; ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 10: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

-- Writes to PlatformSettings wait until this transaction ends.
LOCK TABLE public."PlatformSettings" IN SHARE ROW EXCLUSIVE MODE;
CREATE TEMP TABLE fr077_10_before ON COMMIT DROP AS
SELECT
    (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."SettingKey"), '')) FROM public."PlatformSettings" AS s) AS settings_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(e)::text, ',' ORDER BY e."AuditEntryID"), '')) FROM public."AdminAuditLog" AS e) AS audit_hash,
    (SELECT relacl::text FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass) AS settings_acl,
    (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
     FROM pg_proc AS p
     WHERE p.pronamespace = 'public'::regnamespace
       AND p.proname IN ('is_admin', 'is_trusted_backend', 'protect_admin_audit_entry')) AS function_hash,
    (SELECT string_agg(tgname || '=' || tgenabled::text, ',' ORDER BY tgname)
     FROM pg_trigger WHERE NOT tgisinternal AND tgrelid = 'public."AdminAuditLog"'::regclass) AS audit_triggers;

-- 1. The restrictive policies (created only when missing; their definitions are verified below).
DO $policies$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass AND polname = 'settings_ai_keys_no_client_insert') THEN
        CREATE POLICY settings_ai_keys_no_client_insert ON public."PlatformSettings"
            AS RESTRICTIVE FOR INSERT TO PUBLIC
            WITH CHECK (NOT (starts_with(lower("SettingKey"), 'ai.assistant.') OR starts_with(lower("SettingKey"), 'ai.food_photo.')));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass AND polname = 'settings_ai_keys_no_client_update') THEN
        CREATE POLICY settings_ai_keys_no_client_update ON public."PlatformSettings"
            AS RESTRICTIVE FOR UPDATE TO PUBLIC
            USING (NOT (starts_with(lower("SettingKey"), 'ai.assistant.') OR starts_with(lower("SettingKey"), 'ai.food_photo.')))
            WITH CHECK (NOT (starts_with(lower("SettingKey"), 'ai.assistant.') OR starts_with(lower("SettingKey"), 'ai.food_photo.')));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass AND polname = 'settings_ai_keys_no_client_delete') THEN
        CREATE POLICY settings_ai_keys_no_client_delete ON public."PlatformSettings"
            AS RESTRICTIVE FOR DELETE TO PUBLIC
            USING (NOT (starts_with(lower("SettingKey"), 'ai.assistant.') OR starts_with(lower("SettingKey"), 'ai.food_photo.')));
    END IF;
END
$policies$;

-- 2. TRUNCATE ignores row-level security.
CREATE OR REPLACE FUNCTION public.protect_ai_platform_settings_truncate()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM public."PlatformSettings" AS setting
        WHERE starts_with(lower(setting."SettingKey"), 'ai.assistant.') OR starts_with(lower(setting."SettingKey"), 'ai.food_photo.')
    ) THEN
        RAISE EXCEPTION 'ai_settings_require_audited_backend';
    END IF;
    RETURN NULL;
END;
$$;

REVOKE ALL ON FUNCTION public.protect_ai_platform_settings_truncate() FROM PUBLIC;
DO $function_privileges$
DECLARE
    client_role text;
BEGIN
    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_ai_platform_settings_truncate() FROM %I', client_role);
    END LOOP;
END
$function_privileges$;

DO $truncate_trigger$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = 'public."PlatformSettings"'::regclass AND tgname = 'platform_settings_ai_no_truncate') THEN
        CREATE TRIGGER platform_settings_ai_no_truncate
            BEFORE TRUNCATE ON public."PlatformSettings"
            FOR EACH STATEMENT EXECUTE FUNCTION public.protect_ai_platform_settings_truncate();
    END IF;
END
$truncate_trigger$;
ALTER TABLE public."PlatformSettings" ENABLE ALWAYS TRIGGER platform_settings_ai_no_truncate;

DO $verify$
DECLARE
    problems text := '';
    before record;
    client_role text;
    ai_key constant text := 'starts_with(lower(("SettingKey")::text), ''ai.assistant.''::text) OR starts_with(lower(("SettingKey")::text), ''ai.food_photo.''::text)';
BEGIN
    SELECT * INTO before FROM fr077_10_before;

    IF NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass
                   AND polname = 'settings_ai_keys_no_client_insert' AND NOT polpermissive AND polcmd = 'a' AND polroles = ARRAY[0::oid]
                   AND polqual IS NULL AND pg_get_expr(polwithcheck, polrelid) = format('(NOT (%s))', ai_key)) THEN
        problems := problems || 'policy settings_ai_keys_no_client_insert; ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass
                   AND polname = 'settings_ai_keys_no_client_update' AND NOT polpermissive AND polcmd = 'w' AND polroles = ARRAY[0::oid]
                   AND pg_get_expr(polqual, polrelid) = format('(NOT (%s))', ai_key)
                   AND pg_get_expr(polwithcheck, polrelid) = format('(NOT (%s))', ai_key)) THEN
        problems := problems || 'policy settings_ai_keys_no_client_update; ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass
                   AND polname = 'settings_ai_keys_no_client_delete' AND NOT polpermissive AND polcmd = 'd' AND polroles = ARRAY[0::oid]
                   AND polwithcheck IS NULL AND pg_get_expr(polqual, polrelid) = format('(NOT (%s))', ai_key)) THEN
        problems := problems || 'policy settings_ai_keys_no_client_delete; ';
    END IF;
    IF (SELECT count(*) FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass) <> 4
       OR NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass AND polname = 'settings_admin'
                      AND polpermissive AND polcmd = '*' AND polroles = ARRAY['authenticated'::regrole::oid]
                      AND pg_get_expr(polqual, polrelid) = 'is_admin()' AND pg_get_expr(polwithcheck, polrelid) = 'is_admin()') THEN
        problems := problems || 'policy set (settings_admin unchanged plus the three restrictive policies); ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass AND relrowsecurity AND NOT relforcerowsecurity) THEN
        problems := problems || 'row-level security (must stay enabled, not forced); ';
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_proc
        WHERE oid = 'public.protect_ai_platform_settings_truncate()'::regprocedure
          AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
          AND position('ai_settings_require_audited_backend' IN prosrc) > 0
    ) THEN
        problems := problems || 'function protect_ai_platform_settings_truncate; ';
    END IF;
    IF has_function_privilege('public', 'public.protect_ai_platform_settings_truncate()', 'EXECUTE') THEN
        problems := problems || 'PUBLIC can execute protect_ai_platform_settings_truncate; ';
    END IF;
    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        IF has_function_privilege(client_role, 'public.protect_ai_platform_settings_truncate()', 'EXECUTE') THEN
            problems := problems || format('%s can execute protect_ai_platform_settings_truncate; ', client_role);
        END IF;
    END LOOP;
    IF NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'platform_settings_ai_no_truncate' AND tgrelid = 'public."PlatformSettings"'::regclass
          AND tgfoid = 'public.protect_ai_platform_settings_truncate()'::regprocedure AND tgenabled = 'A' AND NOT tgisinternal
          AND tgtype = 34  -- BEFORE (2) TRUNCATE (32), FOR EACH STATEMENT
    ) THEN
        problems := problems || 'trigger platform_settings_ai_no_truncate (BEFORE TRUNCATE, ENABLE ALWAYS); ';
    END IF;

    IF (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."SettingKey"), '')) FROM public."PlatformSettings" AS s) <> before.settings_hash THEN
        problems := problems || 'PlatformSettings rows changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(e)::text, ',' ORDER BY e."AuditEntryID"), '')) FROM public."AdminAuditLog" AS e) <> before.audit_hash THEN
        problems := problems || 'audit entries changed; ';
    END IF;
    IF (SELECT relacl::text FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass) IS DISTINCT FROM before.settings_acl THEN
        problems := problems || 'PlatformSettings privileges changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
        FROM pg_proc AS p
        WHERE p.pronamespace = 'public'::regnamespace
          AND p.proname IN ('is_admin', 'is_trusted_backend', 'protect_admin_audit_entry')) <> before.function_hash THEN
        problems := problems || 'another function changed; ';
    END IF;
    IF (SELECT string_agg(tgname || '=' || tgenabled::text, ',' ORDER BY tgname)
        FROM pg_trigger WHERE NOT tgisinternal AND tgrelid = 'public."AdminAuditLog"'::regclass) IS DISTINCT FROM before.audit_triggers THEN
        problems := problems || 'audit log triggers changed; ';
    END IF;

    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 10: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: AI settings keys are written only by the audited backend; installed and verified';
END
$verify$;

COMMIT;
