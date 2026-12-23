# FR-061 — Assigned client display names under Users RLS

## Problem

Proposed `users_select` RLS allows authenticated callers to read only their own
`Users` row (or admin). FR-061 needs `FullName` for clients already tied to the
signed-in dietitian by an Active `ClientAssignment` (or Booked/Completed
appointment for the assignable list), without opening the Users table.

`UserProfiles` does not store a display name. Email must never be projected.

## Secure fix

`Scripts/ProposedAssignedClientPublicNames.sql` defines:

`public.list_care_relationship_client_public_names() → (client_id, full_name)`

- `SECURITY DEFINER`, `search_path` locked
- Returns only Role=`User` rows where `auth.uid()` already has Active assignment
  **or** Booked/Completed appointment
- No client-id argument (no arbitrary lookup)
- `REVOKE ALL` from PUBLIC/anon; `GRANT EXECUTE` to `authenticated`
- Does **not** weaken `users_select`

`DietitianClientManagementService.LoadDisplayNamesAsync` prefers this function on
Npgsql and falls back to a FullName-only Users query for InMemory / pre-RLS hosts.

## Assignment lifecycle note

Creating an assignment requires an existing Booked/Completed appointment (same
rule as proposed `client_assignments_write` RLS). Ending sets Status=`Ended` and
preserves historical rows. Appointment booking itself remains FR-063.

## Apply (isolated only)

Prefer isolated project `oyfkgluxjnflnppkijyb`. Never apply to shared/production
without separate written approval.

```sql
-- run Scripts/ProposedAssignedClientPublicNames.sql via approved owner/trusted session
```

Safe rollback:

```sql
DROP FUNCTION IF EXISTS public.list_care_relationship_client_public_names();
```

## Verification (2026-12-23)

FR-061 was phone-verified on the isolated project `oyfkgluxjnflnppkijyb` **without** executing this script. The real client name appeared on the client detail screen. The script is therefore not required for FR-061 acceptance on that host. It stays an optional hardening step for hosts where the restrictive `users_select` policy hides names, and is not applied; any execution needs separate owner approval. Without names, the app labels clients "Client · <goal>" or "Assigned client".
