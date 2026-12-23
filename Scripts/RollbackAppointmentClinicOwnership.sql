-- FR-073 rollback: undoes Scripts/ApplyAppointmentClinicOwnership.sql.
-- Companion of EF migration 20261215122420_AddAppointmentClinicOwnership. That migration performs no DDL;
-- its Down() only refuses while FR-073 objects exist, so this script is the only way to remove them.
--
-- THIS ROLLBACK DISCARDS DATA RECORDED SINCE THE APPLY SCRIPT RAN, PERMANENTLY:
--   - every appointment's recorded clinic ("ClinicID") and attribution ("ClinicAttribution"),
--     including appointments booked after FR-073 that were attributed to a clinic at booking time.
--     That ownership cannot be reconstructed later: dietitians may have changed clinic since.
--   - the whole clinic-membership history ("DietitianClinicChanges"), Baseline rows included;
--   - the whole availability audit ("DietitianAvailabilityChanges").
-- Appointments, payments, dietitians, clinics, users, assignments and availability windows themselves
-- are not changed. After rollback, clinic managers read appointments through the dietitian's CURRENT
-- clinic again (the pre-FR-073 behaviour, which shows a dietitian's earlier appointments to a new
-- clinic), and dietitian clinic changes are again unprotected beyond the pre-FR-073 rules.
--
-- Because it destroys recorded ownership, it refuses to run while any appointment has an attribution
-- other than Unresolved, any membership history row (Baseline observations included) or any
-- availability history row exists, unless the operator first confirms in the same session, before
-- running this script:
--     SET smartnutrition.confirm_fr073_rollback = 'discard-recorded-ownership';
-- It also refuses if the live appointments_read or payments_access policy is not exactly the FR-073
-- definition (it never overwrites a policy it does not recognise).
--
-- DEPLOYMENT ORDER (required): stop the API and the hold sweeper (the script refuses while an API login
-- is connected), run this script as the table owner (postgres) with explicit approval, against the
-- isolated test project only, then deploy the pre-FR-073 API build. The FR-073 build cannot run after
-- this rollback. It runs in one transaction and fails, changing nothing, if a lock is not free in 10s.

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr073 rollback: % sessions of the API logins are connected; stop the API and the hold sweeper first; nothing changed',
            api_sessions;
    END IF;
END
$api_stopped$;

-- Same order as the apply script. Clinics and Users lose referencing foreign keys, so they are locked
-- exclusively too; the API is stopped, so nothing waits on them.
LOCK TABLE public."Appointments", public."DietitianAvailability", public."Payments", public."Dietitians"
    IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."Clinics", public."Users" IN ACCESS EXCLUSIVE MODE;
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

-- Whole rows as JSON, ordered by primary key; the two FR-073 appointment keys are removed before and after.
CREATE TEMP TABLE fr073_rollback_before ON COMMIT DROP AS
SELECT
    (SELECT count(*) FROM public."Appointments") AS appointment_count,
    (SELECT md5(coalesce(string_agg((to_jsonb(a) - 'ClinicID' - 'ClinicAttribution')::text, ',' ORDER BY a."AppointmentID"), ''))
     FROM public."Appointments" AS a) AS appointment_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(p)::text, ',' ORDER BY p."PaymentID"), '')) FROM public."Payments" AS p) AS payment_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) AS dietitian_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(c)::text, ',' ORDER BY c."ClinicID"), '')) FROM public."Clinics" AS c) AS clinic_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."DietitianID", s."UserID"), '')) FROM public."ClientAssignments" AS s) AS assignment_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(w)::text, ',' ORDER BY w."AvailabilityID"), '')) FROM public."DietitianAvailability" AS w) AS availability_hash,
    EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'ClinicAttribution'
    ) AS fr073_columns_present;

-- The same definitions as the apply script: 'fr073' is what must be live now, 'base' is restored.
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

-- Exact comparison through PostgreSQL's own deparser (see the apply script).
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

DO $precheck$
DECLARE
    recorded bigint := 0;
    membership_history bigint := 0;
    availability_history bigint := 0;
    columns_present boolean;
BEGIN
    SELECT fr073_columns_present INTO columns_present FROM fr073_rollback_before;
    IF columns_present THEN
        EXECUTE 'SELECT count(*) FROM public."Appointments" WHERE "ClinicAttribution" <> ''Unresolved'''
            INTO recorded;
    END IF;
    -- Every membership history row is discarded below, Baseline observations included, so every one
    -- of them counts towards the confirmation requirement.
    IF to_regclass('public."DietitianClinicChanges"') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM public."DietitianClinicChanges"'
            INTO membership_history;
    END IF;
    IF to_regclass('public."DietitianAvailabilityChanges"') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM public."DietitianAvailabilityChanges"' INTO availability_history;
    END IF;

    RAISE NOTICE 'fr073 rollback: discarding % recorded appointment attributions, % membership history rows (Baseline included), % availability changes',
        recorded, membership_history, availability_history;

    IF (recorded > 0 OR membership_history > 0 OR availability_history > 0)
       AND current_setting('smartnutrition.confirm_fr073_rollback', true)
           IS DISTINCT FROM 'discard-recorded-ownership' THEN
        RAISE EXCEPTION 'fr073 rollback: recorded ownership or history would be lost; confirm with SET smartnutrition.confirm_fr073_rollback = ''discard-recorded-ownership''; nothing changed';
    END IF;

    -- Never overwrite a policy this rollback does not recognise. With the FR-073 columns present the
    -- live policies must be the FR-073 definitions; without them (FR-073 already removed) the base ones.
    IF NOT pg_temp.fr073_policy_matches('appointments_read', CASE WHEN columns_present THEN 'fr073' ELSE 'base' END) THEN
        RAISE EXCEPTION 'fr073 rollback: the live appointments_read policy is not the expected definition; nothing changed';
    END IF;
    IF NOT pg_temp.fr073_policy_matches('payments_access', CASE WHEN columns_present THEN 'fr073' ELSE 'base' END) THEN
        RAISE EXCEPTION 'fr073 rollback: the live payments_access policy is not the expected definition; nothing changed';
    END IF;
