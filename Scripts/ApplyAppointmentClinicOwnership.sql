-- FR-073 Clinic Appointments and Availability: appointment clinic ownership, attribution provenance,
-- dietitian clinic-membership history, protected clinic reassignment and availability audit.
-- Companion script for EF migration 20261215122420_AddAppointmentClinicOwnership. That migration
-- performs no DDL: it only verifies that this script has run (and refuses otherwise).
--
-- DEPLOYMENT ORDER (required):
--   1. Stop the API, including the hold sweeper. The script refuses to run while any session of the
--      API logins (smartnutrition_trusted, smartnutrition_api) is connected, and it locks the tables it
--      changes or fingerprints (lock_timeout 10s): if a lock cannot be taken it fails and changes nothing.
--   2. Run this script as the table owner (postgres), with explicit approval, against the isolated test
--      project only. Do not run it against the shared or production project without separate approval.
--   3. Verify (rolled-back trigger checks), then deploy and start the FR-073 API build. The FR-073 build
--      cannot run before this script (every appointment query reads the new columns), and the earlier
--      build cannot run FR-072 after it (it does not declare the acting clinic administrator).
-- It needs Scripts/ProposedSupabaseAuthRlsAndStorage.sql and Scripts/ApplyAppointmentHoldTimestamp.sql
-- (FR-068) first. It is idempotent and runs in one transaction: any failed check rolls everything back,
-- and it never repairs data it does not expect.
--
-- What it does:
--   0. Checks first: no API session is connected; btree_gist and pgcrypto exist; the FR-068 column and
--      appointment trigger exist; no Open availability window is inverted and no two Open windows of
--      one dietitian overlap; on the first application exactly 29 appointments exist (read-only audit
--      of 2026-12-15, isolated project), nothing of FR-073 exists yet, and the live appointments_read
--      and payments_access policies are exactly the pre-FR-073 definitions (compared by PostgreSQL's
--      own deparser against scratch copies created and dropped inside this transaction).
--   1. Appointments: nullable "ClinicID" (FK to Clinics, ON DELETE RESTRICT) and "ClinicAttribution"
--      (Booking | Independent | Unresolved, constant default 'Unresolved'), with check constraints
--      CK_Appointments_ClinicAttribution and CK_Appointments_ClinicAttributionClinic, and the index
--      IX_Appointments_ClinicID_StartsAt. Existing appointments are NOT backfilled: they read as
--      Unresolved with no clinic, because their original clinic cannot be established.
--   2. "DietitianClinicChanges" and "DietitianAvailabilityChanges": append-only histories with
--      row-level security on and no policies. Every privilege is revoked from PUBLIC, anon,
--      authenticated, service_role, smartnutrition_api and smartnutrition_trusted (service_role and
--      smartnutrition_trusted bypass RLS, so RLS alone is not relied on). No role is granted anything:
--      no application code reads these tables. Only the owner reads them; the triggers write with
--      owner rights, and the script verifies that the trigger functions own the tables.
--   3. EX_DietitianAvailability_Open_NoOverlap: no two Open windows of one dietitian overlap
--      (final safeguard behind the API's own overlap check and per-dietitian lock).
--   4. New trigger functions and triggers (SECURITY DEFINER, fixed search_path, EXECUTE revoked from
--      PUBLIC and every client and API role; PostgreSQL checks EXECUTE only when a trigger is created):
--        appointments_clinic_ownership   BEFORE INSERT OR UPDATE ON "Appointments"
--          - INSERT of a rescheduled replacement (RescheduledFromAppointmentID set) is accepted only
--            from the trusted backend inside the FR-065 reschedule transaction, which declares the
--            original with set_config('smartnutrition.reschedule_original_id', ..., true). The original
--            must exist, already be Rescheduled, have the same UserID and DietitianID, and have no other
--            replacement. Its ClinicID and ClinicAttribution are copied exactly (Unresolved stays
--            Unresolved). A JWT client can never create a replacement.
--          - any other INSERT gets the dietitian's clinic now (Booking) or none (Independent). Whatever
--            the caller sent is overwritten. The dietitian row is read FOR SHARE, so a concurrent
--            FR-072 removal (which locks it FOR UPDATE) is ordered before or after the booking.
--          - UPDATE: ClinicID, ClinicAttribution and RescheduledFromAppointmentID never change, for
--            any login.
--          It fires before appointments_protect_status: PostgreSQL fires triggers of the same timing
--          and event in name order, and 'appointments_c' sorts before 'appointments_p'. That FR-068
--          function is NOT replaced or changed by this script.
--        dietitians_protect_clinic        BEFORE INSERT OR UPDATE OF "ClinicID" ON "Dietitians"
--          - INSERT from a signed-in (JWT) session: ClinicID is forced to NULL.
--          - INSERT from any other session with a ClinicID: refused (clinic_assignment_requires_existing_dietitian).
--            Only an existing dietitian can be associated with a clinic, through the FR-072 flow.
--          - UPDATE needs the trusted backend with the transaction-local settings
--            smartnutrition.actor_user_id and smartnutrition.actor_role = 'ClinicAdmin', an actor whose
--            stored role is ClinicAdmin, and that actor managing the old clinic (if any) AND the new
--            clinic (if any). A transfer from clinic A to clinic B therefore needs both.
--          It fires before dietitians_protect_verification (name order); that function is NOT changed.
--        dietitians_record_clinic_change  AFTER UPDATE OF "ClinicID" ON "Dietitians"
--          - one "DietitianClinicChanges" row per real change, Source 'ClinicAdmin'
--        dietitian_availability_record_change  AFTER INSERT OR UPDATE OR DELETE ON "DietitianAvailability"
--          - one "DietitianAvailabilityChanges" row per change (Created, Edited, Removed, Deleted) with
--            before and after values. The actor is auth.uid() for a signed-in session (Dietitian,
--            ClinicAdmin or Admin by stored role), the declared clinic administrator for the trusted
--            backend (validated: ClinicAdmin who manages the dietitian's current clinic), 'Backend'
--            for the trusted backend without an actor, 'Database' otherwise
--        *_append_only / *_no_truncate on both history tables: no UPDATE, DELETE or TRUNCATE, for any login
--   5. Replaces the RLS policy appointments_read: a clinic manager reads only appointments whose
--      stored "ClinicID" is their clinic. Replaces payments_access: the existing branches are kept and a
--      clinic manager can also read an appointment deposit whose appointment's stored "ClinicID" is
--      their clinic. Both are created from the same text they are verified against.
--   6. Baseline rows: one 'Baseline' DietitianClinicChanges row per dietitian who has a clinic and no
--      history yet. It records the membership OBSERVED when this script ran, not the joining date.
--   7. Verifies: every existing appointment column (whole rows as JSON, minus the two new keys) and
--      every payment, dietitian, clinic, user, assignment and availability row unchanged; on the first
--      application exactly 29 appointments, all Unresolved with no clinic; triggers attached to the
--      right functions; the history tables owned by the trigger functions' owner without FORCE ROW
--      LEVEL SECURITY; function and table privileges; policies exactly as defined here.
-- It does not change protect_appointment_status, protect_dietitian_verification,
-- availability_clinic_manage, any other policy, Payments."ClinicID", or __EFMigrationsHistory.
-- Rollback: Scripts/RollbackAppointmentClinicOwnership.sql (discards ownership and history recorded since).

BEGIN;

-- Fail instead of waiting if any lock below is held by another session.
SET LOCAL lock_timeout = '10s';

-- 0a. The API and the hold sweeper must be stopped: their sessions would race the fingerprints, and
-- the earlier API build would keep running against the new schema.
DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr073: % sessions of the API logins are connected; stop the API and the hold sweeper first; nothing changed',
            api_sessions;
    END IF;
END
$api_stopped$;

-- 0b. Locks, always in this order (the rollback script uses the same order). ACCESS EXCLUSIVE where this
-- script changes the table definition, triggers or policies; SHARE ROW EXCLUSIVE on tables that only
-- gain referencing foreign keys; SHARE on a table that is only fingerprinted.
LOCK TABLE public."Appointments", public."DietitianAvailability", public."Payments", public."Dietitians"
    IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."Clinics", public."Users" IN SHARE ROW EXCLUSIVE MODE;
LOCK TABLE public."ClientAssignments" IN SHARE MODE;
DO $lock_histories$
BEGIN
    IF to_regclass('public."DietitianClinicChanges"') IS NOT NULL THEN
        LOCK TABLE public."DietitianClinicChanges" IN ACCESS EXCLUSIVE MODE;
    END IF;
    IF to_regclass('public."DietitianAvailabilityChanges"') IS NOT NULL THEN
        LOCK TABLE public."DietitianAvailabilityChanges" IN ACCESS EXCLUSIVE MODE;
    END IF;
END
$lock_histories$;

-- Fingerprints of everything that must not change, computed under the locks before any change. Whole
-- rows as JSON (NULL stays null, every live column is included), ordered by primary key. For
-- appointments the two FR-073 keys are removed, before and after, so the comparison covers exactly
-- the pre-existing columns.
CREATE TEMP TABLE fr073_before ON COMMIT DROP AS
SELECT
    (SELECT count(*) FROM public."Appointments") AS appointment_count,
    (SELECT md5(coalesce(string_agg((to_jsonb(a) - 'ClinicID' - 'ClinicAttribution')::text, ',' ORDER BY a."AppointmentID"), ''))
     FROM public."Appointments" AS a) AS appointment_hash,
    (SELECT count(*) FROM public."Payments") AS payment_count,
    (SELECT md5(coalesce(string_agg(to_jsonb(p)::text, ',' ORDER BY p."PaymentID"), '')) FROM public."Payments" AS p) AS payment_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) AS dietitian_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(c)::text, ',' ORDER BY c."ClinicID"), '')) FROM public."Clinics" AS c) AS clinic_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."DietitianID", s."UserID"), '')) FROM public."ClientAssignments" AS s) AS assignment_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(w)::text, ',' ORDER BY w."AvailabilityID"), '')) FROM public."DietitianAvailability" AS w) AS availability_hash,
    (SELECT count(*) FROM public."Payments" WHERE "ClinicID" IS NOT NULL) AS payments_with_clinic,
    NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'ClinicAttribution'
    ) AS first_application;

