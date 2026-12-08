-- Proposed FR-061 public display-name projection for dietitian care relationships.
-- NOT executed by the app startup path. Apply only after explicit approval on an
-- approved non-production host (prefer isolated project oyfkgluxjnflnppkijyb).
-- Never run against production or the shared project without separate written approval.
--
-- Problem
--   Proposed users_select RLS allows authenticated callers to read only their own
--   Users row (or admin). FR-061 needs the FullName of clients who already have an
--   Active ClientAssignment (or a Booked/Completed appointment) with the signed-in
--   dietitian, without opening the entire Users table.
--
-- What this exposes
--   To role authenticated only: client_id + full_name for Users.Role = 'User' rows
--   where EITHER:
--     - an Active ClientAssignment exists for DietitianID = auth.uid(), OR
--     - a Booked/Completed Appointment exists for DietitianID = auth.uid().
--   Login addresses, credentials, medical rows, and other Users columns are not returned.
--   Callers cannot look up arbitrary user IDs: the function never accepts a client
--   id argument; it only projects rows already tied to auth.uid().
--
-- What this does not do
--   Does not weaken users_select.
--   Does not grant SELECT on public."Users" to the public.
--   Does not create appointments, payments, or assignments.
--
-- Safe rollback
--   DROP FUNCTION IF EXISTS public.list_care_relationship_client_public_names();

CREATE OR REPLACE FUNCTION public.list_care_relationship_client_public_names()
RETURNS TABLE(client_id uuid, full_name text)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT DISTINCT users."UserID",
           users."FullName"
    FROM public."Users" AS users
    WHERE users."Role" = 'User'
      AND auth.uid() IS NOT NULL
      AND (
          EXISTS (
              SELECT 1
              FROM public."ClientAssignments" AS assignment
              WHERE assignment."UserID" = users."UserID"
                AND assignment."DietitianID" = auth.uid()
                AND assignment."Status" = 'Active'
          )
          OR EXISTS (
              SELECT 1
              FROM public."Appointments" AS appointment
              WHERE appointment."UserID" = users."UserID"
                AND appointment."DietitianID" = auth.uid()
                AND appointment."Status" IN ('Booked', 'Completed')
          )
      );
$$;

REVOKE ALL ON FUNCTION public.list_care_relationship_client_public_names() FROM PUBLIC, anon;
GRANT EXECUTE ON FUNCTION public.list_care_relationship_client_public_names() TO authenticated;
