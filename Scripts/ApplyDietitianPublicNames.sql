-- FR-060 Dietitian Search and Profiles: public display names of verified dietitians.
-- REVIEW / APPLY ONLY AFTER explicit approval for the shared database.
--
-- Why: public."Dietitians" has no name column, and users_select on public."Users"
-- lets a signed-in user read only their own row. Regular users therefore cannot see
-- a dietitian's name when browsing dietitians.
--
-- What this exposes, and nothing more:
--   * "DietitianID" and "FullName" only (no email, role, dates, or other columns)
--   * only for users whose role is Dietitian AND whose Dietitians row is Verified
--   * only to signed-in users (authenticated); never to anon or PUBLIC
--
-- How: a SECURITY DEFINER function with a fixed search_path, instead of a view, so
-- the Verified/Dietitian filter cannot be bypassed and callers get no table access.
-- It reads public."Users" as the function owner; it does not change any table, policy,
-- or the Users row-level security. Safe to re-run (CREATE OR REPLACE + idempotent grants).

BEGIN;

CREATE OR REPLACE FUNCTION public.dietitian_public_names(dietitian_ids uuid[])
RETURNS TABLE ("DietitianID" uuid, "FullName" text)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT dietitian."DietitianID", account."FullName"::text
    FROM public."Dietitians" AS dietitian
    JOIN public."Users" AS account ON account."UserID" = dietitian."DietitianID"
    WHERE dietitian."DietitianID" = ANY (dietitian_ids)
      AND dietitian."VerificationStatus" = 'Verified'
      AND account."Role" = 'Dietitian';
$$;

REVOKE ALL ON FUNCTION public.dietitian_public_names(uuid[]) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.dietitian_public_names(uuid[]) FROM anon;
GRANT EXECUTE ON FUNCTION public.dietitian_public_names(uuid[]) TO authenticated;

COMMIT;

-- Post-apply checks (run separately, read-only):
-- SELECT proname, prosecdef FROM pg_proc WHERE proname = 'dietitian_public_names';
-- SELECT has_function_privilege('authenticated', 'public.dietitian_public_names(uuid[])', 'EXECUTE');  -- true
-- SELECT has_function_privilege('anon', 'public.dietitian_public_names(uuid[])', 'EXECUTE');           -- false
