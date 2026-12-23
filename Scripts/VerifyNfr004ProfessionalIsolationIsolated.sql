-- NFR-004 database-layer verification, part 2 (isolated project only). ROLLBACK-ONLY: nothing is kept.
-- 1. Dietitian isolation: an unassigned dietitian sees 0 of a client's records; the assigned dietitian keeps
--    the read access the policies grant, and cannot change or delete the client's records.
-- 2. Clinic administrator isolation: an administrator of another clinic sees 0 of the target clinic's
--    appointments and their payments, and cannot change or delete them.
-- 3. Ordinary user A cannot insert rows claiming user B's ownership, and cannot see B's child rows
--    (PlanDays, FoodLogItems), which have no "UserID" column.
-- Result labels: PASS / FAIL are counted checks; INCONCLUSIVE (not counted) = the check could not be exercised
-- (no records to read, or the own-account control insert failed); INFO = policy grants no such access.
-- Every write attempt runs in a subtransaction that is always undone (forced error P0099), the four helper
-- functions live in pg_temp, and the whole script ends in ROLLBACK. Output: labels and counts only.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';

-- Count rows as an actor (role + JWT sub). -1 = permission denied.
CREATE FUNCTION pg_temp.nfr_count(actor uuid, actor_role text, q text, ids uuid[])
RETURNS bigint LANGUAGE plpgsql AS $f$
DECLARE n bigint;
BEGIN
    EXECUTE format('SET LOCAL ROLE %I', actor_role);
    PERFORM set_config('request.jwt.claims', json_build_object('sub', actor, 'role', actor_role)::text, true);
    PERFORM set_config('request.jwt.claim.sub', coalesce(actor::text, ''), true);
    BEGIN
        EXECUTE q INTO n USING ids;
    EXCEPTION WHEN insufficient_privilege THEN n := -1;
    END;
    EXECUTE 'RESET ROLE';
    RETURN n;
END $f$;

-- Attempt one write as an actor; always undone. Returns '<n> rows' or 'refused <SQLSTATE>'.
CREATE FUNCTION pg_temp.nfr_write(actor uuid, actor_role text, q text, ids uuid[], payload jsonb)
RETURNS text LANGUAGE plpgsql AS $f$
DECLARE n bigint; r text;
BEGIN
    EXECUTE format('SET LOCAL ROLE %I', actor_role);
    PERFORM set_config('request.jwt.claims', json_build_object('sub', actor, 'role', actor_role)::text, true);
    PERFORM set_config('request.jwt.claim.sub', coalesce(actor::text, ''), true);
    BEGIN
        EXECUTE q USING ids, payload;
        GET DIAGNOSTICS n = ROW_COUNT;
        RAISE EXCEPTION USING ERRCODE = 'P0099', MESSAGE = n::text;   -- always undo
    EXCEPTION
        WHEN SQLSTATE 'P0099' THEN r := SQLERRM || ' rows';
        WHEN OTHERS THEN r := 'refused ' || SQLSTATE;
    END;
    EXECUTE 'RESET ROLE';
    RETURN r;
END $f$;

CREATE FUNCTION pg_temp.nfr_note(kind text, label text, detail text)
RETURNS int LANGUAGE plpgsql AS $f$
BEGIN
    RAISE NOTICE '% | % | %', kind, rpad(label, 40), detail;
    RETURN 1;
END $f$;

CREATE FUNCTION pg_temp.nfr_check(label text, ok boolean, detail text)
RETURNS int LANGUAGE plpgsql AS $f$
BEGIN
    RAISE NOTICE '% | % | %', CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END, rpad(label, 40), detail;
    RETURN CASE WHEN ok THEN 1 ELSE 0 END;
END $f$;

DO $probe$
DECLARE
    d1 uuid; d2 uuid; c uuid;            -- assigned dietitian, unassigned dietitian, client
    k uuid; mk uuid; m2 uuid;            -- target clinic, its administrator, another clinic administrator
    ua uuid; ub uuid;                    -- ordinary users A and B
    ids uuid[];
    t text; pk text; payload jsonb;
    own bigint; seen1 bigint; seen2 bigint; r1 text; r2 text; ctl text; spoof text;
    expect_visible boolean;
    checks int := 0; passes int := 0; skips int := 0;
