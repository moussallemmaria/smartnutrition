-- NFR-004 database-layer verification, part 3 (isolated project only). ROLLBACK-ONLY: nothing is kept.
-- Closes the checks part 2 could not exercise, without disabling triggers, changing policies or granting anything:
--   A. FoodLogItems fixtures: each owner (the assigned client, users A and B) inserts ONE item into one of their
--      own existing food logs, acting as themselves (role authenticated, JWT sub = owner), so the insert itself
--      goes through RLS. The fixtures exist only inside this transaction.
--   B. FoodLogItems ownership isolation between A and B (read, update, delete).
--   C. Assigned-dietitian read of the client's FoodLogItems; unassigned dietitian sees none.
--   D. FoodLogs insert RLS independent of food_logs_enforce_schedule: the copied row has no meal slot, so the
--      schedule trigger has nothing to check (its own first rule) and the RLS WITH CHECK decides. The trigger
--      is not disabled or altered.
--   E. Clinic administrator isolation. A second clinic administrator cannot be created inside one rollback-only
--      transaction without weakening a control (see the catalog evidence printed first), so this tests the same
--      policy branch directly: the existing clinic administrator against appointments whose dietitian is NOT in
--      a clinic they manage (what another clinic's records look like to them) must see 0, and cannot change them.
-- Result labels: PASS / FAIL are counted; INCONCLUSIVE (not counted) = could not be exercised.
-- Every write attempt is undone at once (forced error P0099); fixtures are undone by the final ROLLBACK.
-- The five helper functions live in pg_temp. Output: labels, counts, error codes and catalog text only.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';

-- Catalog evidence (read-only): why a second clinic administrator fixture is not constructed.
SELECT pg_has_role('smartnutrition_trusted', 'authenticated', 'MEMBER') AS trusted_can_act_as_authenticated,
       (SELECT rolbypassrls FROM pg_roles WHERE rolname = 'smartnutrition_trusted') AS trusted_bypasses_rls,
       pg_has_role('smartnutrition_api', 'authenticated', 'MEMBER')     AS api_can_act_as_authenticated,
       session_user = 'smartnutrition_trusted'                           AS this_session_is_trusted_backend,
       EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_Users_auth_users_id') AS users_require_auth_account;

-- Catalog evidence (read-only): the live appointment read policy whose clinic branch is tested in E.
SELECT policyname, cmd, qual FROM pg_policies
 WHERE schemaname = 'public' AND tablename = 'Appointments' AND cmd IN ('SELECT', 'ALL')
 ORDER BY policyname;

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

-- One write attempt as an actor; always undone. Returns '<n> rows' or 'refused <SQLSTATE>'.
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

-- Fixture write as the owner themselves (RLS applies); kept until the final ROLLBACK.
CREATE FUNCTION pg_temp.nfr_fixture(actor uuid, q text, ids uuid[])
RETURNS text LANGUAGE plpgsql AS $f$
DECLARE n bigint; r text;
BEGIN
    EXECUTE 'SET LOCAL ROLE authenticated';
    PERFORM set_config('request.jwt.claims', json_build_object('sub', actor, 'role', 'authenticated')::text, true);
    PERFORM set_config('request.jwt.claim.sub', actor::text, true);
    BEGIN
        EXECUTE q USING ids;
        GET DIAGNOSTICS n = ROW_COUNT;
        r := 'ok ' || n || ' rows';
    EXCEPTION WHEN OTHERS THEN r := 'failed ' || SQLSTATE;
    END;
    EXECUTE 'RESET ROLE';
    RETURN r;
END $f$;

CREATE FUNCTION pg_temp.nfr_note(kind text, label text, detail text)
RETURNS int LANGUAGE plpgsql AS $f$
BEGIN
    RAISE NOTICE '% | % | %', kind, rpad(label, 44), detail;
    RETURN 1;
END $f$;

CREATE FUNCTION pg_temp.nfr_check(label text, ok boolean, detail text)
RETURNS int LANGUAGE plpgsql AS $f$
BEGIN
    RAISE NOTICE '% | % | %', CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END, rpad(label, 44), detail;
    RETURN CASE WHEN ok THEN 1 ELSE 0 END;
END $f$;

DO $probe$
DECLARE
    d1 uuid; d2 uuid; c uuid; ua uuid; ub uuid; m uuid; owner_id uuid; log_id uuid;
    ids uuid[]; owners uuid[]; a_items uuid[]; b_items uuid[]; c_items uuid[];
    inside uuid[]; outside uuid[];
    fx text; fx_ok int := 0; fx_total int := 0;
    own bigint; seen1 bigint; seen2 bigint; r1 text; r2 text; ctl text; spoof text; payload jsonb;
    checks int := 0; passes int := 0; notes int := 0;
BEGIN
    -- Same account selection as part 2.
    SELECT ca."DietitianID", ca."UserID" INTO d1, c
      FROM public."ClientAssignments" ca
      JOIN public."Users" du ON du."UserID" = ca."DietitianID" AND du."Role" = 'Dietitian'
      JOIN public."Users" cu ON cu."UserID" = ca."UserID" AND cu."Role" = 'User'
     WHERE ca."Status" = 'Active' AND ca."UserID"::text NOT LIKE 'defc0f40%'
     ORDER BY (SELECT count(*) FROM public."FoodLogs" f WHERE f."UserID" = ca."UserID")
            + (SELECT count(*) FROM public."MealPlans" mp WHERE mp."UserID" = ca."UserID")
            + (SELECT count(*) FROM public."ProgressRecords" p WHERE p."UserID" = ca."UserID") DESC,
              ca."UserID", ca."DietitianID"
     LIMIT 1;
    SELECT u."UserID" INTO d2 FROM public."Users" u
     WHERE u."Role" = 'Dietitian' AND u."UserID" IS DISTINCT FROM d1
       AND NOT EXISTS (SELECT 1 FROM public."ClientAssignments" x
                        WHERE x."DietitianID" = u."UserID" AND x."UserID" = c AND x."Status" = 'Active')
     ORDER BY u."UserID" LIMIT 1;
    SELECT array_agg(u."UserID" ORDER BY
               (SELECT count(*) FROM public."FoodLogs" f WHERE f."UserID" = u."UserID")
             + (SELECT count(*) FROM public."MealPlans" mp WHERE mp."UserID" = u."UserID")
             + (SELECT count(*) FROM public."Payments" p WHERE p."UserID" = u."UserID") DESC, u."UserID")
      INTO ids FROM public."Users" u
     WHERE u."Role" = 'User' AND u."UserID"::text NOT LIKE 'defc0f40%';
    ua := ids[1];
    ub := ids[2];

    ---------------------------------------------------------------- A. FoodLogItems fixtures (as each owner)
    SELECT coalesce(array_agg(DISTINCT x), '{}') INTO owners FROM unnest(ARRAY[c, ua, ub]) AS x WHERE x IS NOT NULL;
    FOREACH owner_id IN ARRAY owners LOOP
        SELECT f."FoodLogID" INTO log_id FROM public."FoodLogs" f WHERE f."UserID" = owner_id ORDER BY f."FoodLogID" LIMIT 1;
        fx_total := fx_total + 1;
        IF log_id IS NULL THEN
            notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'fixture: food-log item', 'owner has no food log');
            CONTINUE;
        END IF;
        fx := pg_temp.nfr_fixture(owner_id,
            'INSERT INTO public."FoodLogItems" ("FoodLogItemID", "FoodLogID", "FoodID", "Description", "QuantityGrams", "SortOrder")
             VALUES (gen_random_uuid(), $1[1], NULL, ''NFR-004 rollback-only probe item'', 100, 0)', ARRAY[log_id]);
        IF fx = 'ok 1 rows' THEN fx_ok := fx_ok + 1; END IF;
        RAISE NOTICE 'FIXTURE | % | owner inserts one item into own food log as themselves: %',
            rpad(CASE WHEN owner_id = c AND owner_id = ua THEN 'assigned client = user A'
                      WHEN owner_id = c THEN 'assigned client' WHEN owner_id = ua THEN 'user A' ELSE 'user B' END, 44), fx;
    END LOOP;

    SELECT coalesce(array_agg(i."FoodLogItemID"), '{}') INTO a_items
      FROM public."FoodLogItems" i JOIN public."FoodLogs" f ON f."FoodLogID" = i."FoodLogID" WHERE f."UserID" = ua;
    SELECT coalesce(array_agg(i."FoodLogItemID"), '{}') INTO b_items
      FROM public."FoodLogItems" i JOIN public."FoodLogs" f ON f."FoodLogID" = i."FoodLogID" WHERE f."UserID" = ub;
    SELECT coalesce(array_agg(i."FoodLogItemID"), '{}') INTO c_items
      FROM public."FoodLogItems" i JOIN public."FoodLogs" f ON f."FoodLogID" = i."FoodLogID" WHERE f."UserID" = c;

    ---------------------------------------------------------------- B. FoodLogItems: user A versus user B
    IF cardinality(a_items) = 0 OR cardinality(b_items) = 0 THEN
        notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'user child: FoodLogItems',
            format('A has %s items, B has %s items', cardinality(a_items), cardinality(b_items)));
    ELSE
        seen1 := pg_temp.nfr_count(ua, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogItemID" = ANY($1)', a_items);
        seen2 := pg_temp.nfr_count(ua, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogItemID" = ANY($1)', b_items);
        r2 := pg_temp.nfr_write(ua, 'authenticated', 'UPDATE public."FoodLogItems" SET "SortOrder" = "SortOrder" WHERE "FoodLogItemID" = ANY($1)', b_items, NULL);
        r1 := pg_temp.nfr_write(ua, 'authenticated', 'DELETE FROM public."FoodLogItems" WHERE "FoodLogItemID" = ANY($1)', b_items, NULL);
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('user child read own: FoodLogItems', seen1 = cardinality(a_items),
            format('A owns %s | A sees own %s', cardinality(a_items), seen1));
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('user child denial: FoodLogItems',
            seen2 IN (0, -1) AND (r2 = '0 rows' OR r2 LIKE 'refused%') AND (r1 = '0 rows' OR r1 LIKE 'refused%'),
            format('B owns %s | A sees of B %s | A update B: %s | A delete B: %s', cardinality(b_items), seen2, r2, r1));
    END IF;

    ---------------------------------------------------------------- C. FoodLogItems: assigned versus unassigned dietitian
    IF c IS NULL OR d2 IS NULL OR cardinality(c_items) = 0 THEN
        notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'dietitian child: FoodLogItems',
            format('client items %s; assignment present %s; unassigned dietitian present %s',
                   cardinality(c_items), c IS NOT NULL, d2 IS NOT NULL));
    ELSE
        seen1 := pg_temp.nfr_count(d1, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogItemID" = ANY($1)', c_items);
        seen2 := pg_temp.nfr_count(d2, 'authenticated', 'SELECT count(*) FROM public."FoodLogItems" WHERE "FoodLogItemID" = ANY($1)', c_items);
        r1 := pg_temp.nfr_write(d1, 'authenticated', 'DELETE FROM public."FoodLogItems" WHERE "FoodLogItemID" = ANY($1)', c_items, NULL);
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('dietitian child assigned read: FoodLogItems', seen1 = cardinality(c_items),
            format('client owns %s | assigned sees %s', cardinality(c_items), seen1));
        checks := checks + 1;
        passes := passes + pg_temp.nfr_check('dietitian child denial: FoodLogItems',
            seen2 IN (0, -1) AND (r1 = '0 rows' OR r1 LIKE 'refused%'),
            format('client owns %s | unassigned sees %s | assigned delete: %s', cardinality(c_items), seen2, r1));
    END IF;

    ---------------------------------------------------------------- D. FoodLogs insert RLS (row without a meal slot)
    SELECT to_jsonb(f) INTO payload FROM public."FoodLogs" f WHERE f."UserID" = ua ORDER BY f."FoodLogID" LIMIT 1;
    IF payload IS NULL OR ub IS NULL THEN
        notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'user: FoodLogs insert claiming other owner', 'no template row');
    ELSE
        payload := jsonb_set(jsonb_set(payload, ARRAY['FoodLogID'], to_jsonb(gen_random_uuid())), ARRAY['MealSlotID'], 'null'::jsonb);
        ctl := pg_temp.nfr_write(ua, 'authenticated',
            'INSERT INTO public."FoodLogs" SELECT * FROM jsonb_populate_record(NULL::public."FoodLogs", $2)', NULL, payload);
        spoof := pg_temp.nfr_write(ua, 'authenticated',
            'INSERT INTO public."FoodLogs" SELECT * FROM jsonb_populate_record(NULL::public."FoodLogs", $2)', NULL,
            jsonb_set(payload, ARRAY['UserID'], to_jsonb(ub)));
        IF ctl = '1 rows' THEN
            checks := checks + 1;
            passes := passes + pg_temp.nfr_check('user: FoodLogs insert claiming other owner', spoof = 'refused 42501',
                format('own-account control insert (no meal slot): %s | insert claiming user B: %s (42501 = row-level security)', ctl, spoof));
        ELSE
            notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'user: FoodLogs insert claiming other owner',
                format('own-account control insert failed (%s) | insert claiming user B: %s', ctl, spoof));
        END IF;
    END IF;

    ---------------------------------------------------------------- E. Clinic administrator: records outside their clinic
    SELECT u."UserID" INTO m FROM public."Users" u
     WHERE u."Role" = 'ClinicAdmin' AND EXISTS (SELECT 1 FROM public."Clinics" k WHERE k."ManagerUserID" = u."UserID")
     ORDER BY u."UserID" LIMIT 1;
    IF m IS NULL THEN
        notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'clinic admin isolation', 'no clinic administrator manages a clinic');
    ELSE
        SELECT coalesce(array_agg(a."AppointmentID") FILTER (WHERE in_clinic), '{}'),
               coalesce(array_agg(a."AppointmentID") FILTER (WHERE NOT in_clinic), '{}')
          INTO inside, outside
          FROM (SELECT a."AppointmentID",
                       EXISTS (SELECT 1 FROM public."Dietitians" d JOIN public."Clinics" k ON k."ClinicID" = d."ClinicID"
                                WHERE d."DietitianID" = a."DietitianID" AND k."ManagerUserID" = m) AS in_clinic
                  FROM public."Appointments" a
                 WHERE a."UserID" IS DISTINCT FROM m AND a."DietitianID" <> m) a;

        seen1 := pg_temp.nfr_count(m, 'authenticated', 'SELECT count(*) FROM public."Appointments" WHERE "AppointmentID" = ANY($1)', inside);
        IF cardinality(inside) = 0 THEN
            notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'clinic admin permitted read', 'no appointments in their clinic');
        ELSE
            checks := checks + 1;
            passes := passes + pg_temp.nfr_check('clinic admin permitted read', seen1 = cardinality(inside),
                format('appointments of dietitians in their clinic %s | administrator sees %s', cardinality(inside), seen1));
        END IF;

        IF cardinality(outside) = 0 THEN
            notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'clinic admin denial: Appointments', 'no appointments outside their clinic');
        ELSE
            seen2 := pg_temp.nfr_count(m, 'authenticated', 'SELECT count(*) FROM public."Appointments" WHERE "AppointmentID" = ANY($1)', outside);
            r2 := pg_temp.nfr_write(m, 'authenticated', 'UPDATE public."Appointments" SET "Status" = "Status" WHERE "AppointmentID" = ANY($1)', outside, NULL);
            r1 := pg_temp.nfr_write(m, 'authenticated', 'DELETE FROM public."Appointments" WHERE "AppointmentID" = ANY($1)', outside, NULL);
            checks := checks + 1;
            passes := passes + pg_temp.nfr_check('clinic admin denial: Appointments',
                seen2 IN (0, -1) AND (r2 = '0 rows' OR r2 LIKE 'refused%') AND (r1 = '0 rows' OR r1 LIKE 'refused%'),
                format('appointments outside their clinic %s | administrator sees %s | update: %s | delete: %s',
                       cardinality(outside), seen2, r2, r1));

            SELECT count(*) INTO own FROM public."Payments" WHERE "AppointmentID" = ANY(outside);
            IF own = 0 THEN
                notes := notes + pg_temp.nfr_note('INCONCLUSIVE', 'clinic admin denial: Payments', 'no payments on appointments outside their clinic');
            ELSE
                seen2 := pg_temp.nfr_count(m, 'authenticated', 'SELECT count(*) FROM public."Payments" WHERE "AppointmentID" = ANY($1)', outside);
                checks := checks + 1;
                passes := passes + pg_temp.nfr_check('clinic admin denial: Payments', seen2 IN (0, -1),
                    format('payments on appointments outside their clinic %s | administrator sees %s', own, seen2));
            END IF;
        END IF;
    END IF;

    RAISE NOTICE 'SUMMARY | fixtures created % of % | counted checks % | passed % | failed % | inconclusive %',
        fx_ok, fx_total, checks, passes, checks - passes, notes;
END $probe$;

ROLLBACK;