END
$precheck$;

-- Policies back to their pre-FR-073 definitions (live text, isolated project, 2026-12-15), from the
-- same definitions they were verified against.
DO $policies$
DECLARE
    definition record;
BEGIN
    FOR definition IN SELECT * FROM fr073_policy_definitions WHERE version = 'base' ORDER BY policy_name LOOP
        EXECUTE format('DROP POLICY IF EXISTS %I ON %s', definition.policy_name, definition.relation);
        EXECUTE format('CREATE POLICY %I ON %s AS PERMISSIVE FOR SELECT TO authenticated USING (%s)',
            definition.policy_name, definition.relation, definition.using_sql);
    END LOOP;
END
$policies$;

DROP TRIGGER IF EXISTS appointments_clinic_ownership ON public."Appointments";
DROP TRIGGER IF EXISTS dietitians_protect_clinic ON public."Dietitians";
DROP TRIGGER IF EXISTS dietitians_record_clinic_change ON public."Dietitians";
DROP TRIGGER IF EXISTS dietitian_availability_record_change ON public."DietitianAvailability";

-- Dropping the tables also drops their append-only triggers.
DROP TABLE IF EXISTS public."DietitianClinicChanges";
DROP TABLE IF EXISTS public."DietitianAvailabilityChanges";

DROP FUNCTION IF EXISTS public.assign_appointment_clinic();
DROP FUNCTION IF EXISTS public.protect_dietitian_clinic();
DROP FUNCTION IF EXISTS public.record_dietitian_clinic_change();
DROP FUNCTION IF EXISTS public.record_availability_change();
DROP FUNCTION IF EXISTS public.protect_audit_history();
DROP FUNCTION IF EXISTS public.session_actor_user_id();

ALTER TABLE public."DietitianAvailability" DROP CONSTRAINT IF EXISTS "EX_DietitianAvailability_Open_NoOverlap";

DROP INDEX IF EXISTS public."IX_Appointments_ClinicID_StartsAt";
ALTER TABLE public."Appointments" DROP CONSTRAINT IF EXISTS "CK_Appointments_ClinicAttributionClinic";
ALTER TABLE public."Appointments" DROP CONSTRAINT IF EXISTS "CK_Appointments_ClinicAttribution";
ALTER TABLE public."Appointments" DROP CONSTRAINT IF EXISTS "FK_Appointments_Clinics_ClinicID";
ALTER TABLE public."Appointments" DROP COLUMN IF EXISTS "ClinicAttribution";
ALTER TABLE public."Appointments" DROP COLUMN IF EXISTS "ClinicID";

DO $verify$
DECLARE
    before_row record;
BEGIN
    SELECT * INTO before_row FROM fr073_rollback_before;

    IF (SELECT count(*) FROM public."Appointments") <> before_row.appointment_count
       OR (SELECT md5(coalesce(string_agg((to_jsonb(a) - 'ClinicID' - 'ClinicAttribution')::text, ',' ORDER BY a."AppointmentID"), ''))
           FROM public."Appointments" AS a) <> before_row.appointment_hash THEN
        RAISE EXCEPTION 'fr073 rollback: appointment rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(p)::text, ',' ORDER BY p."PaymentID"), '')) FROM public."Payments" AS p) <> before_row.payment_hash THEN
        RAISE EXCEPTION 'fr073 rollback: payment rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) <> before_row.dietitian_hash THEN
        RAISE EXCEPTION 'fr073 rollback: dietitian rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(c)::text, ',' ORDER BY c."ClinicID"), '')) FROM public."Clinics" AS c) <> before_row.clinic_hash THEN
        RAISE EXCEPTION 'fr073 rollback: clinic rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before_row.user_hash THEN
        RAISE EXCEPTION 'fr073 rollback: user rows changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."DietitianID", s."UserID"), '')) FROM public."ClientAssignments" AS s) <> before_row.assignment_hash THEN
        RAISE EXCEPTION 'fr073 rollback: client assignments changed; rolled back';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(w)::text, ',' ORDER BY w."AvailabilityID"), '')) FROM public."DietitianAvailability" AS w) <> before_row.availability_hash THEN
        RAISE EXCEPTION 'fr073 rollback: availability rows changed; rolled back';
    END IF;

    IF NOT pg_temp.fr073_policy_matches('appointments_read', 'base')
       OR NOT pg_temp.fr073_policy_matches('payments_access', 'base') THEN
        RAISE EXCEPTION 'fr073 rollback: the restored policies are not the pre-FR-073 definitions; rolled back';
    END IF;

    IF EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'appointments_protect_status'
          AND tgrelid = 'public."Appointments"'::regclass
          AND tgenabled = 'O'
    ) IS NOT TRUE THEN
        RAISE EXCEPTION 'fr073 rollback: FR-068 trigger appointments_protect_status is missing; rolled back';
    END IF;
END
$verify$;

DROP FUNCTION pg_temp.fr073_policy_matches(name, text);

COMMIT;
