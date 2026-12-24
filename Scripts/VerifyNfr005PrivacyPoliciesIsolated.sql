-- NFR-005 (2026-12-24): who can read a client's photos, body assessments and medical conditions, before and after
-- the proposed policy change. ROLLBACK-ONLY: the change and the fixtures are undone at the end; no COMMIT.
-- STATUS: PROPOSAL. NOT RUN ON ANY DATABASE. Needs the owner's explicit approval. Isolated project only, through
-- the approved runner; never the shared project. Syntax has not been checked against PostgreSQL.
-- Output: policy definitions, labels and counts only. "before" lines are INFO: they record today's live access.
-- "after" lines are PASS or FAIL. INCONCLUSIVE = no such account or the client has no rows.
-- Locks the three tables and the photo policy for the length of the run (seconds).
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

-- Every policy outside the seven named below must stay identical.
CREATE TEMP TABLE nfr005_before ON COMMIT DROP AS
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('nutrition_photos_select', 'media_dietitian_read', 'body_assessments_dietitian_read', 'medical_conditions_dietitian_read', 'media_own', 'body_assessments_own', 'medical_conditions_own');

-- Live definitions, to compare with the rollback script.
SELECT schemaname, tablename, policyname, cmd, qual, with_check FROM pg_policies
 WHERE policyname IN ('nutrition_photos_select', 'media_dietitian_read', 'body_assessments_dietitian_read', 'medical_conditions_dietitian_read', 'media_own', 'body_assessments_own', 'medical_conditions_own') ORDER BY 1, 2, 3;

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

-- Temporary rows for that client, so every check has something to protect. A refused fixture is reported, not fatal.
DO $fixtures$
DECLARE c uuid; s text; path text;
BEGIN
    SELECT client INTO c FROM nfr005_actors;
    IF c IS NULL THEN RAISE EXCEPTION 'nfr005_no_active_assignment: nothing can be checked'; END IF;
    path := c::text || '/nfr005-fixture.jpg';
    FOREACH s IN ARRAY ARRAY[
        'INSERT INTO public."MedicalConditions" ("ConditionID", "UserID", "ConditionName", "ReviewStatus", "AutomaticPlanningAllowed", "RecordedAt") VALUES (gen_random_uuid(), $1, ''NFR-005 fixture'', ''Pending'', false, now())',
        'INSERT INTO public."BodyAssessments" ("BodyAssessmentID", "UserID", "CreatedAt", "PhotoRetentionChoice") VALUES (gen_random_uuid(), $1, now(), false)',
        'INSERT INTO public."MediaFiles" ("MediaID", "UserID", "StoragePath", "MediaType", "CreatedAt") VALUES (gen_random_uuid(), $1, $2, ''ProgressPhoto'', now())',
        'INSERT INTO storage.objects (bucket_id, name) SELECT ''nutrition-photos'', $2 WHERE $1 IS NOT NULL']
    LOOP
        BEGIN
            EXECUTE s USING c, path;
        EXCEPTION WHEN OTHERS THEN
            RAISE NOTICE 'FIXTURE refused % | %', SQLSTATE, left(s, 45);
        END;
    END LOOP;
END $fixtures$;

DO $before$
DECLARE
    a record; t record; ids uuid[]; own bigint; seen bigint; bad int := 0; checks int := 0;
BEGIN
    SELECT ARRAY[client] INTO ids FROM nfr005_actors;
    FOR t IN SELECT * FROM (VALUES
        ('MedicalConditions', 'SELECT count(*) FROM public."MedicalConditions" WHERE "UserID" = ANY($1)', true),
        ('BodyAssessments', 'SELECT count(*) FROM public."BodyAssessments" WHERE "UserID" = ANY($1)', true),
        ('MediaFiles', 'SELECT count(*) FROM public."MediaFiles" WHERE "UserID" = ANY($1)', true),
        ('Photo objects', 'SELECT count(*) FROM storage.objects WHERE bucket_id = ''nutrition-photos'' AND split_part(name, ''/'', 1) = ANY($1::text[])', true),
        ('UserProfiles (kept)', 'SELECT count(*) FROM public."UserProfiles" WHERE "UserID" = ANY($1)', false)) AS v(label, q, private)
    LOOP
        EXECUTE t.q INTO own USING ids;
        FOR a IN SELECT x.who, x.id FROM nfr005_actors n CROSS JOIN LATERAL (VALUES
            ('owner', n.client), ('assigned dietitian', n.assigned), ('other dietitian', n.unassigned),
            ('other user', n.stranger), ('administrator', n.administrator)) AS x(who, id)
        LOOP
            IF a.id IS NULL OR own = 0 THEN
                PERFORM pg_temp.nfr_note('INCONCLUSIVE', 'before: ' || t.label || ' / ' || a.who, 'no such account or no client rows');
                CONTINUE;
            END IF;
            seen := pg_temp.nfr_count(a.id, 'authenticated', t.q, ids);
            PERFORM pg_temp.nfr_note('INFO', 'before: ' || t.label || ' / ' || a.who, format('client owns %s | sees %s', own, seen));
        END LOOP;
    END LOOP;