-- The two policy definitions this script replaces ('base', the pre-FR-073 text, identical to
-- Scripts/ProposedSupabaseAuthRlsAndStorage.sql and the rollback script) and installs ('fr073').
-- Every policy check and the policy creation below use this one table.
CREATE TEMP TABLE fr073_policy_definitions (
    policy_name name NOT NULL,
    relation regclass NOT NULL,
    version text NOT NULL,
    using_sql text NOT NULL,
    PRIMARY KEY (policy_name, version)
) ON COMMIT DROP;

INSERT INTO fr073_policy_definitions (policy_name, relation, version, using_sql) VALUES
('appointments_read', 'public."Appointments"', 'base', $base_appointments_read$
        "UserID" = auth.uid()
        OR "DietitianID" = auth.uid()
        OR public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Dietitians" AS dietitian
            JOIN public."Clinics" AS clinic ON clinic."ClinicID" = dietitian."ClinicID"
            WHERE dietitian."DietitianID" = public."Appointments"."DietitianID"
              AND clinic."ManagerUserID" = auth.uid()
        )
$base_appointments_read$),
('appointments_read', 'public."Appointments"', 'fr073', $fr073_appointments_read$
        "UserID" = auth.uid()
        OR "DietitianID" = auth.uid()
        OR public.is_admin()
        OR (
            "ClinicID" IS NOT NULL
            AND EXISTS (
                SELECT 1
                FROM public."Clinics" AS clinic
                WHERE clinic."ClinicID" = public."Appointments"."ClinicID"
                  AND clinic."ManagerUserID" = auth.uid()
            )
        )
$fr073_appointments_read$),
('payments_access', 'public."Payments"', 'base', $base_payments_access$
        "UserID" = auth.uid()
        OR public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Clinics" AS clinic
            WHERE clinic."ClinicID" = public."Payments"."ClinicID"
              AND clinic."ManagerUserID" = auth.uid()
        )
$base_payments_access$),
('payments_access', 'public."Payments"', 'fr073', $fr073_payments_access$
        "UserID" = auth.uid()
        OR public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Clinics" AS clinic
            WHERE clinic."ClinicID" = public."Payments"."ClinicID"
              AND clinic."ManagerUserID" = auth.uid()
        )
        OR (
            "Purpose" = 'AppointmentDeposit'
            AND EXISTS (
                SELECT 1
                FROM public."Appointments" AS appointment
                JOIN public."Clinics" AS clinic ON clinic."ClinicID" = appointment."ClinicID"
                WHERE appointment."AppointmentID" = public."Payments"."AppointmentID"
                  AND clinic."ManagerUserID" = auth.uid()
            )
        )
$fr073_payments_access$);

-- True when the live policy is exactly the given definition: PostgreSQL creates a scratch copy on the
-- same table, and command, permissive flag, roles, USING and WITH CHECK are compared as PostgreSQL
-- itself deparses them. The scratch copy is dropped again at once; it never outlives this transaction.
CREATE FUNCTION pg_temp.fr073_policy_matches(wanted_policy name, wanted_version text)
RETURNS boolean
LANGUAGE plpgsql
AS $policy_matches$
DECLARE
    definition record;
    scratch name := 'fr073_expected_' || wanted_policy;
    matches boolean;
