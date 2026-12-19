-- FR-076 Independent Dietitian Accounts (BR-095 to BR-104, approved 2026-12-16).
-- Docs/implementation/independent-dietitian-accounts-fr076.md
--
-- Deployment order (isolated project oyfkgluxjnflnppkijyb only, never the shared or production project):
--   1. Stop the API and the background workers. This script refuses while any session of smartnutrition_trusted
--      or smartnutrition_api is connected.
--   2. Run this script once as the database owner (postgres) with psql -v ON_ERROR_STOP=1. It is one transaction:
--      either everything below is applied, or nothing is.
--   3. Start the FR-076 API build. This API build must not run without this schema (its EF model maps the table).
-- Re-running the script after a successful application changes nothing and passes its checks again.
--
-- Preconditions (checked first; on any failure nothing is changed):
--   - public.is_trusted_backend(), public.session_actor_user_id(), auth.uid() and FK_Users_auth_users_id exist;
--   - the protections this feature relies on are installed and enabled: users_protect_role (protect_user_role),
--     dietitians_protect_verification (protect_dietitian_verification), dietitians_protect_clinic
--     (protect_dietitian_clinic) and dietitians_record_clinic_change. They are not changed by this script.
--
-- What it does:
--   1. DietitianApplications: one row per application. ApplicantUserID references auth.users(id) (RESTRICT): the
--      applicant has no Users row before approval. Pending, Approved or Rejected with consistent review columns;
--      at most one Pending and at most one Approved application per applicant; reviewer FK to Users (RESTRICT).
--      Row-level security on, no policies, no client privileges: only smartnutrition_trusted may SELECT, INSERT
--      and UPDATE (no DELETE).
--   2. protect_dietitian_application (SECURITY DEFINER, fixed search_path) on DietitianApplications:
--        writes only from the trusted backend; INSERT only as Pending, never for an identity that already has a
--        Users row, SubmittedAt set by the database; UPDATE only Pending -> Approved or Rejected, by a declared
--        actor whose stored role is Admin (ReviewedByUserID must be that actor), ReviewedAt set by the database;
--        the applicant's details never change; Approved only when the applicant's Users row (role Dietitian) and
--        Dietitians row (Verified, no clinic) already exist in the same transaction; Rejected only while the
--        applicant has no account; a decided application never changes. DELETE and TRUNCATE are refused for every
--        login, including the owner: the history is permanent.
--   3. protect_dietitian_applicant_user (SECURITY DEFINER) BEFORE INSERT on Users: a signed-in client may not
--      create a Users row (Regular User profile) for an identity that has a dietitian application. Only the
--      trusted backend (the approval) creates that account. It never relaxes users_protect_role.
--   4. EXECUTE on both functions is revoked from PUBLIC and every client and API role.
--   5. Verifies the result and that every existing Users, Dietitians and DietitianLanguages row is unchanged.
-- It does not change protect_user_role, protect_dietitian_verification, protect_dietitian_clinic, any FR-068 to
-- FR-075 object, or __EFMigrationsHistory. No application, user or dietitian row is created.
-- Rollback: Scripts/RollbackDietitianApplications.sql.

BEGIN;

SET LOCAL lock_timeout = '10s';

-- 0a. The API and the workers must be stopped.
DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr076: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
END
$api_stopped$;

-- 0b. Preconditions.
DO $preconditions$
DECLARE
    problems text := '';
    expected record;
