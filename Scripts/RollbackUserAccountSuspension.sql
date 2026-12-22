-- FR-077 Part 5 rollback: removes what Scripts/ApplyUserAccountSuspension.sql installed.
-- Run as the database owner with psql -v ON_ERROR_STOP=1 after stopping the API, and only together with a return
-- to an API build without FR-077 Part 5 (this build maps the suspension columns of Users).
--
-- Refuses unless confirmed when any account is Suspended, because removing the columns reactivates it:
--   psql -v ON_ERROR_STOP=1 -c "SET smartnutrition.fr077_discard_suspensions = 'yes'" -f ...  (same session)
-- Every other Users value, protect_user_role, the audit log and every other object are kept.

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $rollback$
DECLARE
    api_sessions bigint;
    suspended_count bigint := 0;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid() AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr077 suspension rollback: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'AccountStatus') THEN
        EXECUTE 'SELECT count(*) FROM public."Users" WHERE "AccountStatus" = ''Suspended''' INTO suspended_count;
    END IF;
    IF suspended_count > 0
       AND current_setting('smartnutrition.fr077_discard_suspensions', true) IS DISTINCT FROM 'yes' THEN
        RAISE EXCEPTION 'fr077 suspension rollback: % accounts are Suspended; set smartnutrition.fr077_discard_suspensions = ''yes'' in this session to reactivate them by removing the columns; nothing changed', suspended_count;
    END IF;
END
$rollback$;

LOCK TABLE public."Users" IN ACCESS EXCLUSIVE MODE;

CREATE TEMP TABLE fr077_suspension_rollback_before ON COMMIT DROP AS
SELECT md5(coalesce(string_agg(jsonb_build_object(
           'UserID', u."UserID", 'FullName', u."FullName", 'Email', u."Email", 'Role', u."Role", 'CreatedAt', u."CreatedAt")::text,
           ',' ORDER BY u."UserID"), '')) AS user_hash,
       count(*) AS user_count
FROM public."Users" AS u;

DROP TRIGGER IF EXISTS users_protect_account_status ON public."Users";
DROP FUNCTION IF EXISTS public.protect_user_account_status();
ALTER TABLE public."Users" DROP CONSTRAINT IF EXISTS "FK_Users_Users_SuspendedByUserID";
ALTER TABLE public."Users" DROP CONSTRAINT IF EXISTS "CK_Users_Suspension";
ALTER TABLE public."Users" DROP CONSTRAINT IF EXISTS "CK_Users_AccountStatus";
DROP INDEX IF EXISTS public."IX_Users_SuspendedByUserID";
DROP INDEX IF EXISTS public."IX_Users_AccountStatus";
ALTER TABLE public."Users" DROP COLUMN IF EXISTS "SuspendedByUserID";
ALTER TABLE public."Users" DROP COLUMN IF EXISTS "SuspendedAt";
ALTER TABLE public."Users" DROP COLUMN IF EXISTS "AccountStatus";

DO $verify$
DECLARE
    before record;
BEGIN
    SELECT * INTO before FROM fr077_suspension_rollback_before;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Users'
               AND column_name IN ('AccountStatus', 'SuspendedAt', 'SuspendedByUserID'))
       OR to_regprocedure('public.protect_user_account_status()') IS NOT NULL THEN
        RAISE EXCEPTION 'fr077 suspension rollback: objects remain';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'users_protect_role' AND tgenabled = 'O' AND NOT tgisinternal) THEN
        RAISE EXCEPTION 'fr077 suspension rollback: users_protect_role is missing';
    END IF;
    IF (SELECT count(*) FROM public."Users") <> before.user_count
       OR (SELECT md5(coalesce(string_agg(jsonb_build_object(
               'UserID', u."UserID", 'FullName', u."FullName", 'Email', u."Email", 'Role', u."Role", 'CreatedAt', u."CreatedAt")::text,
               ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before.user_hash THEN
        RAISE EXCEPTION 'fr077 suspension rollback: Users rows changed';
    END IF;
    RAISE NOTICE 'fr077: account suspension fields removed';
END
$verify$;

COMMIT;
