-- NFR-004 database-layer verification (isolated project only). ROLLBACK-ONLY: nothing is kept.
-- Part 1 reads privileges and RLS settings from the catalog.
-- Part 2 acts as ordinary user A (role authenticated, JWT sub = A) and as anon, against every public table
-- that has a "UserID" column: counts what A can see of A's and of user B's rows, and tries to UPDATE and
-- DELETE B's rows. Each write attempt runs in its own subtransaction that is always rolled back, and the
-- whole script ends in ROLLBACK. Output: table names and row counts only (no user IDs, emails or values).
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';

-- Part 1a: TRUNCATE / write privileges of client roles on Payments.
SELECT r AS role,
       has_table_privilege(r, 'public."Payments"', 'SELECT')   AS sel,
       has_table_privilege(r, 'public."Payments"', 'INSERT')   AS ins,
       has_table_privilege(r, 'public."Payments"', 'UPDATE')   AS upd,
       has_table_privilege(r, 'public."Payments"', 'DELETE')   AS del,
       has_table_privilege(r, 'public."Payments"', 'TRUNCATE') AS trunc
FROM unnest(ARRAY['anon', 'authenticated']) AS r;

-- Part 1b: public tables on which anon or authenticated still hold TRUNCATE (TRUNCATE ignores RLS).
SELECT count(*) FILTER (WHERE has_table_privilege('authenticated', c.oid, 'TRUNCATE')) AS authenticated_truncate_tables,
       count(*) FILTER (WHERE has_table_privilege('anon', c.oid, 'TRUNCATE'))          AS anon_truncate_tables,
       count(*)                                                                        AS public_tables
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind = 'r';

-- Part 1c: tables with a "UserID" column: RLS enabled? how many policies?
SELECT c.relname AS table_name, c.relrowsecurity AS rls_on, c.relforcerowsecurity AS rls_forced,
       (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid) AS policies
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'UserID' AND NOT a.attisdropped
WHERE n.nspname = 'public' AND c.relkind = 'r'
ORDER BY 1;

-- Part 2: behavioural probe (two ordinary test users with the most owned rows; the owner's real Google account is excluded).
DO $probe$
DECLARE
    ids uuid[];
    user_a uuid;
    user_b uuid;
    t text;
    own_a bigint; own_b bigint; vis_a bigint; vis_b bigint; anon_rows text;
    n bigint;
    upd text; del text;
BEGIN
    SELECT array_agg(u."UserID" ORDER BY
               (SELECT count(*) FROM public."FoodLogs" f WHERE f."UserID" = u."UserID")
             + (SELECT count(*) FROM public."MealPlans" m WHERE m."UserID" = u."UserID")
             + (SELECT count(*) FROM public."Payments" p WHERE p."UserID" = u."UserID") DESC,
             u."UserID")
      INTO ids
      FROM public."Users" u
     WHERE u."Role" = 'User' AND u."UserID"::text NOT LIKE 'defc0f40%';
    IF coalesce(array_length(ids, 1), 0) < 2 THEN
        RAISE EXCEPTION 'nfr004_probe_needs_two_users';
    END IF;
    user_a := ids[1];
    user_b := ids[2];

    FOR t IN
        SELECT c.relname
          FROM pg_class c
          JOIN pg_namespace ns ON ns.oid = c.relnamespace
          JOIN pg_attribute at ON at.attrelid = c.oid AND at.attname = 'UserID' AND NOT at.attisdropped
         WHERE ns.nspname = 'public' AND c.relkind = 'r'
         ORDER BY 1
    LOOP
        EXECUTE 'RESET ROLE';
        EXECUTE format('SELECT count(*) FILTER (WHERE "UserID" = $1), count(*) FILTER (WHERE "UserID" = $2) FROM public.%I', t)
           INTO own_a, own_b USING user_a, user_b;

        -- anon: should see nothing.
        EXECUTE 'SET LOCAL ROLE anon';
        PERFORM set_config('request.jwt.claims', '{"role":"anon"}', true);
        PERFORM set_config('request.jwt.claim.sub', '', true);
        BEGIN
            EXECUTE format('SELECT count(*) FROM public.%I', t) INTO n;
            anon_rows := n::text;
        EXCEPTION WHEN insufficient_privilege THEN anon_rows := 'denied';
        END;

        -- ordinary user A.
        EXECUTE 'RESET ROLE';
        EXECUTE 'SET LOCAL ROLE authenticated';
        PERFORM set_config('request.jwt.claims', json_build_object('sub', user_a, 'role', 'authenticated')::text, true);
        PERFORM set_config('request.jwt.claim.sub', user_a::text, true);
        BEGIN
            EXECUTE format('SELECT count(*) FILTER (WHERE "UserID" = $1), count(*) FILTER (WHERE "UserID" = $2) FROM public.%I', t)
               INTO vis_a, vis_b USING user_a, user_b;
        EXCEPTION WHEN insufficient_privilege THEN vis_a := -1; vis_b := -1;
        END;

        BEGIN
            EXECUTE format('UPDATE public.%I SET "UserID" = "UserID" WHERE "UserID" = $1', t) USING user_b;
            GET DIAGNOSTICS n = ROW_COUNT;
            RAISE EXCEPTION USING ERRCODE = 'P0099', MESSAGE = n::text;   -- always undo
        EXCEPTION
            WHEN SQLSTATE 'P0099' THEN upd := SQLERRM || ' rows';
            WHEN OTHERS THEN upd := 'refused ' || SQLSTATE;
        END;

        BEGIN
            EXECUTE format('DELETE FROM public.%I WHERE "UserID" = $1', t) USING user_b;
            GET DIAGNOSTICS n = ROW_COUNT;
            RAISE EXCEPTION USING ERRCODE = 'P0099', MESSAGE = n::text;   -- always undo
        EXCEPTION
            WHEN SQLSTATE 'P0099' THEN del := SQLERRM || ' rows';
            WHEN OTHERS THEN del := 'refused ' || SQLSTATE;
        END;

        EXECUTE 'RESET ROLE';
        RAISE NOTICE '% | owned A=% B=% | A sees own=% of B=% | A update B: % | A delete B: % | anon sees: %',
            rpad(t, 34), own_a, own_b,
            CASE WHEN vis_a < 0 THEN 'denied' ELSE vis_a::text END,
            CASE WHEN vis_b < 0 THEN 'denied' ELSE vis_b::text END,
            upd, del, anon_rows;
    END LOOP;
END $probe$;

ROLLBACK;
