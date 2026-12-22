-- FR-077 Part 10 rollback: removes the AI settings write protection installed by
-- Scripts/ApplyAiSettingsWriteProtection.sql and restores the previous behaviour, in which settings_admin alone governs
-- client access to PlatformSettings (an administrator's client session can again write AI settings keys directly).
-- Run as the database owner with psql -v ON_ERROR_STOP=1 after stopping the API. One transaction. Running it when the
-- protection is not installed changes nothing and passes its checks.
-- Removed: policies settings_ai_keys_no_client_insert / _update / _delete, trigger platform_settings_ai_no_truncate
-- and function protect_ai_platform_settings_truncate(). Kept unchanged: settings_admin, every PlatformSettings row,
-- every privilege on the table, row-level security, the audit log and its triggers.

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
        RAISE EXCEPTION 'fr077 10 rollback: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
END
$api_stopped$;

DO $preconditions$
DECLARE
    problems text := '';
    unexpected text;
BEGIN
    IF to_regclass('public."PlatformSettings"') IS NULL THEN
        RAISE EXCEPTION 'fr077 10 rollback: preconditions not met (table PlatformSettings); nothing changed';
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
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 10 rollback: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

LOCK TABLE public."PlatformSettings" IN SHARE ROW EXCLUSIVE MODE;
CREATE TEMP TABLE fr077_10_rollback_before ON COMMIT DROP AS
SELECT
    (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."SettingKey"), '')) FROM public."PlatformSettings" AS s) AS settings_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(e)::text, ',' ORDER BY e."AuditEntryID"), '')) FROM public."AdminAuditLog" AS e) AS audit_hash,
    (SELECT relacl::text FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass) AS settings_acl;

DROP TRIGGER IF EXISTS platform_settings_ai_no_truncate ON public."PlatformSettings";
DROP FUNCTION IF EXISTS public.protect_ai_platform_settings_truncate();
DROP POLICY IF EXISTS settings_ai_keys_no_client_insert ON public."PlatformSettings";
DROP POLICY IF EXISTS settings_ai_keys_no_client_update ON public."PlatformSettings";
DROP POLICY IF EXISTS settings_ai_keys_no_client_delete ON public."PlatformSettings";

DO $verify$
DECLARE
    problems text := '';
    before record;
BEGIN
    SELECT * INTO before FROM fr077_10_rollback_before;
    IF (SELECT string_agg(polname, ',' ORDER BY polname) FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass) IS DISTINCT FROM 'settings_admin'
       OR NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass AND polname = 'settings_admin'
                      AND polpermissive AND polcmd = '*' AND polroles = ARRAY['authenticated'::regrole::oid]
                      AND pg_get_expr(polqual, polrelid) = 'is_admin()' AND pg_get_expr(polwithcheck, polrelid) = 'is_admin()') THEN
        problems := problems || 'policies (only settings_admin, unchanged, must remain); ';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = 'public."PlatformSettings"'::regclass AND NOT tgisinternal)
       OR to_regprocedure('public.protect_ai_platform_settings_truncate()') IS NOT NULL THEN
        problems := problems || 'truncate protection still present; ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass AND relrowsecurity) THEN
        problems := problems || 'row-level security (must stay enabled); ';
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
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 10 rollback: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: AI settings write protection removed; settings_admin alone governs client access again';
END
$verify$;

COMMIT;
