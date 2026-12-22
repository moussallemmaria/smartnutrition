-- FR-006 AI Assessment: record of explicit consent to send body photos to an external AI provider.
-- Docs/implementation/ai-assessment-fr006.md ("Consent record (phase 2)").
--
-- STATUS: PREPARED, NOT EXECUTED. Run only after separate owner approval.
--
-- Deployment: isolated project oyfkgluxjnflnppkijyb only, never the shared or production project. Run once as the
-- database owner (postgres) with psql -v ON_ERROR_STOP=1. It is one transaction: either everything below is applied,
-- or nothing is. It only adds two nullable columns and a constraint that every existing row already satisfies (both
-- columns NULL), so the running API (a build that does not map the new columns) keeps working. The phase-2 API build,
-- which maps the columns, must not run before this script has been applied.
-- Re-running after a successful application changes nothing and passes its checks again.
--
-- What it does, on public."BodyAssessments" only:
--   1. Columns "AiConsentGrantedAt" (timestamp with time zone) and "AiConsentVersion" (text), both nullable.
--   2. CK_BodyAssessments_AiConsent: both set or both NULL; a set version is 1-64 characters.
-- Existing RLS policies on BodyAssessments are per row (owner), so they cover the new columns unchanged.
-- Account deletion (FR-004) deletes BodyAssessments rows, so these values go with the account.
-- It does not change any row, any other table, RLS policy, grant or trigger, or __EFMigrationsHistory.

BEGIN;
SET LOCAL lock_timeout = '10s';

DO $pre$
BEGIN
    IF to_regclass('public."BodyAssessments"') IS NULL THEN
        RAISE EXCEPTION 'fr006 consent apply: BodyAssessments is missing; nothing changed';
    END IF;
END
$pre$;

LOCK TABLE public."BodyAssessments" IN ACCESS EXCLUSIVE MODE;

-- Existing rows, before: every original column that matters for the unchanged-data check.
CREATE TEMP TABLE fr006_bodyassessments_before ON COMMIT DROP AS
SELECT "BodyAssessmentID", "UserID", "CreatedAt", "EstimateSummary", "PhotoRetentionChoice", "PhotoRetentionDecidedAt"
FROM public."BodyAssessments";

ALTER TABLE public."BodyAssessments" ADD COLUMN IF NOT EXISTS "AiConsentGrantedAt" timestamp with time zone NULL;
ALTER TABLE public."BodyAssessments" ADD COLUMN IF NOT EXISTS "AiConsentVersion" text NULL;

DO $ddl$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conrelid = 'public."BodyAssessments"'::regclass AND conname = 'CK_BodyAssessments_AiConsent') THEN
        ALTER TABLE public."BodyAssessments" ADD CONSTRAINT "CK_BodyAssessments_AiConsent"
            CHECK (("AiConsentGrantedAt" IS NULL) = ("AiConsentVersion" IS NULL)
                   AND ("AiConsentVersion" IS NULL OR char_length("AiConsentVersion") BETWEEN 1 AND 64));
    END IF;
END
$ddl$;

-- Postconditions: any failure rolls the whole transaction back.
DO $post$
DECLARE
    changed bigint;
BEGIN
    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'BodyAssessments' AND is_nullable = 'YES'
          AND ((column_name = 'AiConsentGrantedAt' AND data_type = 'timestamp with time zone')
            OR (column_name = 'AiConsentVersion' AND data_type = 'text'))) <> 2 THEN
        RAISE EXCEPTION 'fr006 consent apply: consent columns missing or wrong type';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conrelid = 'public."BodyAssessments"'::regclass AND conname = 'CK_BodyAssessments_AiConsent') THEN
        RAISE EXCEPTION 'fr006 consent apply: CK_BodyAssessments_AiConsent missing';
    END IF;

    SELECT count(*) INTO changed
    FROM fr006_bodyassessments_before b
    FULL JOIN public."BodyAssessments" a ON a."BodyAssessmentID" = b."BodyAssessmentID"
    WHERE a."BodyAssessmentID" IS NULL OR b."BodyAssessmentID" IS NULL
       OR a."UserID" IS DISTINCT FROM b."UserID"
       OR a."CreatedAt" IS DISTINCT FROM b."CreatedAt"
       OR a."EstimateSummary" IS DISTINCT FROM b."EstimateSummary"
       OR a."PhotoRetentionChoice" IS DISTINCT FROM b."PhotoRetentionChoice"
       OR a."PhotoRetentionDecidedAt" IS DISTINCT FROM b."PhotoRetentionDecidedAt";
    IF changed <> 0 THEN
        RAISE EXCEPTION 'fr006 consent apply: % existing rows changed', changed;
    END IF;

END
$post$;

COMMIT;
