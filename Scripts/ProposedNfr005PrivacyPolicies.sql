-- NFR-005 (2026-12-24): make the database as strict as the API for photos, body assessments and medical conditions.
-- STATUS: PROPOSAL. NOT RUN ON ANY DATABASE. Needs the owner's explicit approval. Isolated project only, through
-- the approved runner; never the shared project. Syntax has not been checked against PostgreSQL.
-- Run VerifyNfr005PrivacyPoliciesIsolated.sql first. Changes seven policies and no data; stops and keeps nothing if a
-- named policy is missing, any other policy changes, or wider access remains.
-- Not covered: an assigned dietitian still reads the whole UserProfiles row (birth date and budget included), and an
-- administrator still reads and writes it. Row-level security cannot hide single columns.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';
SET LOCAL lock_timeout = '5s';

-- Every policy outside the seven named below must stay identical.
CREATE TEMP TABLE nfr005_before ON COMMIT DROP AS
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('nutrition_photos_select', 'media_dietitian_read', 'body_assessments_dietitian_read', 'medical_conditions_dietitian_read', 'media_own', 'body_assessments_own', 'medical_conditions_own');

-- BEGIN PROPOSED CHANGE
-- 1. Photos: an assigned dietitian no longer reads a client's photo objects or rows.
ALTER POLICY nutrition_photos_select ON storage.objects
    USING (bucket_id = 'nutrition-photos' AND (storage.foldername(name))[1] = auth.uid()::text);
DROP POLICY media_dietitian_read ON public."MediaFiles";
-- 2. Body assessments: same.
DROP POLICY body_assessments_dietitian_read ON public."BodyAssessments";
-- 3. Medical conditions: same. Owner decision: leave this line out if dietitians are meant to see conditions.
DROP POLICY medical_conditions_dietitian_read ON public."MedicalConditions";
-- 4. Administrators: owner only. The admin screens use the trusted backend login, not these policies.
ALTER POLICY media_own ON public."MediaFiles"
    USING ("UserID" = auth.uid())
    WITH CHECK ("UserID" = auth.uid() AND "StoragePath" ~ ('^' || "UserID"::text || '/[A-Za-z0-9._-]{1,200}$'));
ALTER POLICY body_assessments_own ON public."BodyAssessments"
    USING ("UserID" = auth.uid()) WITH CHECK ("UserID" = auth.uid());
ALTER POLICY medical_conditions_own ON public."MedicalConditions"
    USING ("UserID" = auth.uid()) WITH CHECK ("UserID" = auth.uid());
-- END PROPOSED CHANGE

DO $guard$
BEGIN
    IF (SELECT d FROM nfr005_before) IS DISTINCT FROM (
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('nutrition_photos_select', 'media_dietitian_read', 'body_assessments_dietitian_read', 'medical_conditions_dietitian_read', 'media_own', 'body_assessments_own', 'medical_conditions_own')) THEN
        RAISE EXCEPTION 'nfr005_unexpected_policy_change';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_policies
                WHERE ((schemaname = 'public' AND tablename IN ('MediaFiles', 'BodyAssessments', 'MedicalConditions'))
                       OR (schemaname = 'storage' AND policyname LIKE 'nutrition_photos_%'))
                  AND (coalesce(qual, '') || coalesce(with_check, '')) ~ '(is_admin|is_assigned_dietitian)') THEN
        RAISE EXCEPTION 'nfr005_wider_access_remains';
    END IF;
END $guard$;

COMMIT;
