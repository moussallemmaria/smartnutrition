-- NFR-005 (2026-12-24): restore the policies changed by ProposedNfr005PrivacyPolicies.sql, as written in
-- ProposedSupabaseAuthRlsAndStorage.sql. Compare with the live definitions printed by the verify script first.
-- STATUS: PROPOSAL. NOT RUN ON ANY DATABASE. Needs the owner's explicit approval. Isolated project only, through
-- the approved runner; never the shared project. Syntax has not been checked against PostgreSQL.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';
SET LOCAL lock_timeout = '5s';

ALTER POLICY nutrition_photos_select ON storage.objects
    USING (
        bucket_id = 'nutrition-photos'
        AND (
            (storage.foldername(name))[1] = auth.uid()::text
            OR public.is_assigned_dietitian(public.storage_folder_owner(name))
        )
    );
CREATE POLICY media_dietitian_read ON public."MediaFiles"
    FOR SELECT TO authenticated USING (public.is_assigned_dietitian("UserID"));
CREATE POLICY body_assessments_dietitian_read ON public."BodyAssessments"
    FOR SELECT TO authenticated USING (public.is_assigned_dietitian("UserID"));
CREATE POLICY medical_conditions_dietitian_read ON public."MedicalConditions"
    FOR SELECT TO authenticated USING (public.is_assigned_dietitian("UserID"));
ALTER POLICY media_own ON public."MediaFiles"
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK (
        ("UserID" = auth.uid() OR public.is_admin())
        AND "StoragePath" ~ ('^' || "UserID"::text || '/[A-Za-z0-9._-]{1,200}$')
    );
ALTER POLICY body_assessments_own ON public."BodyAssessments"
    USING ("UserID" = auth.uid() OR public.is_admin()) WITH CHECK ("UserID" = auth.uid() OR public.is_admin());
ALTER POLICY medical_conditions_own ON public."MedicalConditions"
    USING ("UserID" = auth.uid() OR public.is_admin()) WITH CHECK ("UserID" = auth.uid() OR public.is_admin());
COMMIT;
