-- NFR-005 (2026-12-24): who can read a client's profile, Users row and name, before and after the proposed name-only
-- change. ROLLBACK-ONLY: everything is undone at the end; no COMMIT.
-- Isolated project only, with the owner's explicit approval; never the shared project. Runs are recorded in
-- Docs/implementation/privacy-nfr005.md.
-- Output: policy definitions, labels and row counts only, no names or ids. "before" lines are INFO: they record today's
-- live access. "after" lines are PASS or FAIL. INCONCLUSIVE = no such account. -1 rows = permission denied.
-- Locks Users and UserProfiles for the length of the run (seconds), so sign-ins may wait briefly.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';
SET LOCAL lock_timeout = '5s';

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

-- Every policy outside the three named below must stay identical.
CREATE TEMP TABLE nfr005_before ON COMMIT DROP AS
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('user_profiles_dietitian_read', 'user_profiles_own', 'users_select');

-- Live definitions, to compare with the rollback script.
SELECT schemaname, tablename, policyname, cmd, qual, with_check FROM pg_policies
 WHERE policyname IN ('user_profiles_dietitian_read', 'user_profiles_own', 'users_select') ORDER BY 1, 2, 3;

CREATE TEMP TABLE nfr005_actors ON COMMIT DROP AS
SELECT ca."UserID" AS client, ca."DietitianID" AS assigned,
       (SELECT u."UserID" FROM public."Users" u WHERE u."Role" = 'Dietitian'
           AND NOT EXISTS (SELECT 1 FROM public."ClientAssignments" x
                            WHERE x."DietitianID" = u."UserID" AND x."UserID" = ca."UserID" AND x."Status" = 'Active')
         ORDER BY u."UserID" LIMIT 1) AS unassigned,
       (SELECT u."UserID" FROM public."Users" u WHERE u."Role" = 'User' AND u."UserID" <> ca."UserID" ORDER BY u."UserID" LIMIT 1) AS stranger,
       (SELECT u."UserID" FROM public."Users" u WHERE u."Role" = 'Admin' ORDER BY u."UserID" LIMIT 1) AS administrator
  FROM public."ClientAssignments" ca
  JOIN public."Users" du ON du."UserID" = ca."DietitianID" AND du."Role" = 'Dietitian'
  JOIN public."Users" cu ON cu."UserID" = ca."UserID" AND cu."Role" = 'User'
 WHERE ca."Status" = 'Active' ORDER BY ca."UserID", ca."DietitianID" LIMIT 1;

DO $actors$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM nfr005_actors a JOIN public."UserProfiles" p ON p."UserID" = a.client) THEN
        RAISE EXCEPTION 'nfr005_no_assigned_client_with_a_profile: nothing can be checked';
    END IF;
END $actors$;

DO $before$
DECLARE
    a record; t record; ids uuid[]; seen bigint; want bigint; bad int := 0; checks int := 0;
BEGIN
    SELECT ARRAY[client] INTO ids FROM nfr005_actors;
    FOR t IN SELECT * FROM (VALUES
        ('UserProfiles row', 'SELECT count(*) FROM public."UserProfiles" WHERE "UserID" = $1[1]', ARRAY['owner']),
        ('Users row', 'SELECT count(*) FROM public."Users" WHERE "UserID" = $1[1]', ARRAY['owner']),
        ('Profile update', 'WITH u AS (UPDATE public."UserProfiles" SET "TimeZone" = "TimeZone" WHERE "UserID" = $1[1] RETURNING 1) SELECT count(*) FROM u', ARRAY['owner']),
        ('Client name', 'SELECT count(*) FROM public.list_care_relationship_client_public_names() WHERE client_id = $1[1] AND full_name IS NOT NULL', ARRAY['assigned dietitian'])) AS v(label, q, allowed)
    LOOP
        FOR a IN SELECT x.who, x.id FROM nfr005_actors n CROSS JOIN LATERAL (VALUES
            ('owner', n.client), ('assigned dietitian', n.assigned), ('other dietitian', n.unassigned),
            ('other user', n.stranger), ('administrator', n.administrator)) AS x(who, id)
        LOOP
            -- A dietitian with a past booking may still get the name, so that pair is reported, not counted.
            IF a.id IS NULL THEN
                PERFORM pg_temp.nfr_note('INCONCLUSIVE', 'before: ' || t.label || ' / ' || a.who, 'no such account');
                CONTINUE;
            END IF;
            seen := pg_temp.nfr_count(a.id, 'authenticated', t.q, ids);
            PERFORM pg_temp.nfr_note('INFO', 'before: ' || t.label || ' / ' || a.who, format('rows %s', seen));
        END LOOP;
    END LOOP;
END $before$;

-- BEGIN PROPOSED CHANGE
-- 1. An assigned dietitian no longer reads the profile row. The client's name still comes from
--    list_care_relationship_client_public_names(); the API sends six care fields through the trusted login.
DROP POLICY user_profiles_dietitian_read ON public."UserProfiles";
-- 2. Administrators read and write only their own profile row, and read only their own Users row. The admin screens
--    use the trusted backend login, not these policies.
ALTER POLICY user_profiles_own ON public."UserProfiles"
    USING ("UserID" = auth.uid()) WITH CHECK ("UserID" = auth.uid());