BEGIN
    SELECT * INTO STRICT definition
    FROM fr073_policy_definitions
    WHERE policy_name = wanted_policy AND version = wanted_version;

    EXECUTE format('CREATE POLICY %I ON %s AS PERMISSIVE FOR SELECT TO authenticated USING (%s)',
        scratch, definition.relation, definition.using_sql);
    SELECT count(*) = 1 INTO matches
    FROM pg_policy AS live
    JOIN pg_policy AS expected
      ON expected.polrelid = live.polrelid AND expected.polname = scratch
    WHERE live.polrelid = definition.relation::oid
      AND live.polname = wanted_policy
      AND live.polcmd = expected.polcmd
      AND live.polpermissive = expected.polpermissive
      AND live.polroles = expected.polroles
      AND pg_get_expr(live.polqual, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(expected.polqual, expected.polrelid)
      AND pg_get_expr(live.polwithcheck, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(expected.polwithcheck, expected.polrelid);
    EXECUTE format('DROP POLICY %I ON %s', scratch, definition.relation);
    RETURN matches;
END
$policy_matches$;

-- 0c. Pre-checks. Stop before changing anything if the database is not in the expected state.
DO $precheck$
DECLARE
    -- Read-only audit of 2026-12-15 (isolated project): 29 appointments, none with a known clinic.
    expected_appointments constant bigint := 29;
    before_row record;
    overlapping bigint;
BEGIN
    SELECT * INTO before_row FROM fr073_before;

    IF NOT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'btree_gist') THEN
        RAISE EXCEPTION 'fr073: extension btree_gist is missing; nothing changed';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'pgcrypto') THEN
        RAISE EXCEPTION 'fr073: extension pgcrypto (gen_random_uuid) is missing; nothing changed';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'CreatedAt'
    ) THEN
        RAISE EXCEPTION 'fr073: Appointments."CreatedAt" is missing; apply Scripts/ApplyAppointmentHoldTimestamp.sql first';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'appointments_protect_status'
          AND tgrelid = 'public."Appointments"'::regclass
          AND tgenabled = 'O'
          AND NOT tgisinternal
    ) THEN
        RAISE EXCEPTION 'fr073: trigger appointments_protect_status is missing or disabled; nothing changed';
    END IF;
    IF to_regprocedure('public.is_trusted_backend()') IS NULL OR to_regprocedure('auth.uid()') IS NULL THEN
        RAISE EXCEPTION 'fr073: public.is_trusted_backend() or auth.uid() is missing; apply the base security script first';
    END IF;

    -- The exclusion constraint below cannot be built over an inverted Open window or overlapping ones.
    IF EXISTS (SELECT 1 FROM public."DietitianAvailability" WHERE "Status" = 'Open' AND NOT ("StartsAt" < "EndsAt")) THEN
        RAISE EXCEPTION 'fr073: an Open availability window does not start before it ends; nothing changed';
    END IF;
    SELECT count(*) INTO overlapping
    FROM public."DietitianAvailability" AS a
    JOIN public."DietitianAvailability" AS b
      ON a."DietitianID" = b."DietitianID"
     AND a."AvailabilityID" < b."AvailabilityID"
     AND a."Status" = 'Open' AND b."Status" = 'Open'
     AND a."StartsAt" < b."EndsAt" AND a."EndsAt" > b."StartsAt";
    IF overlapping > 0 THEN
        RAISE EXCEPTION 'fr073: % pairs of Open availability windows overlap; nothing changed', overlapping;
    END IF;

    IF before_row.first_application THEN
        IF before_row.appointment_count <> expected_appointments THEN
            RAISE EXCEPTION 'fr073: expected % appointments before the first application, found %; nothing changed',
                expected_appointments, before_row.appointment_count;
        END IF;
        IF EXISTS (
            SELECT 1 FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'ClinicID'
        ) THEN
            RAISE EXCEPTION 'fr073: Appointments."ClinicID" exists without "ClinicAttribution"; unexpected partial state, nothing changed';
        END IF;
        IF to_regclass('public."DietitianClinicChanges"') IS NOT NULL
           OR to_regclass('public."DietitianAvailabilityChanges"') IS NOT NULL THEN
            RAISE EXCEPTION 'fr073: history tables exist before the first application; unexpected partial state, nothing changed';
        END IF;
        IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'EX_DietitianAvailability_Open_NoOverlap'
                   AND conrelid = 'public."DietitianAvailability"'::regclass) THEN
            RAISE EXCEPTION 'fr073: the open-window exclusion constraint exists before the first application; unexpected partial state, nothing changed';
        END IF;
        -- Refuse to overwrite a policy that is not exactly the pre-FR-073 definition.
        IF NOT pg_temp.fr073_policy_matches('appointments_read', 'base') THEN
            RAISE EXCEPTION 'fr073: the live appointments_read policy is not the expected pre-FR-073 definition; nothing changed';
        END IF;
        IF NOT pg_temp.fr073_policy_matches('payments_access', 'base') THEN
            RAISE EXCEPTION 'fr073: the live payments_access policy is not the expected pre-FR-073 definition; nothing changed';
        END IF;
    END IF;
END
$precheck$;

-- 1. Appointment ownership columns. The constant default does not rewrite rows: existing
-- appointments read as 'Unresolved' and keep "ClinicID" NULL. No backfill.
ALTER TABLE public."Appointments"
    ADD COLUMN IF NOT EXISTS "ClinicID" uuid NULL;
ALTER TABLE public."Appointments"
    ADD COLUMN IF NOT EXISTS "ClinicAttribution" character varying(20) NOT NULL DEFAULT 'Unresolved';

