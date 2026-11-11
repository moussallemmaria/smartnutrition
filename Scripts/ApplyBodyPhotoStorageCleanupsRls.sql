-- FR-006 companion to migration 20261111170644_BodyPhotoStorageCleanups.
-- REVIEW / APPLY ONLY AFTER the EF migration has created public."BodyPhotoStorageCleanups".
-- Do not run against the shared database until explicitly approved.
--
-- Security order (minimize exposure):
--   1) REVOKE broad access
--   2) ENABLE ROW LEVEL SECURITY  (deny-by-default for roles subject to RLS)
--   3) CREATE owner-scoped policy
--   4) GRANT least privilege to authenticated / smartnutrition_trusted
--   5) Keep anon and PUBLIC with no rights
--
-- Compatible with an existing shared DB that already has public."Users",
-- public."BodyAssessments", and the nutrition-photos Storage RLS model.

BEGIN;

-- Fail closed if the migration has not created the table yet.
DO $$
BEGIN
    -- EF creates a quoted PascalCase relation; unquoted to_regclass would miss it.
    IF to_regclass('public."BodyPhotoStorageCleanups"') IS NULL THEN
        RAISE EXCEPTION 'public."BodyPhotoStorageCleanups" does not exist; apply EF migration 20261111170644_BodyPhotoStorageCleanups first';
    END IF;
END $$;

REVOKE ALL ON TABLE public."BodyPhotoStorageCleanups" FROM PUBLIC, anon, authenticated, smartnutrition_trusted;

ALTER TABLE public."BodyPhotoStorageCleanups" ENABLE ROW LEVEL SECURITY;
-- Optional hardening if the project standard allows it later:
-- ALTER TABLE public."BodyPhotoStorageCleanups" FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS body_photo_cleanups_own ON public."BodyPhotoStorageCleanups";
CREATE POLICY body_photo_cleanups_own ON public."BodyPhotoStorageCleanups"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK (
        ("UserID" = auth.uid() OR public.is_admin())
        AND "Bucket" = 'nutrition-photos'
        AND "StoragePath" ~ ('^' || "UserID"::text || '/[A-Za-z0-9._-]{1,200}$')
    );

GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."BodyPhotoStorageCleanups" TO authenticated;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."BodyPhotoStorageCleanups" TO smartnutrition_trusted;

COMMIT;

-- Post-apply checks (run separately as a read-only verification):
-- SELECT c.relrowsecurity
-- FROM pg_class c
-- JOIN pg_namespace n ON n.oid = c.relnamespace
-- WHERE n.nspname = 'public' AND c.relname = 'BodyPhotoStorageCleanups';
-- Expected: relrowsecurity = true
--
-- SELECT polname, polcmd, pg_get_expr(polqual, polrelid) AS using_expr
-- FROM pg_policy
-- WHERE polrelid = 'public."BodyPhotoStorageCleanups"'::regclass;
-- Expected: body_photo_cleanups_own