BEGIN
    IF to_regprocedure('public.is_trusted_backend()') IS NULL THEN problems := problems || 'is_trusted_backend(); '; END IF;
    IF to_regprocedure('public.session_actor_user_id()') IS NULL THEN problems := problems || 'session_actor_user_id(); '; END IF;
    IF to_regprocedure('auth.uid()') IS NULL THEN problems := problems || 'auth.uid(); '; END IF;
    IF to_regclass('auth.users') IS NULL THEN problems := problems || 'auth.users; '; END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_Users_auth_users_id' AND conrelid = 'public."Users"'::regclass) THEN
        problems := problems || 'FK_Users_auth_users_id; ';
    END IF;
    FOR expected IN
        SELECT * FROM (VALUES
            ('users_protect_role', 'public."Users"', 'public.protect_user_role()'),
            ('dietitians_protect_verification', 'public."Dietitians"', 'public.protect_dietitian_verification()'),
            ('dietitians_protect_clinic', 'public."Dietitians"', 'public.protect_dietitian_clinic()'),
            ('dietitians_record_clinic_change', 'public."Dietitians"', 'public.record_dietitian_clinic_change()')
        ) AS item(name, relation, function_signature)
    LOOP
        IF to_regprocedure(expected.function_signature) IS NULL OR NOT EXISTS (
            SELECT 1 FROM pg_trigger
            WHERE tgname = expected.name AND tgrelid = to_regclass(expected.relation)
              AND tgfoid = to_regprocedure(expected.function_signature) AND tgenabled = 'O' AND NOT tgisinternal
        ) THEN
            problems := problems || format('trigger %s; ', expected.name);
        END IF;
    END LOOP;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr076: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

-- 0c. Fingerprints of everything that must not change, computed under the locks before any change.
LOCK TABLE public."Users", public."Dietitians", public."DietitianLanguages" IN SHARE ROW EXCLUSIVE MODE;
CREATE TEMP TABLE fr076_before ON COMMIT DROP AS
SELECT
    (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) AS dietitian_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(l)::text, ',' ORDER BY l."DietitianID", l."LanguageName"), ''))
     FROM public."DietitianLanguages" AS l) AS language_hash,
    (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
     FROM pg_proc AS p
     WHERE p.pronamespace = 'public'::regnamespace
       AND p.proname IN ('protect_user_role', 'protect_dietitian_verification', 'protect_dietitian_clinic',
                         'record_dietitian_clinic_change', 'is_trusted_backend', 'session_actor_user_id')) AS function_hash,
    (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) AS users_acl;

