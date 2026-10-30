-- Proposed setup for the user-scoped session used by the profile endpoints (FR-002).
-- This file has NOT been executed. Run each step by hand, in order, after review.
-- It contains no passwords, API keys, or connection strings.
--
-- What the API does with this login (Data/UserScopedDatabase.cs), per request:
--   BEGIN;
--   SET LOCAL ROLE authenticated;
--   SELECT set_config('request.jwt.claims', '{"sub":"<validated sub>","role":"authenticated"}', true),
--          set_config('request.jwt.claim.sub', '<validated sub>', true),
--          set_config('request.jwt.claim.role', 'authenticated', true);
--   SELECT auth.uid(), current_user, <login has rolsuper or rolbypassrls>;
--     -- the request is refused unless auth.uid() = sub, current_user = authenticated,
--     -- and the login bypasses nothing
--   ... EF Core queries, filtered by the RLS policies ...
--   COMMIT;  -- or ROLLBACK; both discard the LOCAL settings before the connection is pooled again
-- The sub comes only from a validated Supabase access token, never from the request body.

-- Step 1 (read-only). Confirm what auth.uid() reads on this project.
-- Expected on current Supabase: it reads request.jwt.claim.sub and/or the "sub"
-- key of request.jwt.claims. The API sets both. If the body reads anything else,
-- stop: the API's own check will refuse every request until the code is updated.
SELECT pg_get_functiondef('auth.uid()'::regprocedure);

-- Step 2. Apply Scripts/ProposedSupabaseAuthRlsAndStorage.sql, following its header
-- (create smartnutrition_trusted first, then run the transaction). It enables RLS on
-- every application table and grants table privileges to authenticated, which this
-- login uses. Without it, the profile endpoints fail with permission errors.

-- Step 3. Create the restricted login. Run once; it fails if the role already exists.
-- NOINHERIT: the login has no table privileges of its own until SET ROLE authenticated.
-- NOBYPASSRLS / NOSUPERUSER: row-level security always applies.
CREATE ROLE smartnutrition_api LOGIN NOINHERIT NOBYPASSRLS NOSUPERUSER NOCREATEDB NOCREATEROLE;

-- Step 4. Allow it to switch to authenticated, and nothing else.
-- PostgreSQL 16+ syntax; INHERIT FALSE keeps the privileges available only after SET ROLE.
GRANT authenticated TO smartnutrition_api WITH INHERIT FALSE, SET TRUE;

-- Step 5. Set the password interactively, never in a file:
--   psql:  \password smartnutrition_api
-- Then store the connection string only in .NET User Secrets, from the project folder:
--   dotnet user-secrets set "ConnectionStrings:UserConnection" "Host=...;Port=5432;Database=postgres;Username=smartnutrition_api;Password=...;SSL Mode=Require"
-- Through the Supabase pooler the username is smartnutrition_api.<project-ref>.
-- The API refuses to start if this key names postgres, supabase_admin, or smartnutrition_trusted.

-- Step 6 (read-only). Verify the login.
-- Expected: rolcanlogin = true, rolinherit = false, rolsuper = false, rolbypassrls = false.
SELECT rolname, rolcanlogin, rolinherit, rolsuper, rolbypassrls
FROM pg_catalog.pg_roles
WHERE rolname = 'smartnutrition_api';

-- Expected: exactly one row, role authenticated, inherit_option = false, set_option = true.
SELECT r.rolname AS role, m.inherit_option, m.set_option
FROM pg_catalog.pg_auth_members m
JOIN pg_catalog.pg_roles r ON r.oid = m.roleid
WHERE m.member = 'smartnutrition_api'::regrole;

-- Step 7. Seed the allergy, dietary-preference, and cuisine lists:
--   dotnet run -- migrate-database
-- This applies only 20261030073134_SeedProfileLookups (inserts into Allergens,
-- DietaryPreferences, and Cuisines). It uses DefaultConnection, not this login.

-- Rollback, if the login must be removed (no data depends on it):
--   REVOKE authenticated FROM smartnutrition_api;
--   DROP ROLE smartnutrition_api;
