-- FR-006 consent record rollback: removes what Scripts/ApplyBodyAssessmentAiConsent.sql installed.
--
-- STATUS: PREPARED, NOT EXECUTED. Emergency use only, with owner approval, and only together with a return to an
-- API build that does not map "AiConsentGrantedAt" / "AiConsentVersion" (the phase-2 build maps them).
-- Isolated project oyfkgluxjnflnppkijyb only. Run as the database owner with psql -v ON_ERROR_STOP=1.
--
-- Refuses while any consent has been recorded, because those records would be lost. No row is changed and every
-- other object is kept.

BEGIN;
SET LOCAL lock_timeout = '10s';

LOCK TABLE public."BodyAssessments" IN ACCESS EXCLUSIVE MODE;

DO $pre$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'public' AND table_name = 'BodyAssessments' AND column_name = 'AiConsentGrantedAt') THEN
        IF EXISTS (SELECT 1 FROM public."BodyAssessments" WHERE "AiConsentGrantedAt" IS NOT NULL) THEN
            RAISE EXCEPTION 'fr006 consent rollback: % consent records exist and would be lost; nothing changed',
                (SELECT count(*) FROM public."BodyAssessments" WHERE "AiConsentGrantedAt" IS NOT NULL);
        END IF;
    END IF;
END
$pre$;

ALTER TABLE public."BodyAssessments" DROP CONSTRAINT IF EXISTS "CK_BodyAssessments_AiConsent";
ALTER TABLE public."BodyAssessments" DROP COLUMN IF EXISTS "AiConsentGrantedAt";
ALTER TABLE public."BodyAssessments" DROP COLUMN IF EXISTS "AiConsentVersion";

DO $post$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'BodyAssessments'
               AND column_name IN ('AiConsentGrantedAt', 'AiConsentVersion')) THEN
        RAISE EXCEPTION 'fr006 consent rollback: consent columns still present';
    END IF;
END
$post$;

COMMIT;
