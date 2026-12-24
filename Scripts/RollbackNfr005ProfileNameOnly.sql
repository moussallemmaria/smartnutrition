-- NFR-005 (2026-12-24): restore the policies changed by ProposedNfr005ProfileNameOnly.sql, as written in
-- ProposedSupabaseAuthRlsAndStorage.sql. Compare with the live definitions printed by the verify script first.
-- Isolated project only, with the owner's explicit approval; never the shared project. Runs are recorded in
-- Docs/implementation/privacy-nfr005.md.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';
SET LOCAL lock_timeout = '5s';

CREATE POLICY user_profiles_dietitian_read ON public."UserProfiles"
    FOR SELECT TO authenticated USING (public.is_assigned_dietitian("UserID"));
ALTER POLICY user_profiles_own ON public."UserProfiles"
    USING ("UserID" = auth.uid() OR public.is_admin()) WITH CHECK ("UserID" = auth.uid() OR public.is_admin());
ALTER POLICY users_select ON public."Users"
    USING ("UserID" = auth.uid() OR public.is_admin());
COMMIT;