-- 1. The applications table.
CREATE TABLE IF NOT EXISTS public."DietitianApplications" (
    "ApplicationID" uuid NOT NULL,
    "ApplicantUserID" uuid NOT NULL,
    "FullName" character varying(120) NOT NULL,
    "Email" character varying(254) NOT NULL,
    "Specialization" character varying(120) NOT NULL,
    "Languages" character varying(300) NOT NULL,
    "OffersOnline" boolean NOT NULL,
    "OffersInPerson" boolean NOT NULL,
    "ProfessionalDescription" character varying(1000) NULL,
    "Status" character varying(20) NOT NULL,
    "SubmittedAt" timestamp with time zone NOT NULL,
    "ReviewedByUserID" uuid NULL,
    "ReviewedAt" timestamp with time zone NULL,
    "RejectionReason" character varying(500) NULL,
    CONSTRAINT "PK_DietitianApplications" PRIMARY KEY ("ApplicationID"),
    CONSTRAINT "CK_DietitianApplications_Status" CHECK ("Status" IN ('Pending', 'Approved', 'Rejected')),
    CONSTRAINT "CK_DietitianApplications_Modes" CHECK ("OffersOnline" OR "OffersInPerson"),
    CONSTRAINT "CK_DietitianApplications_Review" CHECK (
        ("Status" = 'Pending' AND "ReviewedByUserID" IS NULL AND "ReviewedAt" IS NULL AND "RejectionReason" IS NULL)
        OR ("Status" = 'Approved' AND "ReviewedByUserID" IS NOT NULL AND "ReviewedAt" IS NOT NULL AND "RejectionReason" IS NULL)
        OR ("Status" = 'Rejected' AND "ReviewedByUserID" IS NOT NULL AND "ReviewedAt" IS NOT NULL AND "RejectionReason" IS NOT NULL)),
    CONSTRAINT "CK_DietitianApplications_Text" CHECK (
        char_length(btrim("FullName")) BETWEEN 2 AND 120
        AND char_length(btrim("Specialization")) BETWEEN 2 AND 120
        AND char_length(btrim("Languages")) BETWEEN 2 AND 300
        AND char_length(btrim("Email")) BETWEEN 3 AND 254
        AND ("RejectionReason" IS NULL OR char_length(btrim("RejectionReason")) BETWEEN 3 AND 500)),
    CONSTRAINT "FK_DietitianApplications_auth_users" FOREIGN KEY ("ApplicantUserID")
        REFERENCES auth.users (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_DietitianApplications_Users_ReviewedByUserID" FOREIGN KEY ("ReviewedByUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS "UX_DietitianApplications_OnePendingPerApplicant"
    ON public."DietitianApplications" ("ApplicantUserID") WHERE "Status" = 'Pending';
CREATE UNIQUE INDEX IF NOT EXISTS "UX_DietitianApplications_OneApprovedPerApplicant"
    ON public."DietitianApplications" ("ApplicantUserID") WHERE "Status" = 'Approved';
CREATE INDEX IF NOT EXISTS "IX_DietitianApplications_Status_SubmittedAt"
    ON public."DietitianApplications" ("Status", "SubmittedAt");
CREATE INDEX IF NOT EXISTS "IX_DietitianApplications_ReviewedByUserID"
    ON public."DietitianApplications" ("ReviewedByUserID");

-- 2. Application protection.
CREATE OR REPLACE FUNCTION public.protect_dietitian_application()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    actor uuid;
BEGIN
    IF TG_OP IN ('DELETE', 'TRUNCATE') THEN
        RAISE EXCEPTION 'dietitian_application_history_is_permanent';
    END IF;

    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'dietitian_application_requires_trusted_backend';
    END IF;

    IF TG_OP = 'INSERT' THEN
        IF NEW."Status" IS DISTINCT FROM 'Pending'
           OR NEW."ReviewedByUserID" IS NOT NULL OR NEW."ReviewedAt" IS NOT NULL OR NEW."RejectionReason" IS NOT NULL THEN
            RAISE EXCEPTION 'dietitian_application_must_start_pending';
        END IF;
        -- BR-096: an existing SmartNutrition account (any role) never becomes a dietitian through an application.
        IF EXISTS (SELECT 1 FROM public."Users" AS account WHERE account."UserID" = NEW."ApplicantUserID") THEN
            RAISE EXCEPTION 'dietitian_application_applicant_has_account';
        END IF;
        NEW."SubmittedAt" := now();
        RETURN NEW;
    END IF;

    -- UPDATE: only the System Administrator's single decision on a Pending application.
    IF OLD."Status" IS DISTINCT FROM 'Pending' THEN
        RAISE EXCEPTION 'dietitian_application_already_reviewed';
    END IF;
    IF (NEW."ApplicationID", NEW."ApplicantUserID", NEW."FullName", NEW."Email", NEW."Specialization", NEW."Languages",
        NEW."OffersOnline", NEW."OffersInPerson", NEW."ProfessionalDescription", NEW."SubmittedAt")
       IS DISTINCT FROM
       (OLD."ApplicationID", OLD."ApplicantUserID", OLD."FullName", OLD."Email", OLD."Specialization", OLD."Languages",
        OLD."OffersOnline", OLD."OffersInPerson", OLD."ProfessionalDescription", OLD."SubmittedAt") THEN
        RAISE EXCEPTION 'dietitian_application_details_are_immutable';
    END IF;
    IF NEW."Status" NOT IN ('Approved', 'Rejected') THEN
        RAISE EXCEPTION 'dietitian_application_decision_invalid';
    END IF;

    actor := public.session_actor_user_id();
    IF actor IS NULL
       OR current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'
       OR NEW."ReviewedByUserID" IS DISTINCT FROM actor
       OR NOT EXISTS (SELECT 1 FROM public."Users" AS account WHERE account."UserID" = actor AND account."Role" = 'Admin') THEN
        RAISE EXCEPTION 'dietitian_application_requires_system_administrator';
    END IF;
    NEW."ReviewedAt" := now();

    IF NEW."Status" = 'Approved' AND NOT EXISTS (
        SELECT 1
        FROM public."Users" AS account
        JOIN public."Dietitians" AS dietitian ON dietitian."DietitianID" = account."UserID"
        WHERE account."UserID" = NEW."ApplicantUserID"
          AND account."Role" = 'Dietitian'
          AND dietitian."VerificationStatus" = 'Verified'
          AND dietitian."ClinicID" IS NULL
    ) THEN
        RAISE EXCEPTION 'dietitian_application_approval_incomplete';
    END IF;
    IF NEW."Status" = 'Rejected'
       AND EXISTS (SELECT 1 FROM public."Users" AS account WHERE account."UserID" = NEW."ApplicantUserID") THEN
        RAISE EXCEPTION 'dietitian_application_applicant_has_account';
    END IF;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS dietitian_applications_protect ON public."DietitianApplications";
CREATE TRIGGER dietitian_applications_protect
    BEFORE INSERT OR UPDATE OR DELETE ON public."DietitianApplications"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_dietitian_application();

DROP TRIGGER IF EXISTS dietitian_applications_no_truncate ON public."DietitianApplications";
CREATE TRIGGER dietitian_applications_no_truncate
    BEFORE TRUNCATE ON public."DietitianApplications"
    FOR EACH STATEMENT
    EXECUTE FUNCTION public.protect_dietitian_application();

-- 3. An applicant identity never creates its own Users row (Regular User profile).
CREATE OR REPLACE FUNCTION public.protect_dietitian_applicant_user()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF public.is_trusted_backend() THEN
        RETURN NEW;
    END IF;
    IF EXISTS (
        SELECT 1 FROM public."DietitianApplications" AS application
        WHERE application."ApplicantUserID" = NEW."UserID"
    ) THEN
        RAISE EXCEPTION 'dietitian_applicant_cannot_create_user_profile';
    END IF;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS users_protect_dietitian_applicant ON public."Users";
CREATE TRIGGER users_protect_dietitian_applicant
    BEFORE INSERT ON public."Users"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_dietitian_applicant_user();

-- 4. Privileges.
ALTER TABLE public."DietitianApplications" ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public."DietitianApplications" FROM PUBLIC;
DO $revoke_clients$
DECLARE
    client_role text;
BEGIN
    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        EXECUTE format('REVOKE ALL ON TABLE public."DietitianApplications" FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_dietitian_application() FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_dietitian_applicant_user() FROM %I', client_role);
    END LOOP;
END
$revoke_clients$;
REVOKE ALL ON FUNCTION public.protect_dietitian_application() FROM PUBLIC;
REVOKE ALL ON FUNCTION public.protect_dietitian_applicant_user() FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE ON TABLE public."DietitianApplications" TO smartnutrition_trusted;

-- 5. Verification.
DO $verify$
DECLARE
    problems text := '';
    before record;
    expected record;
    client_role text;
    privilege text;
BEGIN
    SELECT * INTO before FROM fr076_before;

    FOR expected IN
        SELECT * FROM (VALUES
            ('dietitian_applications_protect', 'public."DietitianApplications"', 'public.protect_dietitian_application()'),
            ('dietitian_applications_no_truncate', 'public."DietitianApplications"', 'public.protect_dietitian_application()'),
            ('users_protect_dietitian_applicant', 'public."Users"', 'public.protect_dietitian_applicant_user()'),
            ('users_protect_role', 'public."Users"', 'public.protect_user_role()'),
            ('dietitians_protect_verification', 'public."Dietitians"', 'public.protect_dietitian_verification()'),
            ('dietitians_protect_clinic', 'public."Dietitians"', 'public.protect_dietitian_clinic()'),
            ('dietitians_record_clinic_change', 'public."Dietitians"', 'public.record_dietitian_clinic_change()')
        ) AS item(name, relation, function_signature)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_trigger
            WHERE tgname = expected.name AND tgrelid = to_regclass(expected.relation)
              AND tgfoid = to_regprocedure(expected.function_signature) AND tgenabled = 'O' AND NOT tgisinternal
        ) THEN
            problems := problems || format('trigger %s; ', expected.name);
        END IF;
    END LOOP;

    FOR expected IN
        SELECT * FROM (VALUES ('protect_dietitian_application'), ('protect_dietitian_applicant_user')) AS item(name)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_proc
            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
              AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
        ) THEN
            problems := problems || format('function %s; ', expected.name);
        END IF;
    END LOOP;

    FOR expected IN
        SELECT * FROM (VALUES ('PK_DietitianApplications'), ('CK_DietitianApplications_Status'), ('CK_DietitianApplications_Modes'),
            ('CK_DietitianApplications_Review'), ('CK_DietitianApplications_Text'), ('FK_DietitianApplications_auth_users'),
            ('FK_DietitianApplications_Users_ReviewedByUserID')) AS item(name)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_constraint
            WHERE conname = expected.name AND conrelid = 'public."DietitianApplications"'::regclass AND convalidated
        ) THEN
            problems := problems || format('constraint %s; ', expected.name);
        END IF;
    END LOOP;

    FOR expected IN
        SELECT * FROM (VALUES ('UX_DietitianApplications_OnePendingPerApplicant'), ('UX_DietitianApplications_OneApprovedPerApplicant'),
            ('IX_DietitianApplications_Status_SubmittedAt'), ('IX_DietitianApplications_ReviewedByUserID')) AS item(name)
    LOOP
        IF to_regclass(format('public.%I', expected.name)) IS NULL THEN
            problems := problems || format('index %s; ', expected.name);
        END IF;
    END LOOP;

    IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."DietitianApplications"'::regclass)
       OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."DietitianApplications"'::regclass) THEN
        problems := problems || 'row-level security or policies; ';
    END IF;

    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER'] LOOP
            IF has_table_privilege(client_role, 'public."DietitianApplications"', privilege)
               <> (client_role = 'smartnutrition_trusted' AND privilege IN ('SELECT', 'INSERT', 'UPDATE')) THEN
                problems := problems || format('%s %s on DietitianApplications; ', client_role, privilege);
            END IF;
        END LOOP;
        IF has_function_privilege(client_role, 'public.protect_dietitian_application()', 'EXECUTE')
           OR has_function_privilege(client_role, 'public.protect_dietitian_applicant_user()', 'EXECUTE') THEN
            problems := problems || format('%s can execute an FR-076 function; ', client_role);
        END IF;
    END LOOP;

    IF (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before.user_hash THEN
        problems := problems || 'Users rows changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) <> before.dietitian_hash THEN
        problems := problems || 'Dietitians rows changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(l)::text, ',' ORDER BY l."DietitianID", l."LanguageName"), ''))
        FROM public."DietitianLanguages" AS l) <> before.language_hash THEN
        problems := problems || 'DietitianLanguages rows changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
        FROM pg_proc AS p
        WHERE p.pronamespace = 'public'::regnamespace
          AND p.proname IN ('protect_user_role', 'protect_dietitian_verification', 'protect_dietitian_clinic',
                            'record_dietitian_clinic_change', 'is_trusted_backend', 'session_actor_user_id')) <> before.function_hash THEN
        problems := problems || 'an existing protection function changed; ';
    END IF;
    IF (SELECT relacl::text FROM pg_class WHERE oid = 'public."Users"'::regclass) IS DISTINCT FROM before.users_acl THEN
        problems := problems || 'Users privileges changed; ';
    END IF;

    IF problems <> '' THEN
        RAISE EXCEPTION 'fr076: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr076: DietitianApplications and its protections are installed and verified';
END
$verify$;

COMMIT;