ALTER POLICY users_select ON public."Users"
    USING ("UserID" = auth.uid());
-- END PROPOSED CHANGE

DO $guard$
BEGIN
    IF (SELECT d FROM nfr005_before) IS DISTINCT FROM (
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('user_profiles_dietitian_read', 'user_profiles_own', 'users_select')) THEN
        RAISE EXCEPTION 'nfr005_unexpected_policy_change';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_policies WHERE schemaname = 'public' AND tablename IN ('Users', 'UserProfiles')
                  AND (coalesce(qual, '') || coalesce(with_check, '')) ~ '(is_admin|is_assigned_dietitian)') THEN
        RAISE EXCEPTION 'nfr005_wider_access_remains';
    END IF;
END $guard$;

DO $after$
DECLARE
    a record; t record; ids uuid[]; seen bigint; want bigint; bad int := 0; checks int := 0;
BEGIN
    SELECT ARRAY[client] INTO ids FROM nfr005_actors;
    FOR t IN SELECT * FROM (VALUES
        ('UserProfiles row', 'SELECT count(*) FROM public."UserProfiles" WHERE "UserID" = $1[1]', ARRAY['owner']),
        ('Users row', 'SELECT count(*) FROM public."Users" WHERE "UserID" = $1[1]', ARRAY['owner']),
        ('Profile update', 'WITH u AS (UPDATE public."UserProfiles" SET "TimeZone" = "TimeZone" WHERE "UserID" = $1[1] RETURNING 1) SELECT count(*) FROM u', ARRAY['owner']),
        ('Client name', 'SELECT count(*) FROM public.list_care_relationship_client_public_names() WHERE client_id = $1[1] AND full_name IS NOT NULL', ARRAY['assigned dietitian'])) AS v(label, q, allowed)
    LOOP
        FOR a IN SELECT x.who, x.id FROM nfr005_actors n CROSS JOIN LATERAL (VALUES
            ('owner', n.client), ('assigned dietitian', n.assigned), ('other dietitian', n.unassigned),
            ('other user', n.stranger), ('administrator', n.administrator)) AS x(who, id)
        LOOP
            -- A dietitian with a past booking may still get the name, so that pair is reported, not counted.
            IF a.id IS NULL THEN
                PERFORM pg_temp.nfr_note('INCONCLUSIVE', 'after: ' || t.label || ' / ' || a.who, 'no such account');
                CONTINUE;
            END IF;
            seen := pg_temp.nfr_count(a.id, 'authenticated', t.q, ids);
            IF t.label = 'Client name' AND a.who = 'other dietitian' THEN
                PERFORM pg_temp.nfr_note('INFO', 'after: ' || t.label || ' / ' || a.who, format('rows %s', seen));
                CONTINUE;
            END IF;
            want := CASE WHEN a.who = ANY(t.allowed) THEN 1 ELSE 0 END;
            checks := checks + 1;
            bad := bad + 1 - pg_temp.nfr_check('after: ' || t.label || ' / ' || a.who,
                seen = want OR (want = 0 AND seen = -1), format('expected %s | got %s', want, seen));
        END LOOP;
    END LOOP;
    -- Every account still reads its own Users row, and the administrator test function still works.
    FOR a IN SELECT x.who, x.id FROM nfr005_actors n CROSS JOIN LATERAL (VALUES
        ('assigned dietitian', n.assigned), ('administrator', n.administrator)) AS x(who, id) WHERE x.id IS NOT NULL
    LOOP
        checks := checks + 1;
        bad := bad + 1 - pg_temp.nfr_check('after: own Users row / ' || a.who,
            pg_temp.nfr_count(a.id, 'authenticated', 'SELECT count(*) FROM public."Users" WHERE "UserID" = $1[1]', ARRAY[a.id]) = 1, 'expected 1');
        checks := checks + 1;
        bad := bad + 1 - pg_temp.nfr_check('after: is_admin() / ' || a.who,
            pg_temp.nfr_count(a.id, 'authenticated', 'SELECT count(*) FROM (SELECT 1 WHERE public.is_admin() AND $1 IS NOT NULL) s', ids)
                = CASE WHEN a.who = 'administrator' THEN 1 ELSE 0 END, 'administrator only');
    END LOOP;
    -- The API's trusted login must still reach the profile and the assignment.
    checks := checks + 1;
    bad := bad + 1 - pg_temp.nfr_check('after: trusted login can read profiles',
        EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_trusted' AND rolbypassrls)
            AND has_table_privilege('smartnutrition_trusted', 'public."UserProfiles"', 'SELECT')
            AND has_table_privilege('smartnutrition_trusted', 'public."ClientAssignments"', 'SELECT'), 'BYPASSRLS and SELECT');
    RAISE NOTICE 'SUMMARY | counted checks % | passed % | failed %', checks, checks - bad, bad;
END $after$;

ROLLBACK;
