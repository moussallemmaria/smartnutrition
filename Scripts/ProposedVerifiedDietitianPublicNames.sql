-- Proposed FR-060 public display-name projection for verified dietitians.
-- NOT executed. Apply only after explicit approval on an approved non-production
-- host (prefer isolated project oyfkgluxjnflnppkijyb). Never run against production
-- without a separate written approval.
--
-- Problem
--   Proposed users_select RLS allows authenticated callers to read only their own
--   Users row (or admin). Dietitian browse needs the public FullName of other
--   verified dietitians without opening the entire Users table.
--
-- What this exposes
--   To role authenticated only: DietitianID + FullName for rows where
--   Users.Role = 'Dietitian' AND Dietitians.VerificationStatus = 'Verified'.
--   Email, medical data, client assignments, appointments, and other Users
--   columns are not returned.
--
-- What this does not do
--   Does not weaken users_select.
--   Does not grant SELECT on public."Users" to the public.
--   Does not create ClientAssignment, appointments, or bookings.
--
-- Safe rollback
--   DROP FUNCTION IF EXISTS public.list_verified_dietitian_public_names();

CREATE OR REPLACE FUNCTION public.list_verified_dietitian_public_names()
RETURNS TABLE(dietitian_id uuid, full_name text)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = public
AS $$
    SELECT dietitian."DietitianID",
           users."FullName"
    FROM public."Dietitians" AS dietitian
    INNER JOIN public."Users" AS users
        ON users."UserID" = dietitian."DietitianID"
    WHERE dietitian."VerificationStatus" = 'Verified'
      AND users."Role" = 'Dietitian';
$$;

REVOKE ALL ON FUNCTION public.list_verified_dietitian_public_names() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.list_verified_dietitian_public_names() TO authenticated;
