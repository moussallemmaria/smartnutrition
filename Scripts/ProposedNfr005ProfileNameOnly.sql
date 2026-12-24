-- NFR-005 (2026-12-24): in a direct database read, an assigned dietitian gets only a client's name, and an
-- administrator gets no other person's Users or UserProfiles row.
-- Isolated project only, with the owner's explicit approval; never the shared project. Runs are recorded in
-- Docs/implementation/privacy-nfr005.md.
-- Order: run VerifyNfr005ProfileNameOnlyIsolated.sql first, and deploy the API that reads the six care fields through
-- the trusted login (DietitianClientManagementService) before this; an older API would show them as empty.
-- Changes three policies and no data; stops and keeps nothing if a named policy is missing, any other policy changes,
-- or wider access remains.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';
SET LOCAL lock_timeout = '5s';

-- Every policy outside the three named below must stay identical.
CREATE TEMP TABLE nfr005_before ON COMMIT DROP AS
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('user_profiles_dietitian_read', 'user_profiles_own', 'users_select');

-- BEGIN PROPOSED CHANGE
-- 1. An assigned dietitian no longer reads the profile row. The client's name still comes from
--    list_care_relationship_client_public_names(); the API sends six care fields through the trusted login.
DROP POLICY user_profiles_dietitian_read ON public."UserProfiles";
-- 2. Administrators read and write only their own profile row, and read only their own Users row. The admin screens
--    use the trusted backend login, not these policies.
ALTER POLICY user_profiles_own ON public."UserProfiles"
    USING ("UserID" = auth.uid()) WITH CHECK ("UserID" = auth.uid());
ALTER POLICY users_select ON public."Users"
    USING ("UserID" = auth.uid());
-- END PROPOSED CHANGE

DO $guard$
BEGIN
    IF (SELECT d FROM nfr005_before) IS DISTINCT FROM (
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('user_profiles_dietitian_read', 'user_profiles_own', 'users_select')) THEN
        RAISE EXCEPTION 'nfr005_unexpected_policy_change';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_policies WHERE schemaname = 'public' AND tablename IN ('Users', 'UserProfiles')
                  AND (coalesce(qual, '') || coalesce(with_check, '')) ~ '(is_admin|is_assigned_dietitian)') THEN
        RAISE EXCEPTION 'nfr005_wider_access_remains';
    END IF;
END $guard$;

COMMIT;