BEGIN
    ---------------------------------------------------------------- 1. Dietitian isolation
    SELECT ca."DietitianID", ca."UserID" INTO d1, c
      FROM public."ClientAssignments" ca
      JOIN public."Users" du ON du."UserID" = ca."DietitianID" AND du."Role" = 'Dietitian'
      JOIN public."Users" cu ON cu."UserID" = ca."UserID" AND cu."Role" = 'User'
     WHERE ca."Status" = 'Active' AND ca."UserID"::text NOT LIKE 'defc0f40%'
     ORDER BY (SELECT count(*) FROM public."FoodLogs" f WHERE f."UserID" = ca."UserID")
            + (SELECT count(*) FROM public."MealPlans" m WHERE m."UserID" = ca."UserID")
            + (SELECT count(*) FROM public."ProgressRecords" p WHERE p."UserID" = ca."UserID") DESC,
              ca."UserID", ca."DietitianID"
     LIMIT 1;
    SELECT u."UserID" INTO d2
      FROM public."Users" u
     WHERE u."Role" = 'Dietitian' AND u."UserID" IS DISTINCT FROM d1
       AND NOT EXISTS (SELECT 1 FROM public."ClientAssignments" x
                        WHERE x."DietitianID" = u."UserID" AND x."UserID" = c AND x."Status" = 'Active')
     ORDER BY u."UserID"
     LIMIT 1;

    IF c IS NULL OR d2 IS NULL THEN
        RAISE NOTICE 'SKIP | dietitian isolation: no active assignment or no unassigned dietitian';
        skips := skips + 1;
    ELSE
        FOREACH t IN ARRAY ARRAY['UserProfiles', 'FoodLogs', 'MealPlans', 'ProgressRecords',
                                 'WaterLogs', 'ActivityLogs', 'NutritionAssessments'] LOOP
            EXECUTE format('SELECT count(*) FROM public.%I WHERE "UserID" = $1', t) INTO own USING c;
            SELECT EXISTS (SELECT 1 FROM pg_policy p
                            WHERE p.polrelid = format('public.%I', t)::regclass AND p.polcmd IN ('r', '*')
                              AND pg_get_expr(p.polqual, p.polrelid) ~ '(is_assigned_dietitian|can_access_)')
              INTO expect_visible;
            seen1 := pg_temp.nfr_count(d1, 'authenticated', format('SELECT count(*) FROM public.%I WHERE "UserID" = ANY($1)', t), ARRAY[c]);
            seen2 := pg_temp.nfr_count(d2, 'authenticated', format('SELECT count(*) FROM public.%I WHERE "UserID" = ANY($1)', t), ARRAY[c]);
            r2 := pg_temp.nfr_write(d2, 'authenticated', format('UPDATE public.%I SET "UserID" = "UserID" WHERE "UserID" = ANY($1)', t), ARRAY[c], NULL);
            r1 := pg_temp.nfr_write(d1, 'authenticated', format('DELETE FROM public.%I WHERE "UserID" = ANY($1)', t), ARRAY[c], NULL);
            -- Unauthorized access (always evaluated; with no client rows the denial is not exercised against data).
            checks := checks + 1;
            passes := passes + pg_temp.nfr_check('dietitian denial: ' || t,
                seen2 IN (0, -1) AND (r2 = '0 rows' OR r2 LIKE 'refused%') AND (r1 = '0 rows' OR r1 LIKE 'refused%'),
                format('client owns %s%s | unassigned sees %s | unassigned update: %s | assigned delete: %s',
                       own, CASE WHEN own = 0 THEN ' (no records: limited evidence)' ELSE '' END, seen2, r2, r1));
            -- Assigned read access: counted only when the policy grants it and the client has records.
            IF NOT expect_visible THEN
                skips := skips + pg_temp.nfr_note('INFO', 'dietitian assigned read: ' || t,
                    format('no dietitian read policy | assigned sees %s', seen1));
            ELSIF own = 0 THEN
                skips := skips + pg_temp.nfr_note('INCONCLUSIVE', 'dietitian assigned read: ' || t,
                    'client has no records; assigned access not demonstrated');
            ELSE
                checks := checks + 1;
                passes := passes + pg_temp.nfr_check('dietitian assigned read: ' || t, seen1 = own,
                    format('client owns %s | assigned sees %s', own, seen1));
            END IF;
        END LOOP;

        -- Child tables reached only through the parent row.
        SELECT coalesce(array_agg("FoodLogID"), '{}') INTO ids FROM public."FoodLogs" WHERE "UserID" = c;
        SELECT count(*) INTO own FROM public."FoodLogItems" WHERE "FoodLogID" = ANY(ids);
        SELECT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = 'public."FoodLogItems"'::regclass AND p.polcmd IN ('r', '*')
                         AND pg_get_expr(p.polqual, p.polrelid) ~ '(is_assigned_dietitian|can_access_)') INTO expect_visible;
        seen1 := pg_temp.nfr_count(d1, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogID" = ANY($1)', ids);
        seen2 := pg_temp.nfr_count(d2, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogID" = ANY($1)', ids);
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('dietitian child denial: FoodLogItems', seen2 IN (0, -1),
            format('client owns %s%s | unassigned sees %s', own,
                   CASE WHEN own = 0 THEN ' (no records: limited evidence)' ELSE '' END, seen2));
        IF NOT expect_visible THEN
            skips := skips + pg_temp.nfr_note('INFO', 'dietitian child assigned read: FoodLogItems',
                format('no dietitian read policy | assigned sees %s', seen1));
        ELSIF own = 0 THEN
            skips := skips + pg_temp.nfr_note('INCONCLUSIVE', 'dietitian child assigned read: FoodLogItems',
                'client has no records; assigned access not demonstrated');
        ELSE
            checks := checks + 1;
            passes := passes + pg_temp.nfr_check('dietitian child assigned read: FoodLogItems', seen1 = own,
                format('client owns %s | assigned sees %s', own, seen1));
        END IF;

        SELECT coalesce(array_agg("PlanID"), '{}') INTO ids FROM public."MealPlans" WHERE "UserID" = c;
        SELECT count(*) INTO own FROM public."PlanDays" WHERE "PlanID" = ANY(ids);
        SELECT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = 'public."PlanDays"'::regclass AND p.polcmd IN ('r', '*')
                         AND pg_get_expr(p.polqual, p.polrelid) ~ '(is_assigned_dietitian|can_access_)') INTO expect_visible;
        seen1 := pg_temp.nfr_count(d1, 'authenticated', 'SELECT count(*) FROM public."PlanDays" WHERE "PlanID" = ANY($1)', ids);
        seen2 := pg_temp.nfr_count(d2, 'authenticated', 'SELECT count(*) FROM public."PlanDays" WHERE "PlanID" = ANY($1)', ids);
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('dietitian child denial: PlanDays', seen2 IN (0, -1),
            format('client owns %s%s | unassigned sees %s', own,
                   CASE WHEN own = 0 THEN ' (no records: limited evidence)' ELSE '' END, seen2));
        IF NOT expect_visible THEN
            skips := skips + pg_temp.nfr_note('INFO', 'dietitian child assigned read: PlanDays',
                format('no dietitian read policy | assigned sees %s', seen1));
        ELSIF own = 0 THEN
            skips := skips + pg_temp.nfr_note('INCONCLUSIVE', 'dietitian child assigned read: PlanDays',
                'client has no records; assigned access not demonstrated');
        ELSE
            checks := checks + 1;
            passes := passes + pg_temp.nfr_check('dietitian child assigned read: PlanDays', seen1 = own,
                format('client owns %s | assigned sees %s', own, seen1));
        END IF;
    END IF;

    ---------------------------------------------------------------- 2. Clinic administrator isolation
    SELECT a."ClinicID" INTO k
      FROM public."Appointments" a WHERE a."ClinicID" IS NOT NULL
     GROUP BY a."ClinicID" ORDER BY count(*) DESC, a."ClinicID" LIMIT 1;
    SELECT cl."ManagerUserID" INTO mk FROM public."Clinics" cl WHERE cl."ClinicID" = k;
    SELECT u."UserID" INTO m2
      FROM public."Users" u
     WHERE u."Role" = 'ClinicAdmin' AND u."UserID" IS DISTINCT FROM mk
       AND NOT EXISTS (SELECT 1 FROM public."Clinics" x WHERE x."ClinicID" = k AND x."ManagerUserID" = u."UserID")
     ORDER BY EXISTS (SELECT 1 FROM public."Clinics" y WHERE y."ManagerUserID" = u."UserID") DESC, u."UserID"
     LIMIT 1;

    IF k IS NULL OR m2 IS NULL THEN
        RAISE NOTICE 'SKIP | clinic isolation: no clinic appointments or no administrator of another clinic';
        skips := skips + 1;
    ELSE
        SELECT count(*) INTO own FROM public."Appointments" WHERE "ClinicID" = k;
        seen1 := CASE WHEN mk IS NULL THEN NULL
                      ELSE pg_temp.nfr_count(mk, 'authenticated', 'SELECT count(*) FROM public."Appointments" WHERE "ClinicID" = ANY($1)', ARRAY[k]) END;
        seen2 := pg_temp.nfr_count(m2, 'authenticated', 'SELECT count(*) FROM public."Appointments" WHERE "ClinicID" = ANY($1)', ARRAY[k]);
        r2 := pg_temp.nfr_write(m2, 'authenticated', 'UPDATE public."Appointments" SET "Status" = "Status" WHERE "ClinicID" = ANY($1)', ARRAY[k], NULL);
        r1 := pg_temp.nfr_write(m2, 'authenticated', 'DELETE FROM public."Appointments" WHERE "ClinicID" = ANY($1)', ARRAY[k], NULL);
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('clinic admin: Appointments',
            seen2 IN (0, -1) AND (r2 = '0 rows' OR r2 LIKE 'refused%') AND (r1 = '0 rows' OR r1 LIKE 'refused%'),
            format('clinic has %s | its administrator sees %s (informational) | other clinic administrator sees %s | other update: %s | other delete: %s',
                   own, coalesce(seen1::text, 'n/a'), seen2, r2, r1));

        SELECT coalesce(array_agg("AppointmentID"), '{}') INTO ids FROM public."Appointments" WHERE "ClinicID" = k;
        SELECT count(*) INTO own FROM public."Payments" WHERE "AppointmentID" = ANY(ids);
        seen2 := pg_temp.nfr_count(m2, 'authenticated', 'SELECT count(*) FROM public."Payments" WHERE "AppointmentID" = ANY($1)', ids);
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('clinic admin: Payments of appointments',
            seen2 IN (0, -1),
            format('payments on the clinic''s appointments %s | other clinic administrator sees %s', own, seen2));
    END IF;

    ---------------------------------------------------------------- 3. Ordinary users: ownership spoofing and child tables
    SELECT array_agg(u."UserID" ORDER BY
               (SELECT count(*) FROM public."FoodLogs" f WHERE f."UserID" = u."UserID")
             + (SELECT count(*) FROM public."MealPlans" m WHERE m."UserID" = u."UserID")
             + (SELECT count(*) FROM public."Payments" p WHERE p."UserID" = u."UserID") DESC, u."UserID")
      INTO ids
      FROM public."Users" u
     WHERE u."Role" = 'User' AND u."UserID"::text NOT LIKE 'defc0f40%';
    IF coalesce(array_length(ids, 1), 0) < 2 THEN
        RAISE NOTICE 'SKIP | ordinary users: fewer than two users';
        skips := skips + 1;
    ELSE
        ua := ids[1];
        ub := ids[2];

        FOREACH t IN ARRAY ARRAY['WaterLogs', 'ActivityLogs', 'FoodLogs'] LOOP
            SELECT a.attname INTO pk
              FROM pg_index i JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
             WHERE i.indrelid = format('public.%I', t)::regclass AND i.indisprimary AND i.indnkeyatts = 1;
            EXECUTE format('SELECT to_jsonb(x) FROM public.%I x WHERE "UserID" = $1 LIMIT 1', t) INTO payload USING ua;
            IF pk IS NULL OR payload IS NULL THEN
                RAISE NOTICE 'SKIP | insert spoof: % (no template row or no single-column key)', t;
                skips := skips + 1;
                CONTINUE;
            END IF;
            payload := jsonb_set(payload, ARRAY[pk], to_jsonb(gen_random_uuid()));
            -- Control: the same row for A's own account (shows the template is a valid insert).
            ctl := pg_temp.nfr_write(ua, 'authenticated',
                format('INSERT INTO public.%I SELECT * FROM jsonb_populate_record(NULL::public.%I, $2)', t, t), NULL, payload);
            -- Attempt: the same row claiming B as owner.
            spoof := pg_temp.nfr_write(ua, 'authenticated',
                format('INSERT INTO public.%I SELECT * FROM jsonb_populate_record(NULL::public.%I, $2)', t, t), NULL,
                jsonb_set(payload, ARRAY['UserID'], to_jsonb(ub)));
            -- Counted only when the own-account control insert succeeded; otherwise the refusal proves nothing.
            IF ctl = '1 rows' THEN
                checks := checks + 1;
                passes := passes + pg_temp.nfr_check('user: insert claiming other owner, ' || t,
                    spoof = 'refused 42501',
                    format('own-account control insert: %s | insert claiming user B: %s (42501 = row-level security)', ctl, spoof));
            ELSE
                skips := skips + pg_temp.nfr_note('INCONCLUSIVE', 'user: insert claiming other owner, ' || t,
                    format('own-account control insert failed (%s) | insert claiming user B: %s', ctl, spoof));
            END IF;
        END LOOP;

        SELECT coalesce(array_agg("PlanID"), '{}') INTO ids FROM public."MealPlans" WHERE "UserID" = ub;
        SELECT count(*) INTO own FROM public."PlanDays" WHERE "PlanID" = ANY(ids);
        seen2 := pg_temp.nfr_count(ua, 'authenticated', 'SELECT count(*) FROM public."PlanDays" WHERE "PlanID" = ANY($1)', ids);
        SELECT coalesce(array_agg("PlanID"), '{}') INTO ids FROM public."MealPlans" WHERE "UserID" = ua;
        SELECT count(*) INTO seen1 FROM public."PlanDays" WHERE "PlanID" = ANY(ids);
        r1 := pg_temp.nfr_count(ua, 'authenticated', 'SELECT count(*) FROM public."PlanDays" WHERE "PlanID" = ANY($1)', ids)::text;
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('user child: PlanDays',
            seen2 IN (0, -1) AND r1 = seen1::text,
            format('A sees own %s of %s | B owns %s | A sees of B %s', r1, seen1, own, seen2));

        SELECT coalesce(array_agg("FoodLogID"), '{}') INTO ids FROM public."FoodLogs" WHERE "UserID" = ub;
        SELECT count(*) INTO own FROM public."FoodLogItems" WHERE "FoodLogID" = ANY(ids);
        seen2 := pg_temp.nfr_count(ua, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogID" = ANY($1)', ids);
        SELECT coalesce(array_agg("FoodLogID"), '{}') INTO ids FROM public."FoodLogs" WHERE "UserID" = ua;
        SELECT count(*) INTO seen1 FROM public."FoodLogItems" WHERE "FoodLogID" = ANY(ids);
        r1 := pg_temp.nfr_count(ua, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogID" = ANY($1)', ids)::text;
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('user child: FoodLogItems',
            seen2 IN (0, -1) AND r1 = seen1::text,
            format('A sees own %s of %s | B owns %s | A sees of B %s', r1, seen1, own, seen2));
    END IF;

    RAISE NOTICE 'SUMMARY | counted checks % | passed % | failed % | skipped, inconclusive or info %', checks, passes, checks - passes, skips;
END $probe$;

ROLLBACK;
