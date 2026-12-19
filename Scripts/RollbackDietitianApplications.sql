-- FR-076 rollback: removes what Scripts/ApplyDietitianApplications.sql installed.
-- Run as the database owner with psql -v ON_ERROR_STOP=1 after stopping the API, and only together with a return
-- to an API build without FR-076 (this build maps DietitianApplications).
--
-- Refuses unless confirmed when applications exist, because they are the permanent review history:
--   psql -v ON_ERROR_STOP=1 -c "SET smartnutrition.fr076_discard_applications = 'yes'" -f ...  (same session)
-- Dietitian accounts created by approvals (Users role Dietitian, Dietitians Verified, languages) are NOT removed:
-- they remain ordinary independent dietitian accounts, as the pre-FR-076 seeded dietitians are.
-- Does not touch protect_user_role, protect_dietitian_verification, protect_dietitian_clinic or any other object.

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $rollback$
DECLARE
    api_sessions bigint;
    application_count bigint := 0;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid() AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr076 rollback: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;

    IF to_regclass('public."DietitianApplications"') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM public."DietitianApplications"' INTO application_count;
    END IF;
    IF application_count > 0
       AND current_setting('smartnutrition.fr076_discard_applications', true) IS DISTINCT FROM 'yes' THEN
        RAISE EXCEPTION 'fr076 rollback: % dietitian applications exist; set smartnutrition.fr076_discard_applications = ''yes'' in this session to discard them; nothing changed', application_count;
    END IF;
END
$rollback$;

DROP TRIGGER IF EXISTS users_protect_dietitian_applicant ON public."Users";
DROP FUNCTION IF EXISTS public.protect_dietitian_applicant_user();
-- The table's own triggers refuse DELETE and TRUNCATE; DROP TABLE removes them with it.
DROP TABLE IF EXISTS public."DietitianApplications";
DROP FUNCTION IF EXISTS public.protect_dietitian_application();

DO $verify$
BEGIN
    IF to_regclass('public."DietitianApplications"') IS NOT NULL
       OR to_regprocedure('public.protect_dietitian_application()') IS NOT NULL
       OR to_regprocedure('public.protect_dietitian_applicant_user()') IS NOT NULL
       OR EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'users_protect_dietitian_applicant' AND NOT tgisinternal) THEN
        RAISE EXCEPTION 'fr076 rollback: objects remain';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'users_protect_role' AND tgenabled = 'O' AND NOT tgisinternal) THEN
        RAISE EXCEPTION 'fr076 rollback: users_protect_role is missing';
    END IF;
    RAISE NOTICE 'fr076 rollback: DietitianApplications and its protections were removed';
END
$verify$;

COMMIT;
