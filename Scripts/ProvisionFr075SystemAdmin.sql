-- FR-075 Checkpoint B: synthetic System Administrator for the ISOLATED project oyfkgluxjnflnppkijyb only.
--
-- Creates exactly one public."Users" row, Role = 'Admin', for the Supabase Auth user created by hand in the
-- Dashboard of the isolated project:
--     Auth user id  4ddf1eaa-e84f-446e-947d-c11d65ff7428
--     email         fr075-platform-admin@smartnutrition.test (confirmed, email provider, created 2026-12-16)
-- No Auth row is written; sign-in stays normal Supabase Auth password sign-in.
--
-- Run ONLY through the trusted backend login (smartnutrition_trusted), the only session the existing
-- protect_user_role trigger allows to set a role. Any other login is refused below.
--
-- Refuses, changing nothing, unless ALL of these hold:
--   * the session is the trusted backend login;
--   * the isolated project's demo clinic exists and the FR-075 schema is applied;
--   * Users holds exactly 6 rows: ClinicAdmin 1, Dietitian 2, User 3, Admin 0 (the state seen on 2026-12-16);
--   * no Users row exists for this id or this email, and no Admin exists.
-- The INSERT has no ON CONFLICT and there is no UPDATE or DELETE anywhere, so no existing user or role can be
-- changed. FK_Users_auth_users_id makes the INSERT fail unless this exact Auth user exists in this project's
-- auth.users. After the insert, every pre-existing Users row is compared with its snapshot and the role counts
-- are re-checked; any difference aborts the transaction.

\set ON_ERROR_STOP on

BEGIN;
SET LOCAL lock_timeout = '10s';
SET LOCAL statement_timeout = '30s';

-- No concurrent Users write while the snapshot is taken and compared.
LOCK TABLE public."Users" IN SHARE ROW EXCLUSIVE MODE;

DO $fr075_admin_pre$
DECLARE
    admin_id CONSTANT uuid := '4ddf1eaa-e84f-446e-947d-c11d65ff7428';
    admin_email CONSTANT text := 'fr075-platform-admin@smartnutrition.test';
    demo_clinic CONSTANT uuid := '4c5619f1-1c87-4861-94bf-c5947ac29852';
BEGIN
    IF session_user <> 'smartnutrition_trusted' OR NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'fr075 admin: refused, run through the trusted backend login only';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM public."Clinics" WHERE "ClinicID" = demo_clinic) THEN
        RAISE EXCEPTION 'fr075 admin: refused, this is not the isolated project (demo clinic missing)';
    END IF;
    IF to_regclass('public."PlatformFeeSchedules"') IS NULL THEN
        RAISE EXCEPTION 'fr075 admin: refused, the FR-075 schema is not applied here';
    END IF;
    IF (SELECT count(*) FROM public."Users") <> 6
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'ClinicAdmin') <> 1
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'Dietitian') <> 2
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'User') <> 3
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'Admin') <> 0 THEN
        RAISE EXCEPTION 'fr075 admin: refused, Users does not match the reviewed state (6 rows: ClinicAdmin 1, Dietitian 2, User 3, Admin 0)';
    END IF;
    IF EXISTS (SELECT 1 FROM public."Users" WHERE "UserID" = admin_id) THEN
        RAISE EXCEPTION 'fr075 admin: refused, a Users row already exists for this Auth user';
    END IF;
    IF EXISTS (SELECT 1 FROM public."Users" WHERE lower("Email") = lower(admin_email)) THEN
        RAISE EXCEPTION 'fr075 admin: refused, this email is already used by a Users row';
    END IF;

    -- Snapshot of every existing Users row, compared after the insert.
    PERFORM set_config(
        'fr075.users_before',
        (SELECT md5(string_agg(u::text, '|' ORDER BY u."UserID")) FROM public."Users" AS u),
        true);
    RAISE NOTICE 'fr075 admin: pre-checks passed';
END
$fr075_admin_pre$;

INSERT INTO public."Users" ("UserID", "FullName", "Email", "Role", "CreatedAt")
VALUES (
    '4ddf1eaa-e84f-446e-947d-c11d65ff7428',
    'Platform Admin (FR-075 test)',
    'fr075-platform-admin@smartnutrition.test',
    'Admin',
    now());

DO $fr075_admin_post$
DECLARE
    admin_id CONSTANT uuid := '4ddf1eaa-e84f-446e-947d-c11d65ff7428';
    admin_email CONSTANT text := 'fr075-platform-admin@smartnutrition.test';
BEGIN
    IF (SELECT count(*) FROM public."Users"
        WHERE "UserID" = admin_id
          AND "Role" = 'Admin'
          AND "Email" = admin_email
          AND "FullName" = 'Platform Admin (FR-075 test)') <> 1 THEN
        RAISE EXCEPTION 'fr075 admin: verification failed, the new row is not exactly as reviewed';
    END IF;
    IF (SELECT count(*) FROM public."Users") <> 7
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'ClinicAdmin') <> 1
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'Dietitian') <> 2
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'User') <> 3
       OR (SELECT count(*) FROM public."Users" WHERE "Role" = 'Admin') <> 1 THEN
        RAISE EXCEPTION 'fr075 admin: verification failed, role counts changed unexpectedly';
    END IF;
    IF (SELECT md5(string_agg(u::text, '|' ORDER BY u."UserID")) FROM public."Users" AS u WHERE u."UserID" <> admin_id)
       IS DISTINCT FROM current_setting('fr075.users_before') THEN
        RAISE EXCEPTION 'fr075 admin: verification failed, an existing Users row changed';
    END IF;
    RAISE NOTICE 'fr075 admin: created one Admin row for the Dashboard Auth user; existing users unchanged (ClinicAdmin 1, Dietitian 2, User 3, Admin 1)';
END
$fr075_admin_post$;

COMMIT;
