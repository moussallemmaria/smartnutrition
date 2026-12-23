-- FR-077 Part 1 rollback: removes what Scripts/ApplyAdminAuditLog.sql installed.
-- Run as the database owner with psql -v ON_ERROR_STOP=1 after stopping the API, and only together with a return
-- to an API build without FR-077 (this build maps AdminAuditLog).
--
-- Refuses unless confirmed when audit entries exist, because they are the permanent administrative history:
--   psql -v ON_ERROR_STOP=1 -c "SET smartnutrition.fr077_discard_audit_log = 'yes'" -f ...  (same session)
-- Does not touch protect_user_role, Users or any other object.

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $rollback$
DECLARE
    api_sessions bigint;
    entry_count bigint := 0;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid() AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr077 rollback: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
    IF to_regclass('public."AdminAuditLog"') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM public."AdminAuditLog"' INTO entry_count;
    END IF;
    IF entry_count > 0
       AND current_setting('smartnutrition.fr077_discard_audit_log', true) IS DISTINCT FROM 'yes' THEN
        RAISE EXCEPTION 'fr077 rollback: % admin audit entries exist; set smartnutrition.fr077_discard_audit_log = ''yes'' in this session to discard them; nothing changed', entry_count;
    END IF;
END
$rollback$;

-- The table's own triggers refuse UPDATE, DELETE and TRUNCATE; DROP TABLE removes them with it.
DROP TABLE IF EXISTS public."AdminAuditLog";
DROP FUNCTION IF EXISTS public.protect_admin_audit_entry();
DROP FUNCTION IF EXISTS public.admin_audit_has_sensitive_key(jsonb);

DO $verify$
BEGIN
    IF to_regclass('public."AdminAuditLog"') IS NOT NULL
       OR to_regprocedure('public.protect_admin_audit_entry()') IS NOT NULL
       OR to_regprocedure('public.admin_audit_has_sensitive_key(jsonb)') IS NOT NULL THEN
        RAISE EXCEPTION 'fr077 rollback: objects remain';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'users_protect_role' AND tgenabled = 'O' AND NOT tgisinternal) THEN
        RAISE EXCEPTION 'fr077 rollback: users_protect_role is missing';
    END IF;
    RAISE NOTICE 'fr077: AdminAuditLog removed';
END
$verify$;

COMMIT;