END $before$;

-- BEGIN PROPOSED CHANGE
-- 1. Photos: an assigned dietitian no longer reads a client's photo objects or rows.
ALTER POLICY nutrition_photos_select ON storage.objects
    USING (bucket_id = 'nutrition-photos' AND (storage.foldername(name))[1] = auth.uid()::text);
DROP POLICY media_dietitian_read ON public."MediaFiles";
-- 2. Body assessments: same.
DROP POLICY body_assessments_dietitian_read ON public."BodyAssessments";
-- 3. Medical conditions: same. Owner decision: leave this line out if dietitians are meant to see conditions.
DROP POLICY medical_conditions_dietitian_read ON public."MedicalConditions";
-- 4. Administrators: owner only. The admin screens use the trusted backend login, not these policies.
ALTER POLICY media_own ON public."MediaFiles"
    USING ("UserID" = auth.uid())
    WITH CHECK ("UserID" = auth.uid() AND "StoragePath" ~ ('^' || "UserID"::text || '/[A-Za-z0-9._-]{1,200}$'));
ALTER POLICY body_assessments_own ON public."BodyAssessments"
    USING ("UserID" = auth.uid()) WITH CHECK ("UserID" = auth.uid());
ALTER POLICY medical_conditions_own ON public."MedicalConditions"
    USING ("UserID" = auth.uid()) WITH CHECK ("UserID" = auth.uid());
-- END PROPOSED CHANGE

DO $guard$
BEGIN
    IF (SELECT d FROM nfr005_before) IS DISTINCT FROM (
SELECT md5(string_agg(schemaname || '.' || tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''), ',' ORDER BY schemaname, tablename, policyname)) AS d
  FROM pg_policies WHERE schemaname IN ('public', 'storage') AND policyname NOT IN ('nutrition_photos_select', 'media_dietitian_read', 'body_assessments_dietitian_read', 'medical_conditions_dietitian_read', 'media_own', 'body_assessments_own', 'medical_conditions_own')) THEN
        RAISE EXCEPTION 'nfr005_unexpected_policy_change';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_policies
                WHERE ((schemaname = 'public' AND tablename IN ('MediaFiles', 'BodyAssessments', 'MedicalConditions'))
                       OR (schemaname = 'storage' AND policyname LIKE 'nutrition_photos_%'))
                  AND (coalesce(qual, '') || coalesce(with_check, '')) ~ '(is_admin|is_assigned_dietitian)') THEN
        RAISE EXCEPTION 'nfr005_wider_access_remains';
    END IF;
END $guard$;

DO $after$
DECLARE
    a record; t record; ids uuid[]; own bigint; seen bigint; bad int := 0; checks int := 0;
BEGIN
    SELECT ARRAY[client] INTO ids FROM nfr005_actors;
    FOR t IN SELECT * FROM (VALUES
        ('MedicalConditions', 'SELECT count(*) FROM public."MedicalConditions" WHERE "UserID" = ANY($1)', true),
        ('BodyAssessments', 'SELECT count(*) FROM public."BodyAssessments" WHERE "UserID" = ANY($1)', true),
        ('MediaFiles', 'SELECT count(*) FROM public."MediaFiles" WHERE "UserID" = ANY($1)', true),
        ('Photo objects', 'SELECT count(*) FROM storage.objects WHERE bucket_id = ''nutrition-photos'' AND split_part(name, ''/'', 1) = ANY($1::text[])', true),
        ('UserProfiles (kept)', 'SELECT count(*) FROM public."UserProfiles" WHERE "UserID" = ANY($1)', false)) AS v(label, q, private)
    LOOP
        EXECUTE t.q INTO own USING ids;
        FOR a IN SELECT x.who, x.id FROM nfr005_actors n CROSS JOIN LATERAL (VALUES
            ('owner', n.client), ('assigned dietitian', n.assigned), ('other dietitian', n.unassigned),
            ('other user', n.stranger), ('administrator', n.administrator)) AS x(who, id)
        LOOP
            IF a.id IS NULL OR own = 0 THEN
                PERFORM pg_temp.nfr_note('INCONCLUSIVE', 'after: ' || t.label || ' / ' || a.who, 'no such account or no client rows');
                CONTINUE;
            END IF;
            seen := pg_temp.nfr_count(a.id, 'authenticated', t.q, ids);
            IF NOT t.private AND a.who = 'administrator' THEN
                PERFORM pg_temp.nfr_note('INFO', 'after: ' || t.label || ' / ' || a.who, format('client owns %s | sees %s', own, seen));
                CONTINUE;
            END IF;
            checks := checks + 1;
            bad := bad + 1 - pg_temp.nfr_check('after: ' || t.label || ' / ' || a.who,
                CASE WHEN a.who = 'owner' OR (NOT t.private AND a.who = 'assigned dietitian') THEN seen = own ELSE seen IN (0, -1) END,
                format('client owns %s | sees %s', own, seen));
        END LOOP;
    END LOOP;
    RAISE NOTICE 'SUMMARY | counted checks % | passed % | failed %', checks, checks - bad, bad;
END $after$;

ROLLBACK;