DO $appointment_constraints$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_Appointments_Clinics_ClinicID'
                   AND conrelid = 'public."Appointments"'::regclass) THEN
        ALTER TABLE public."Appointments"
            ADD CONSTRAINT "FK_Appointments_Clinics_ClinicID" FOREIGN KEY ("ClinicID")
            REFERENCES public."Clinics" ("ClinicID") ON DELETE RESTRICT;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_Appointments_ClinicAttribution'
                   AND conrelid = 'public."Appointments"'::regclass) THEN
        ALTER TABLE public."Appointments"
            ADD CONSTRAINT "CK_Appointments_ClinicAttribution"
            CHECK ("ClinicAttribution" IN ('Booking', 'Independent', 'Unresolved'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_Appointments_ClinicAttributionClinic'
                   AND conrelid = 'public."Appointments"'::regclass) THEN
        ALTER TABLE public."Appointments"
            ADD CONSTRAINT "CK_Appointments_ClinicAttributionClinic"
            CHECK (("ClinicAttribution" = 'Booking' AND "ClinicID" IS NOT NULL)
                OR ("ClinicAttribution" IN ('Independent', 'Unresolved') AND "ClinicID" IS NULL));
    END IF;
END
$appointment_constraints$;

CREATE INDEX IF NOT EXISTS "IX_Appointments_ClinicID_StartsAt"
    ON public."Appointments" ("ClinicID", "StartsAt")
    WHERE "ClinicID" IS NOT NULL;

-- 2. Append-only histories.
CREATE TABLE IF NOT EXISTS public."DietitianClinicChanges" (
    "ChangeID" uuid NOT NULL DEFAULT gen_random_uuid(),
    "DietitianID" uuid NOT NULL,
    "PreviousClinicID" uuid NULL,
    "NewClinicID" uuid NULL,
    "ChangedAt" timestamp with time zone NOT NULL DEFAULT clock_timestamp(),
    "ChangedByUserID" uuid NULL,
    "Source" character varying(20) NOT NULL,
    CONSTRAINT "PK_DietitianClinicChanges" PRIMARY KEY ("ChangeID"),
    CONSTRAINT "FK_DietitianClinicChanges_Dietitians_DietitianID" FOREIGN KEY ("DietitianID")
        REFERENCES public."Dietitians" ("DietitianID") ON DELETE RESTRICT,
    CONSTRAINT "FK_DietitianClinicChanges_Clinics_PreviousClinicID" FOREIGN KEY ("PreviousClinicID")
        REFERENCES public."Clinics" ("ClinicID") ON DELETE RESTRICT,
    CONSTRAINT "FK_DietitianClinicChanges_Clinics_NewClinicID" FOREIGN KEY ("NewClinicID")
        REFERENCES public."Clinics" ("ClinicID") ON DELETE RESTRICT,
    CONSTRAINT "FK_DietitianClinicChanges_Users_ChangedByUserID" FOREIGN KEY ("ChangedByUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT,
    CONSTRAINT "CK_DietitianClinicChanges_Source" CHECK ("Source" IN ('ClinicAdmin', 'Baseline')),
    CONSTRAINT "CK_DietitianClinicChanges_Shape" CHECK (
        ("Source" = 'ClinicAdmin' AND "ChangedByUserID" IS NOT NULL AND "PreviousClinicID" IS DISTINCT FROM "NewClinicID")
        OR ("Source" = 'Baseline' AND "ChangedByUserID" IS NULL AND "PreviousClinicID" IS NULL AND "NewClinicID" IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS "IX_DietitianClinicChanges_DietitianID_ChangedAt"
    ON public."DietitianClinicChanges" ("DietitianID", "ChangedAt");
CREATE INDEX IF NOT EXISTS "IX_DietitianClinicChanges_PreviousClinicID"
    ON public."DietitianClinicChanges" ("PreviousClinicID");
CREATE INDEX IF NOT EXISTS "IX_DietitianClinicChanges_NewClinicID"
    ON public."DietitianClinicChanges" ("NewClinicID");
CREATE INDEX IF NOT EXISTS "IX_DietitianClinicChanges_ChangedByUserID"
    ON public."DietitianClinicChanges" ("ChangedByUserID");

-- "AvailabilityID" has no foreign key on purpose: the history outlives a window that is ever hard-deleted.
CREATE TABLE IF NOT EXISTS public."DietitianAvailabilityChanges" (
    "ChangeID" uuid NOT NULL DEFAULT gen_random_uuid(),
    "AvailabilityID" uuid NOT NULL,
    "DietitianID" uuid NOT NULL,
    "Action" character varying(20) NOT NULL,
    "ActorUserID" uuid NULL,
    "ActorType" character varying(20) NOT NULL,
    "ChangedAt" timestamp with time zone NOT NULL DEFAULT clock_timestamp(),
    "PreviousStartsAt" timestamp with time zone NULL,
    "PreviousEndsAt" timestamp with time zone NULL,
    "PreviousMode" character varying(20) NULL,
    "PreviousStatus" character varying(25) NULL,
    "NewStartsAt" timestamp with time zone NULL,
    "NewEndsAt" timestamp with time zone NULL,
    "NewMode" character varying(20) NULL,
    "NewStatus" character varying(25) NULL,
    CONSTRAINT "PK_DietitianAvailabilityChanges" PRIMARY KEY ("ChangeID"),
    CONSTRAINT "FK_DietitianAvailabilityChanges_Dietitians_DietitianID" FOREIGN KEY ("DietitianID")
        REFERENCES public."Dietitians" ("DietitianID") ON DELETE RESTRICT,
    CONSTRAINT "FK_DietitianAvailabilityChanges_Users_ActorUserID" FOREIGN KEY ("ActorUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT,
    CONSTRAINT "CK_DietitianAvailabilityChanges_Action" CHECK ("Action" IN ('Created', 'Edited', 'Removed', 'Deleted')),
    CONSTRAINT "CK_DietitianAvailabilityChanges_ActorType"
        CHECK ("ActorType" IN ('Dietitian', 'ClinicAdmin', 'Admin', 'Backend', 'Database')),
    CONSTRAINT "CK_DietitianAvailabilityChanges_Actor" CHECK (
        ("ActorType" IN ('Dietitian', 'ClinicAdmin', 'Admin') AND "ActorUserID" IS NOT NULL)
        OR ("ActorType" IN ('Backend', 'Database') AND "ActorUserID" IS NULL))
);
CREATE INDEX IF NOT EXISTS "IX_DietitianAvailabilityChanges_AvailabilityID_ChangedAt"
    ON public."DietitianAvailabilityChanges" ("AvailabilityID", "ChangedAt");
CREATE INDEX IF NOT EXISTS "IX_DietitianAvailabilityChanges_DietitianID_ChangedAt"
    ON public."DietitianAvailabilityChanges" ("DietitianID", "ChangedAt");
CREATE INDEX IF NOT EXISTS "IX_DietitianAvailabilityChanges_ActorUserID"
    ON public."DietitianAvailabilityChanges" ("ActorUserID");

ALTER TABLE public."DietitianClinicChanges" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."DietitianAvailabilityChanges" ENABLE ROW LEVEL SECURITY;

-- Supabase default privileges give anon, authenticated and service_role full access to new tables, and
-- service_role and smartnutrition_trusted bypass RLS. Revoke everything from every client and API role
-- and grant nothing: no application code reads these tables. The triggers write with owner rights.
DO $grants$
DECLARE
    history_table text;
    client_role text;
BEGIN
    FOREACH history_table IN ARRAY ARRAY['DietitianClinicChanges', 'DietitianAvailabilityChanges'] LOOP
        EXECUTE format('REVOKE ALL ON public.%I FROM PUBLIC', history_table);
        FOREACH client_role IN ARRAY ARRAY['anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = client_role) THEN
                EXECUTE format('REVOKE ALL ON public.%I FROM %I', history_table, client_role);
            END IF;
        END LOOP;
    END LOOP;
END
$grants$;

-- 3. Final overlap safeguard for Open availability windows (touching ends do not overlap, as in the API).
DO $availability_overlap$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'EX_DietitianAvailability_Open_NoOverlap'
                   AND conrelid = 'public."DietitianAvailability"'::regclass) THEN
        ALTER TABLE public."DietitianAvailability"
            ADD CONSTRAINT "EX_DietitianAvailability_Open_NoOverlap"
            EXCLUDE USING gist (
                "DietitianID" WITH =,
                tstzrange("StartsAt", "EndsAt", '[)') WITH &&
            )
            WHERE ("Status" = 'Open');
    END IF;
END
$availability_overlap$;

-- 4. Functions and triggers.

-- The acting user declared by the trusted backend for this transaction (set_config(..., true)).
-- Callers must check public.is_trusted_backend() before relying on it. Malformed values read as NULL.
CREATE OR REPLACE FUNCTION public.session_actor_user_id()
RETURNS uuid
LANGUAGE plpgsql
STABLE
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    raw text := NULLIF(current_setting('smartnutrition.actor_user_id', true), '');
BEGIN
    IF raw IS NULL THEN
        RETURN NULL;
    END IF;
    RETURN raw::uuid;
EXCEPTION
    WHEN invalid_text_representation THEN
        RETURN NULL;
END;
$$;

CREATE OR REPLACE FUNCTION public.assign_appointment_clinic()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    original_clinic uuid;
    original_attribution text;
    original_user uuid;
    original_dietitian uuid;
    original_status text;
    dietitian_clinic uuid;
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF NEW."RescheduledFromAppointmentID" IS NOT NULL THEN
            -- FR-065 replacement. Only the trusted reschedule transaction creates one, and it names the
            -- original it is replacing in a transaction-local setting. A JWT client can never create one.
            IF NOT public.is_trusted_backend() THEN
                RAISE EXCEPTION 'appointment_reschedule_requires_trusted_backend';
            END IF;
            IF current_setting('smartnutrition.reschedule_original_id', true)
               IS DISTINCT FROM NEW."RescheduledFromAppointmentID"::text THEN
                RAISE EXCEPTION 'appointment_reschedule_not_authorised';
            END IF;

            SELECT original."ClinicID", original."ClinicAttribution", original."UserID",
                   original."DietitianID", original."Status"
            INTO original_clinic, original_attribution, original_user, original_dietitian, original_status
            FROM public."Appointments" AS original
            WHERE original."AppointmentID" = NEW."RescheduledFromAppointmentID"
            FOR UPDATE;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'appointment_reschedule_original_missing';
            END IF;
            IF original_status IS DISTINCT FROM 'Rescheduled'
               OR original_user IS NULL
               OR original_user IS DISTINCT FROM NEW."UserID"
               OR original_dietitian IS DISTINCT FROM NEW."DietitianID" THEN
                RAISE EXCEPTION 'appointment_reschedule_original_mismatch';
            END IF;
            IF EXISTS (
                SELECT 1 FROM public."Appointments" AS other
                WHERE other."RescheduledFromAppointmentID" = NEW."RescheduledFromAppointmentID"
                  AND other."AppointmentID" <> NEW."AppointmentID"
            ) THEN
                RAISE EXCEPTION 'appointment_reschedule_already_replaced';
            END IF;

            -- Copied exactly, also Unresolved; whatever the caller sent is overwritten.
            NEW."ClinicID" := original_clinic;
            NEW."ClinicAttribution" := original_attribution;
            RETURN NEW;
        END IF;

        -- New booking: the dietitian's clinic at this moment, never a caller-supplied value. FOR SHARE
        -- orders this insert with a concurrent FR-072 add or remove (which locks the row FOR UPDATE).
        SELECT dietitian."ClinicID"
        INTO dietitian_clinic
        FROM public."Dietitians" AS dietitian
        WHERE dietitian."DietitianID" = NEW."DietitianID"
        FOR SHARE;
        IF dietitian_clinic IS NULL THEN
            NEW."ClinicID" := NULL;
            NEW."ClinicAttribution" := 'Independent';
        ELSE
            NEW."ClinicID" := dietitian_clinic;
            NEW."ClinicAttribution" := 'Booking';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW."ClinicID" IS DISTINCT FROM OLD."ClinicID"
       OR NEW."ClinicAttribution" IS DISTINCT FROM OLD."ClinicAttribution" THEN
        RAISE EXCEPTION 'appointment_clinic_is_immutable';
    END IF;
    -- The replacement link decides inherited ownership, so it cannot be added or changed later.
    IF NEW."RescheduledFromAppointmentID" IS DISTINCT FROM OLD."RescheduledFromAppointmentID" THEN
        RAISE EXCEPTION 'appointment_reschedule_link_is_immutable';
    END IF;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS appointments_clinic_ownership ON public."Appointments";
CREATE TRIGGER appointments_clinic_ownership
    BEFORE INSERT OR UPDATE ON public."Appointments"
    FOR EACH ROW
    EXECUTE FUNCTION public.assign_appointment_clinic();

CREATE OR REPLACE FUNCTION public.protect_dietitian_clinic()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    actor uuid;
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF NEW."ClinicID" IS NULL THEN
            RETURN NEW;
        END IF;
        -- A dietitian creating their own profile (signed-in session) cannot choose a clinic.
        IF NOT public.is_trusted_backend() AND auth.uid() IS NOT NULL THEN
            NEW."ClinicID" := NULL;
            RETURN NEW;
        END IF;
        -- Any other session: refused loudly. Only an existing dietitian is associated with a clinic,
        -- through the FR-072 flow (an UPDATE below). There is no seeding or onboarding bypass.
        RAISE EXCEPTION 'clinic_assignment_requires_existing_dietitian';
    END IF;

    IF NEW."ClinicID" IS NOT DISTINCT FROM OLD."ClinicID" THEN
        RETURN NEW;
    END IF;

    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'clinic_change_requires_clinic_administrator';
    END IF;

    actor := public.session_actor_user_id();
    IF actor IS NULL
       OR current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'ClinicAdmin'
       OR NOT EXISTS (
           SELECT 1 FROM public."Users" AS account
           WHERE account."UserID" = actor AND account."Role" = 'ClinicAdmin'
       ) THEN
        RAISE EXCEPTION 'clinic_change_requires_clinic_administrator';
    END IF;

    IF OLD."ClinicID" IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM public."Clinics" AS clinic
        WHERE clinic."ClinicID" = OLD."ClinicID" AND clinic."ManagerUserID" = actor
    ) THEN
        RAISE EXCEPTION 'clinic_change_not_authorised';
    END IF;
    IF NEW."ClinicID" IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM public."Clinics" AS clinic
        WHERE clinic."ClinicID" = NEW."ClinicID" AND clinic."ManagerUserID" = actor
    ) THEN
        RAISE EXCEPTION 'clinic_change_not_authorised';
    END IF;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS dietitians_protect_clinic ON public."Dietitians";
CREATE TRIGGER dietitians_protect_clinic
    BEFORE INSERT OR UPDATE OF "ClinicID" ON public."Dietitians"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_dietitian_clinic();

CREATE OR REPLACE FUNCTION public.record_dietitian_clinic_change()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NEW."ClinicID" IS NOT DISTINCT FROM OLD."ClinicID" THEN
        RETURN NULL;
    END IF;
    -- dietitians_protect_clinic has already required an authorised administrator for this change.
    INSERT INTO public."DietitianClinicChanges"
        ("DietitianID", "PreviousClinicID", "NewClinicID", "ChangedByUserID", "Source")
    VALUES (
        NEW."DietitianID",
        OLD."ClinicID",
        NEW."ClinicID",
        public.session_actor_user_id(),
        'ClinicAdmin');
    RETURN NULL;
END;
$$;

DROP TRIGGER IF EXISTS dietitians_record_clinic_change ON public."Dietitians";
CREATE TRIGGER dietitians_record_clinic_change
    AFTER UPDATE OF "ClinicID" ON public."Dietitians"
    FOR EACH ROW
    EXECUTE FUNCTION public.record_dietitian_clinic_change();

CREATE OR REPLACE FUNCTION public.record_availability_change()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    window_dietitian uuid;
    actor uuid;
    actor_kind text;
    signed_in uuid;
    signed_in_role text;
    change_action text;
BEGIN
    IF TG_OP = 'UPDATE'
       AND NEW."DietitianID" IS NOT DISTINCT FROM OLD."DietitianID"
       AND NEW."StartsAt" IS NOT DISTINCT FROM OLD."StartsAt"
       AND NEW."EndsAt" IS NOT DISTINCT FROM OLD."EndsAt"
       AND NEW."Mode" IS NOT DISTINCT FROM OLD."Mode"
       AND NEW."Status" IS NOT DISTINCT FROM OLD."Status" THEN
        RETURN NULL;
    END IF;

    window_dietitian := CASE WHEN TG_OP = 'DELETE' THEN OLD."DietitianID" ELSE NEW."DietitianID" END;

    IF public.is_trusted_backend() THEN
        actor := public.session_actor_user_id();
        IF actor IS NULL THEN
            actor_kind := 'Backend';
        ELSE
            -- A declared actor must be a clinic administrator of the dietitian's current clinic.
            IF current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'ClinicAdmin'
               OR NOT EXISTS (
                   SELECT 1
                   FROM public."Users" AS account
                   JOIN public."Clinics" AS clinic ON clinic."ManagerUserID" = account."UserID"
                   JOIN public."Dietitians" AS dietitian ON dietitian."ClinicID" = clinic."ClinicID"
                   WHERE account."UserID" = actor
                     AND account."Role" = 'ClinicAdmin'
                     AND dietitian."DietitianID" = window_dietitian
               ) THEN
                RAISE EXCEPTION 'availability_change_not_authorised';
            END IF;
            actor_kind := 'ClinicAdmin';
        END IF;
    ELSE
        signed_in := auth.uid();
        IF signed_in IS NULL THEN
            actor_kind := 'Database';
            actor := NULL;
        ELSE
            SELECT account."Role" INTO signed_in_role
            FROM public."Users" AS account
            WHERE account."UserID" = signed_in;
            actor := signed_in;
            actor_kind := CASE signed_in_role
                WHEN 'Dietitian' THEN 'Dietitian'
                WHEN 'ClinicAdmin' THEN 'ClinicAdmin'
                WHEN 'Admin' THEN 'Admin'
            END;
            IF actor_kind IS NULL THEN
                RAISE EXCEPTION 'availability_change_not_authorised';
            END IF;
        END IF;
    END IF;

    change_action := CASE
        WHEN TG_OP = 'INSERT' THEN 'Created'
        WHEN TG_OP = 'DELETE' THEN 'Deleted'
        WHEN OLD."Status" = 'Open' AND NEW."Status" = 'Removed' THEN 'Removed'
        ELSE 'Edited'
    END;

    INSERT INTO public."DietitianAvailabilityChanges" (
        "AvailabilityID", "DietitianID", "Action", "ActorUserID", "ActorType",
        "PreviousStartsAt", "PreviousEndsAt", "PreviousMode", "PreviousStatus",
        "NewStartsAt", "NewEndsAt", "NewMode", "NewStatus")
    VALUES (
        CASE WHEN TG_OP = 'DELETE' THEN OLD."AvailabilityID" ELSE NEW."AvailabilityID" END,
        window_dietitian,
        change_action,
        actor,
        actor_kind,
        CASE WHEN TG_OP <> 'INSERT' THEN OLD."StartsAt" END,
        CASE WHEN TG_OP <> 'INSERT' THEN OLD."EndsAt" END,
        CASE WHEN TG_OP <> 'INSERT' THEN OLD."Mode" END,
        CASE WHEN TG_OP <> 'INSERT' THEN OLD."Status" END,
        CASE WHEN TG_OP <> 'DELETE' THEN NEW."StartsAt" END,
        CASE WHEN TG_OP <> 'DELETE' THEN NEW."EndsAt" END,
        CASE WHEN TG_OP <> 'DELETE' THEN NEW."Mode" END,
        CASE WHEN TG_OP <> 'DELETE' THEN NEW."Status" END);
    RETURN NULL;
END;
$$;

DROP TRIGGER IF EXISTS dietitian_availability_record_change ON public."DietitianAvailability";
CREATE TRIGGER dietitian_availability_record_change
    AFTER INSERT OR UPDATE OR DELETE ON public."DietitianAvailability"
    FOR EACH ROW
    EXECUTE FUNCTION public.record_availability_change();

CREATE OR REPLACE FUNCTION public.protect_audit_history()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION 'audit_history_is_append_only';
END;
$$;

DROP TRIGGER IF EXISTS dietitian_clinic_changes_append_only ON public."DietitianClinicChanges";
CREATE TRIGGER dietitian_clinic_changes_append_only
    BEFORE UPDATE OR DELETE ON public."DietitianClinicChanges"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_audit_history();
DROP TRIGGER IF EXISTS dietitian_clinic_changes_no_truncate ON public."DietitianClinicChanges";
CREATE TRIGGER dietitian_clinic_changes_no_truncate
    BEFORE TRUNCATE ON public."DietitianClinicChanges"
    FOR EACH STATEMENT
    EXECUTE FUNCTION public.protect_audit_history();
DROP TRIGGER IF EXISTS dietitian_availability_changes_append_only ON public."DietitianAvailabilityChanges";
CREATE TRIGGER dietitian_availability_changes_append_only
    BEFORE UPDATE OR DELETE ON public."DietitianAvailabilityChanges"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_audit_history();
DROP TRIGGER IF EXISTS dietitian_availability_changes_no_truncate ON public."DietitianAvailabilityChanges";
CREATE TRIGGER dietitian_availability_changes_no_truncate
    BEFORE TRUNCATE ON public."DietitianAvailabilityChanges"
    FOR EACH STATEMENT
    EXECUTE FUNCTION public.protect_audit_history();

-- No role but the owner may call these functions. Triggers do not need EXECUTE at fire time, and
-- session_actor_user_id() is only called from the SECURITY DEFINER functions above.
DO $function_grants$
DECLARE
    fr073_function text;
    client_role text;
BEGIN
    FOREACH fr073_function IN ARRAY ARRAY['public.session_actor_user_id()', 'public.assign_appointment_clinic()',
        'public.protect_dietitian_clinic()', 'public.record_dietitian_clinic_change()',
        'public.record_availability_change()', 'public.protect_audit_history()'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', fr073_function);
        FOREACH client_role IN ARRAY ARRAY['anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = client_role) THEN
                EXECUTE format('REVOKE ALL ON FUNCTION %s FROM %I', fr073_function, client_role);
            END IF;
        END LOOP;
    END LOOP;
END
$function_grants$;

-- 5. Clinic managers read appointments and deposits by stored ownership only. On a re-run the live
-- policies must already be the FR-073 definitions; anything else is refused, never overwritten.
DO $policies$
DECLARE
    first_run boolean;
    definition record;
BEGIN
    SELECT first_application INTO first_run FROM fr073_before;
    IF NOT first_run THEN
        IF NOT pg_temp.fr073_policy_matches('appointments_read', 'fr073') THEN
            RAISE EXCEPTION 'fr073: the live appointments_read policy is neither pre-FR-073 nor FR-073; rolled back';
        END IF;
        IF NOT pg_temp.fr073_policy_matches('payments_access', 'fr073') THEN
            RAISE EXCEPTION 'fr073: the live payments_access policy is neither pre-FR-073 nor FR-073; rolled back';
        END IF;
    END IF;

    FOR definition IN SELECT * FROM fr073_policy_definitions WHERE version = 'fr073' ORDER BY policy_name LOOP
        EXECUTE format('DROP POLICY IF EXISTS %I ON %s', definition.policy_name, definition.relation);
        EXECUTE format('CREATE POLICY %I ON %s AS PERMISSIVE FOR SELECT TO authenticated USING (%s)',
            definition.policy_name, definition.relation, definition.using_sql);
    END LOOP;
END
$policies$;

-- 6. Baseline: memberships observed now (not joining dates), once per dietitian without history.
INSERT INTO public."DietitianClinicChanges" ("DietitianID", "PreviousClinicID", "NewClinicID", "ChangedByUserID", "Source")
SELECT dietitian."DietitianID", NULL, dietitian."ClinicID", NULL, 'Baseline'
FROM public."Dietitians" AS dietitian
WHERE dietitian."ClinicID" IS NOT NULL
  AND NOT EXISTS (
      SELECT 1 FROM public."DietitianClinicChanges" AS history
      WHERE history."DietitianID" = dietitian."DietitianID"
  );

-- 7. Verify.
DO $trigger_check$
DECLARE
    missing text;
BEGIN
    -- Each trigger: on the right table, calling the right function, enabled.
    SELECT string_agg(expected.name, ', ') INTO missing
    FROM (VALUES
        ('appointments_clinic_ownership', 'public."Appointments"', 'public.assign_appointment_clinic()'),
        ('appointments_protect_status', 'public."Appointments"', 'public.protect_appointment_status()'),
        ('dietitians_protect_clinic', 'public."Dietitians"', 'public.protect_dietitian_clinic()'),
        ('dietitians_protect_verification', 'public."Dietitians"', 'public.protect_dietitian_verification()'),
        ('dietitians_record_clinic_change', 'public."Dietitians"', 'public.record_dietitian_clinic_change()'),
        ('dietitian_availability_record_change', 'public."DietitianAvailability"', 'public.record_availability_change()'),
        ('dietitian_clinic_changes_append_only', 'public."DietitianClinicChanges"', 'public.protect_audit_history()'),
        ('dietitian_clinic_changes_no_truncate', 'public."DietitianClinicChanges"', 'public.protect_audit_history()'),
        ('dietitian_availability_changes_append_only', 'public."DietitianAvailabilityChanges"', 'public.protect_audit_history()'),
        ('dietitian_availability_changes_no_truncate', 'public."DietitianAvailabilityChanges"', 'public.protect_audit_history()')
    ) AS expected(name, relation, function_signature)
    WHERE NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = expected.name
          AND tgrelid = expected.relation::regclass
          AND tgfoid = to_regprocedure(expected.function_signature)
          AND tgenabled = 'O'
          AND NOT tgisinternal
    );
    IF missing IS NOT NULL THEN
        RAISE EXCEPTION 'fr073: triggers missing, disabled or calling the wrong function: %; rolled back', missing;
    END IF;

    SELECT string_agg(expected.name, ', ') INTO missing
    FROM (VALUES ('assign_appointment_clinic'), ('protect_dietitian_clinic'), ('record_dietitian_clinic_change'),
                 ('record_availability_change'), ('protect_audit_history')) AS expected(name)
    WHERE NOT EXISTS (
        SELECT 1 FROM pg_proc
        WHERE pronamespace = 'public'::regnamespace
          AND proname = expected.name
          AND prosecdef
          AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
    );
    IF missing IS NOT NULL THEN
        RAISE EXCEPTION 'fr073: functions without SECURITY DEFINER or the fixed search_path: %; rolled back', missing;
    END IF;

    IF NOT pg_temp.fr073_policy_matches('appointments_read', 'fr073') THEN
        RAISE EXCEPTION 'fr073: appointments_read is not the FR-073 definition; rolled back';
    END IF;
    IF NOT pg_temp.fr073_policy_matches('payments_access', 'fr073') THEN
        RAISE EXCEPTION 'fr073: payments_access is not the FR-073 definition; rolled back';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_class WHERE oid IN ('public."DietitianClinicChanges"'::regclass::oid,
                   'public."DietitianAvailabilityChanges"'::regclass::oid) AND NOT relrowsecurity)
       OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid IN ('public."DietitianClinicChanges"'::regclass::oid,
                   'public."DietitianAvailabilityChanges"'::regclass::oid)) THEN
        RAISE EXCEPTION 'fr073: history tables must have row-level security on and no policies; rolled back';
    END IF;

    -- RLS with no policies admits only the table owner (without FORCE) or a BYPASSRLS role. The writing
    -- trigger functions are SECURITY DEFINER, so they must be owned by the owner of the table they write.
    IF EXISTS (
        SELECT 1
        FROM (VALUES
            ('public."DietitianClinicChanges"', 'public.record_dietitian_clinic_change()'),
            ('public."DietitianAvailabilityChanges"', 'public.record_availability_change()')
        ) AS expected(relation, function_signature)
        JOIN pg_class AS history ON history.oid = expected.relation::regclass::oid
        JOIN pg_proc AS writer ON writer.oid = expected.function_signature::regprocedure::oid
        WHERE history.relowner <> writer.proowner OR history.relforcerowsecurity
    ) THEN
        RAISE EXCEPTION 'fr073: a history table is not owned by its trigger function''s owner, or forces row-level security; rolled back';
    END IF;
END
$trigger_check$;

-- Actual privileges, as PostgreSQL resolves them (role membership included). RLS is not relied on.
DO $privilege_check$
DECLARE
    history_table text;
    fr073_function text;
    client_role text;
    privilege text;
    violations text := '';
BEGIN
    FOREACH history_table IN ARRAY ARRAY['public."DietitianClinicChanges"', 'public."DietitianAvailabilityChanges"'] LOOP
        FOREACH client_role IN ARRAY ARRAY['anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted'] LOOP
            CONTINUE WHEN NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = client_role);
            FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER'] LOOP
                IF has_table_privilege(client_role, history_table, privilege) THEN
                    violations := violations || format('%s has %s on %s; ', client_role, privilege, history_table);
                END IF;
            END LOOP;
        END LOOP;
    END LOOP;

    FOREACH fr073_function IN ARRAY ARRAY['public.session_actor_user_id()', 'public.assign_appointment_clinic()',
        'public.protect_dietitian_clinic()', 'public.record_dietitian_clinic_change()',
        'public.record_availability_change()', 'public.protect_audit_history()'] LOOP
        IF EXISTS (
            SELECT 1 FROM pg_proc AS fn, aclexplode(coalesce(fn.proacl, acldefault('f', fn.proowner))) AS acl
            WHERE fn.oid = fr073_function::regprocedure AND acl.grantee = 0
        ) THEN
            violations := violations || format('PUBLIC can execute %s; ', fr073_function);
        END IF;
        FOREACH client_role IN ARRAY ARRAY['anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted'] LOOP
            CONTINUE WHEN NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = client_role);
            IF has_function_privilege(client_role, fr073_function, 'EXECUTE') THEN
                violations := violations || format('%s can execute %s; ', client_role, fr073_function);
            END IF;
        END LOOP;
    END LOOP;

    IF violations <> '' THEN
        RAISE EXCEPTION 'fr073: unexpected privileges: %rolled back', violations;
    END IF;
END
$privilege_check$;

DO $verify$
DECLARE
    before_row record;
    appointment_count bigint;
    appointment_hash text;
    unresolved bigint;
    with_clinic bigint;
    baseline_rows bigint;
    members bigint;
BEGIN
    SELECT * INTO before_row FROM fr073_before;

    SELECT count(*), md5(coalesce(string_agg((to_jsonb(a) - 'ClinicID' - 'ClinicAttribution')::text, ',' ORDER BY a."AppointmentID"), ''))
    INTO appointment_count, appointment_hash
    FROM public."Appointments" AS a;
    IF appointment_count <> before_row.appointment_count OR appointment_hash <> before_row.appointment_hash THEN
        RAISE EXCEPTION 'fr073: appointment rows changed; rolled back';
    END IF;

    IF (SELECT count(*) FROM public."Payments") <> before_row.payment_count
       OR (SELECT md5(coalesce(string_agg(to_jsonb(p)::text, ',' ORDER BY p."PaymentID"), '')) FROM public."Payments" AS p) <> before_row.payment_hash
       OR (SELECT count(*) FROM public."Payments" WHERE "ClinicID" IS NOT NULL) <> before_row.payments_with_clinic THEN
        RAISE EXCEPTION 'fr073: payment rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) <> before_row.dietitian_hash THEN
        RAISE EXCEPTION 'fr073: dietitian rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(c)::text, ',' ORDER BY c."ClinicID"), '')) FROM public."Clinics" AS c) <> before_row.clinic_hash THEN
        RAISE EXCEPTION 'fr073: clinic rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before_row.user_hash THEN
        RAISE EXCEPTION 'fr073: user rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."DietitianID", s."UserID"), '')) FROM public."ClientAssignments" AS s) <> before_row.assignment_hash THEN
        RAISE EXCEPTION 'fr073: client assignments changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(w)::text, ',' ORDER BY w."AvailabilityID"), '')) FROM public."DietitianAvailability" AS w) <> before_row.availability_hash THEN
        RAISE EXCEPTION 'fr073: availability rows changed; rolled back';
    END IF;

    IF before_row.first_application THEN
        SELECT count(*) FILTER (WHERE "ClinicAttribution" = 'Unresolved' AND "ClinicID" IS NULL),
               count(*) FILTER (WHERE "ClinicID" IS NOT NULL)
        INTO unresolved, with_clinic
        FROM public."Appointments";
        IF appointment_count <> 29 OR unresolved <> 29 OR with_clinic <> 0 THEN
            RAISE EXCEPTION 'fr073: expected 29 Unresolved appointments without a clinic, found % of %, % with a clinic; rolled back',
                unresolved, appointment_count, with_clinic;
        END IF;

        SELECT count(*) INTO baseline_rows FROM public."DietitianClinicChanges" WHERE "Source" = 'Baseline';
        SELECT count(*) INTO members FROM public."Dietitians" WHERE "ClinicID" IS NOT NULL;
        IF baseline_rows <> members OR (SELECT count(*) FROM public."DietitianClinicChanges") <> members THEN
            RAISE EXCEPTION 'fr073: expected % Baseline membership rows, found %; rolled back', members, baseline_rows;
        END IF;
        IF EXISTS (SELECT 1 FROM public."DietitianAvailabilityChanges") THEN
            RAISE EXCEPTION 'fr073: availability history is not empty after the first application; rolled back';
        END IF;
    END IF;

    RAISE NOTICE 'fr073: verified % appointments, % payments and all dietitian, clinic, user, assignment and availability rows unchanged',
        appointment_count, before_row.payment_count;
END
$verify$;

DROP FUNCTION pg_temp.fr073_policy_matches(name, text);

COMMIT;
