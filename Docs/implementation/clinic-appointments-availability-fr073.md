# FR-073 Clinic Appointments and Availability

**Status: CV (Completed and Verified), 2026-12-15, for the approved isolated university-project prototype scope.**
- The schema was applied to the isolated project `oyfkgluxjnflnppkijyb` only (approval checkpoint 1).
- The rolled-back database verification passed 168 / 168 (checkpoint 2).
- The isolated API, integration and iPhone checks passed for the Clinic Admin, Regular User and Dietitian accounts (checkpoint 3, user-confirmed).
- The final read-only database verification passed.
- Two items are **not** claimed as passed: byte-for-byte RLS policy identity (NOT VERIFIED) and the platform Admin actor (NOT TESTED). See **Deployment and verification record** and **Limitations** below.
- The shared and production projects are not applied.

> **Deployment order.** EF Core now maps `Appointments.ClinicID` and `Appointments.ClinicAttribution`, so every appointment query reads those columns. This API build therefore cannot run against a database until `Scripts/ApplyAppointmentClinicOwnership.sql` has been applied to it. Booking, appointment and payment screens would fail before that. The isolated project has it; the shared and production projects do not. The earlier build cannot run FR-072 after the script either, because it does not declare the acting clinic administrator. The full sequence is in **Deployment sequence** below: stop the API and the hold sweeper, apply, verify, then deploy.

## Requirement and approved business rules

A clinic administrator can view the clinic's appointments (read-only) and manage the availability of the clinic's dietitians.

- **A. Ownership.** `Appointments.ClinicID` (nullable, FK to Clinics, ON DELETE RESTRICT) records the clinic an appointment belongs to.
  - A new booking takes the dietitian's clinic at booking time. The database sets it; a client value is never trusted.
  - An independent booking has no clinic.
  - A rescheduled replacement keeps the original's clinic and attribution, including Unresolved.
  - Ownership never changes after creation.
  - The 29 existing appointments keep no clinic and are **Unresolved**: no backfill, no inference, no fallback to current membership.
- **B. Attribution.** `ClinicAttribution` is one of three values. A check constraint forbids any other combination.
  - `Booking`: a clinic is set.
  - `Independent`: no clinic.
  - `Unresolved`: no clinic.
- **C. Membership history.** `DietitianClinicChanges` is append-only. FR-072 add and remove each write a row with the previous clinic, the new clinic, the time, the acting administrator and the source.
  - A **Baseline** row records each membership **observed when the script ran. This is not the date the dietitian joined.**
- **D. Protected `Dietitians.ClinicID`.** Only the trusted backend may change it, acting for a validated clinic administrator who manages the old clinic (if any) and the new clinic (if any). A direct transfer from A to B therefore needs authority over both clinics. The remove-then-add workflow remains the normal path.
- **E. Clinic appointments are strictly read-only.**
  - Each row shows the client's name, the dietitian, date and time, mode and status.
  - Upcoming and Past tabs (by start time), a dietitian filter and pages of 50. Former dietitians are marked.
  - No email or contact details, no price, no deposit, no payments, no cancel or reschedule.
- **F. Clinic availability.** One-off windows of the clinic's current dietitians (no opening-hours system), created, edited and soft-removed under the FR-062 rules and messages.
  - Independent dietitians and other clinics' dietitians cannot be changed.
  - Concurrency: a per-dietitian transaction lock, the window row lock, comparison with the values last seen (409 when they differ), and a database exclusion constraint.
- **G. Availability audit.** `DietitianAvailabilityChanges` is append-only and written by a database trigger for both flows. Each row records the window, the dietitian, the action, the actor (validated, never from the client), the actor type, the time, and the values before and after.
- **H. FR-070 and FR-071 fixes.** The verified cross-clinic leak is fixed.
  - **FR-070:** deposit visibility for a clinic administrator follows the appointment's stored clinic.
  - **FR-071:** the dashboard's upcoming count and the clients list follow stored ownership. Current assignments stay visible, flagged as a current relationship.
- **I. UI.** The FR-073 dashboard tile is enabled, with screens `/clinic/appointments`, `/clinic/availability` and `/clinic/availability-edit`. Profile links are added. A neutral notice, without counts, reads: "Appointments booked before clinic records began are not shown here."

## Schema (`Migrations/20261215122420_AddAppointmentClinicOwnership.cs`, `Scripts/ApplyAppointmentClinicOwnership.sql`)

The companion script creates **everything**: columns, tables, constraints, indexes, triggers, functions, policies and privileges. The EF model and snapshot describe the columns and tables so that EF maps them, but the migration itself performs **no DDL** (see **EF migration safety**). The migration is **not** applied by `DatabaseMigrationRunner`, and `TargetMigration` stays pinned at `20261114105432_AddMealCatalogSeed`.

| Object | Definition |
|---|---|
| `Appointments."ClinicID"` | `uuid NULL`, `FK_Appointments_Clinics_ClinicID` ON DELETE RESTRICT, index `IX_Appointments_ClinicID_StartsAt` (ClinicID, StartsAt) WHERE ClinicID IS NOT NULL |
| `Appointments."ClinicAttribution"` | `varchar(20) NOT NULL DEFAULT 'Unresolved'` (constant default: no row rewrite). `CK_Appointments_ClinicAttribution` (the three values); `CK_Appointments_ClinicAttributionClinic` (Booking ⇔ clinic set; Independent/Unresolved ⇔ no clinic) |
| `DietitianClinicChanges` | ChangeID (gen_random_uuid), DietitianID, PreviousClinicID, NewClinicID, ChangedAt (clock_timestamp), ChangedByUserID, Source ∈ {ClinicAdmin, Baseline}; shape check (ClinicAdmin rows have an actor and a real change; Baseline rows have no actor, no previous clinic, a new clinic); FKs RESTRICT; indexes (DietitianID, ChangedAt), PreviousClinicID, NewClinicID, ChangedByUserID |
| `DietitianAvailabilityChanges` | ChangeID, AvailabilityID (no FK, so history outlives a hard delete), DietitianID, Action ∈ {Created, Edited, Removed, Deleted}, ActorUserID, ActorType ∈ {Dietitian, ClinicAdmin, Admin, Backend, Database} (actor required for the first three, absent for the last two), ChangedAt, Previous/New StartsAt, EndsAt, Mode, Status; indexes (AvailabilityID, ChangedAt), (DietitianID, ChangedAt), ActorUserID |
| `EX_DietitianAvailability_Open_NoOverlap` | `EXCLUDE USING gist ("DietitianID" WITH =, tstzrange("StartsAt","EndsAt",'[)') WITH &&) WHERE ("Status" = 'Open')` (touching windows allowed, as in the API) |

### Triggers and functions (all SECURITY DEFINER, `search_path = pg_catalog, public, pg_temp`, no client EXECUTE)

| Trigger | Function | Rule |
|---|---|---|
| `appointments_clinic_ownership` BEFORE INSERT OR UPDATE ON Appointments | `assign_appointment_clinic()` | INSERT of a replacement (`RescheduledFromAppointmentID` set): accepted only from the trusted backend (`appointment_reschedule_requires_trusted_backend`), only when the transaction-local marker `smartnutrition.reschedule_original_id` names that same original (`appointment_reschedule_not_authorised`), and only when the original exists (`appointment_reschedule_original_missing`, read `FOR UPDATE`), is already Rescheduled, has a user, and has the same UserID and DietitianID (`appointment_reschedule_original_mismatch`) and no other replacement (`appointment_reschedule_already_replaced`). Its ClinicID and ClinicAttribution are then copied exactly (Unresolved stays Unresolved). Any other INSERT: the dietitian's clinic now (read `FOR SHARE`, so a concurrent FR-072 change is ordered) → Booking or Independent. The caller's values are always overwritten. UPDATE: a change to ClinicID or ClinicAttribution raises `appointment_clinic_is_immutable`, and a change to RescheduledFromAppointmentID raises `appointment_reschedule_link_is_immutable`, for every login |
| `dietitians_protect_clinic` BEFORE INSERT OR UPDATE OF ClinicID ON Dietitians | `protect_dietitian_clinic()` | INSERT with no clinic: allowed. INSERT from a signed-in (JWT) session: ClinicID forced to NULL. INSERT with a clinic from any other session (trusted backend and table owner included): refused with `clinic_assignment_requires_existing_dietitian`. UPDATE of ClinicID requires `is_trusted_backend()`, `smartnutrition.actor_role = 'ClinicAdmin'`, an actor whose stored role is ClinicAdmin, and that actor managing the old **and** new clinic (`clinic_change_requires_clinic_administrator`, `clinic_change_not_authorised`) |
| `dietitians_record_clinic_change` AFTER UPDATE OF ClinicID ON Dietitians | `record_dietitian_clinic_change()` | One history row per real change, Source ClinicAdmin, actor from the validated setting |
| `dietitian_availability_record_change` AFTER INSERT OR UPDATE OR DELETE ON DietitianAvailability | `record_availability_change()` | One audit row per change. Actor: `auth.uid()` with its stored role (Dietitian / ClinicAdmin / Admin; any other role is refused); for the trusted backend the declared clinic administrator, re-validated as manager of the dietitian's current clinic (`availability_change_not_authorised`), or `Backend` with no actor; `Database` otherwise |
| `*_append_only`, `*_no_truncate` on both history tables | `protect_audit_history()` | UPDATE, DELETE and TRUNCATE always raise `audit_history_is_append_only` |

`session_actor_user_id()` reads `smartnutrition.actor_user_id` (malformed values read as NULL). The API sets it, together with `smartnutrition.actor_role`, with `set_config(..., true)`, so the values last only for the transaction (`Clinics/ClinicActorSession.cs`). Both always come from the signed-in caller, never from a request body.

**Design refinement (deviation from the design document).** The design proposed replacing `protect_appointment_status()` and `protect_dietitian_verification()`. Instead, **separate** triggers are added and both FR-068 and verification functions stay **unchanged**, so no FR-068 rule can drift.
- PostgreSQL fires BEFORE triggers in name order, so `appointments_clinic_ownership` runs before `appointments_protect_status`.
- The protected membership check is likewise a separate trigger beside `dietitians_protect_verification`.

### RLS and grants

- `appointments_read`: the clinic-manager branch now requires `"ClinicID" IS NOT NULL` and that the manager manages **that** clinic. The old branch through the dietitian's *current* clinic is removed. The user, dietitian and admin branches are unchanged.
- `payments_access`: the payer, admin and `Payments.ClinicID` (clinic-level records) branches are unchanged. A clinic manager can also read an `AppointmentDeposit` whose appointment's stored `ClinicID` is their clinic. Existing deposits keep `Payments.ClinicID` NULL; nothing is populated.
- Both history tables have RLS enabled with **no policies**. Every privilege is revoked from PUBLIC, `anon`, `authenticated`, `service_role`, `smartnutrition_api` and `smartnutrition_trusted`, and **nothing is granted** (D14): no application code reads these tables. RLS is not relied on: `service_role` and `smartnutrition_trusted` bypass RLS, so their table privileges are revoked too. Only the owner reads the histories. The triggers write with owner rights, and the script and the migration verify that each history table is owned by the owner of the SECURITY DEFINER function that writes it, without FORCE ROW LEVEL SECURITY.
- EXECUTE on all six FR-073 functions is revoked from PUBLIC and from every one of those roles, `service_role` and `smartnutrition_trusted` included. **Nothing is granted.** PostgreSQL checks EXECUTE on a trigger function only when the trigger is created, and `session_actor_user_id()` is called only from the SECURITY DEFINER functions.
- `availability_clinic_manage` is unchanged. The API manages clinic availability through the trusted backend. Its "FR-074" label in the proposed base script was corrected to FR-073.
- `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` keeps its pre-FR-073 base definitions, with notes pointing to the FR-073 script, as for FR-068 and FR-069.

### Script pre- and postconditions

Everything runs in one transaction; any failed check rolls everything back. Nothing is repaired.

**Before any change:**
- No session of `smartnutrition_trusted` or `smartnutrition_api` is connected (the API and the hold sweeper are stopped).
- All locks are taken (see **Locking strategy**).
- btree_gist and pgcrypto are installed.
- The FR-068 column and the `appointments_protect_status` trigger exist, and `is_trusted_backend()` and `auth.uid()` exist.
- No Open window is inverted, and no two Open windows of one dietitian overlap (read-only check 2026-12-15: 21 windows, 0 overlapping pairs).
- On the first application:
  - **exactly 29 appointments**;
  - no `ClinicID` column, no history tables and no exclusion constraint (a partial state aborts);
  - the live `appointments_read` and `payments_access` are **exactly** the pre-FR-073 definitions (see **Policy guards**).

**After the change:**
- Fingerprints (D2). Each table's fingerprint is `md5(string_agg(to_jsonb(row)::text, ',' ORDER BY primary key))`, computed under the locks before any change and recomputed at the end.
  - The whole row is included, so every live column counts, and NULL stays a JSON `null`. The order is deterministic: Appointments by AppointmentID, ClientAssignments by (DietitianID, UserID).
  - Appointments: the same count, and the same fingerprint of the whole row with only the keys `ClinicID` and `ClinicAttribution` removed, both before and after.
  - Payments: whole-row fingerprint identical, and the number with a `ClinicID` unchanged.
  - Dietitians, Clinics, Users, ClientAssignments and DietitianAvailability: whole-row fingerprints identical.
- First application: **29 appointments, all Unresolved with no clinic, 0 with a clinic**. Baseline rows equal the number of dietitians with a clinic (1 on the isolated project), and the availability history is empty.
- Triggers and functions:
  - all ten triggers are attached to the right table, call the right function (`tgfoid`) and are enabled;
  - all five trigger functions keep SECURITY DEFINER and the fixed search_path;
  - both policies match the FR-073 definitions exactly;
  - the history tables have RLS on and no policies.
- Privileges (D5), as PostgreSQL resolves them:
  - for every existing role among anon, authenticated, service_role, smartnutrition_api and smartnutrition_trusted, `has_table_privilege` is false for all seven table privileges on both histories, with no exception (D14);
  - each history table is owned by the owner of its writing trigger function and does not force RLS (D14);
  - no PUBLIC entry is left in any FR-073 function's ACL (`aclexplode` over the ACL, or the built-in default if none);
  - `has_function_privilege(..., 'EXECUTE')` is false for every one of those roles.

Re-running the script after success changes nothing. Baseline rows are inserted only for dietitians without any history.

## Rollback (`Scripts/RollbackAppointmentClinicOwnership.sql`)

The rollback runs in one transaction, with the same `lock_timeout`, the same API check and the same lock order as the apply script. Clinics and Users are locked ACCESS EXCLUSIVE here, because they lose referencing foreign keys.
- It refuses unless the live policies are exactly the FR-073 definitions, or the base ones if the FR-073 columns are already gone. It never overwrites a policy it does not recognise.
- It restores `appointments_read` and `payments_access` from the same base text as the apply script and `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`. A test checks that all three are identical.
- It drops the four triggers, the six functions, both history tables (with their append-only triggers), the exclusion constraint, the index, the constraints and both columns.
- It verifies:
  - whole-row JSON fingerprints of appointments (minus the two FR-073 keys), payments, dietitians, clinics, users, assignments and availability are unchanged;
  - both policies match the base definitions exactly;
  - the FR-068 trigger is still present.

**The rollback permanently discards ownership and provenance recorded after apply:**
- every appointment's recorded clinic and attribution, including bookings attributed to a clinic after FR-073 (this cannot be reconstructed later, because dietitians may have changed clinic);
- the whole membership history, Baseline rows included;
- the whole availability audit.

While any of this exists, including any Baseline membership row (D13), the rollback refuses to run unless the operator first sets `SET smartnutrition.confirm_fr073_rollback = 'discard-recorded-ownership';` in the same session. After a rollback, clinic managers again read appointments through the dietitian's current clinic, which brings back the pre-FR-073 leak.

The EF `Down()` performs no DDL. It refuses while any FR-073 object exists and points to the rollback script. After that script has run, it does nothing and only lets EF remove its history row.

## API

| Endpoint | Purpose |
|---|---|
| `GET api/clinic-admin/clinics/{clinicId}/appointments?scope=upcoming\|past&dietitianId=&cursor=` | Read-only page of 50. Upcoming: start ≥ now, soonest first. Past: most recent first. Cursor = rows already shown (multiple of 50, ≤ 10,000). Rows: appointmentId, startsAt, endsAt, mode, status, isPast, clientName ("Deleted account" after FR-004), dietitianId, dietitianName, dietitianInClinic. Plus `dietitians` filter options (current first, then former). No write endpoint exists on this route. |
| `GET …/availability?dietitianId=` | The clinic's current dietitians (name, visit modes) and their windows that have not ended (max 300), with `hasBlockingAppointment`, `canEdit` and `canRemove` |
| `POST …/availability` | `{ dietitianId, startsAt, endsAt, mode }` |
| `PUT …/availability/{id}` | `{ startsAt, endsAt, mode, expected: { startsAt, endsAt, mode, status } }` |
| `POST …/availability/{id}/remove` | `{ expected }`; soft removal (Status Removed) |

**Access** is the same pattern as FR-071 and FR-072:
- 401 when not signed in; 403 for User, Dietitian and Admin (stored role).
- 404 for another clinic, an unknown window, or a window or dietitian outside the clinic, without saying why.
- 400 ValidationProblem; 409 for an overlap, a blocking appointment, an already removed window, or a changed window (expected values differ).
- 503 + Retry-After when the trusted connection is missing. Responses are `no-store`.

The FR-062 messages are unchanged and shared (`Professional/AvailabilityRules.cs`).

**Concurrency.** The dietitian's own flow (FR-062), the clinic flow, and booking and rescheduling (FR-063/FR-065) all take `pg_advisory_xact_lock(hashtextextended('smartnutrition.availability:' || dietitianId, 0))`.
- Edit and remove also lock the window row `FOR UPDATE` before reading it.
- Rescheduling re-checks, under the lock, that the chosen window is still Open and unchanged.
- An exclusion-constraint violation maps to 409 "That availability overlaps another open slot."
- The roles' EXECUTE privilege on both functions was confirmed read-only on the isolated project (2026-12-15).
- The clinic flow also locks the dietitian row (D6); see **Locking strategy** below.

## Review corrections (2026-12-15, D1–D11)

The independent review of the first implementation found eleven defects. All were corrected in code, the migration and the scripts. Nothing was applied to any database.

| # | Finding | Correction (files) |
|---|---|---|
| D1 | A JWT client could insert an appointment with `RescheduledFromAppointmentID` naming another user's or another clinic's appointment and inherit its clinic | Replacement authorization in `assign_appointment_clinic()` (trusted backend, transaction-local marker, original exists and is Rescheduled, same user and dietitian, not already replaced); the link is immutable. `Professional/AppointmentRescheduleSession.cs` sets the marker; `RescheduleAsync` is its only caller (`Professional/AppointmentBookingService.cs`). `Scripts/ApplyAppointmentClinicOwnership.sql` |
| D2 | Fingerprints used text concatenation of chosen columns (NULLs collapsed, columns missed) | Whole-row `to_jsonb` fingerprints ordered by primary key, stripping only the two FR-073 keys, in both scripts |
| D3 | No lock timeout, no table locks, and no rule that the API is stopped | `SET LOCAL lock_timeout = '10s'`, a refusal while an API login is connected, and explicit locks in one order before the fingerprints, in both scripts |
| D4 | Policies were replaced without checking what was live, and the rollback restored blindly | Exact comparison through PostgreSQL's deparser against scratch copies; apply refuses unless base (first run) or FR-073 (re-run); rollback refuses unless FR-073 |
| D5 | `service_role` kept table rights; function EXECUTE was not reviewed for every role | Revokes from PUBLIC and all client and API roles, including `service_role`, on both tables and all six functions; no grants (the trusted SELECT was later removed by D14); effective-privilege postconditions |
| D6 | A dietitian removed from the clinic during a clinic availability change produced a 500 | `ClinicDietitianAsync` locks the dietitian row FOR SHARE after the advisory lock and before the membership read; the audit trigger's `availability_change_not_authorised` maps to 404 (`Clinics/ClinicAvailabilityService.cs`, `Professional/AvailabilityRules.cs`) |
| D7 | A dietitian row could be inserted straight into a clinic | See **D7: creating a dietitian profile** |
| D8 | `dotnet ef database update` would create the columns and tables without the triggers, policies and grants | The migration performs no DDL: `Up()` verifies and fails closed; `Down()` refuses (`Migrations/20261215122420_AddAppointmentClinicOwnership.cs`) |
| D9 | Constraint existence checks matched by name only | Every `conname` check also matches `conrelid` (scripts and migration) |
| D10 | The model snapshot carried unrelated reordering | Unrelated hunks restored to HEAD; the snapshot diff is FR-073 only (`Migrations/ApplicationDbContextModelSnapshot.cs`) |
| D11 | The tracked replacement kept the caller's ownership values after insert | `RescheduleAsync` reloads the replacement after the insert, as `CreateAsync` already did |

### Trigger ordering and replacement authorization (D1)

- `appointments_clinic_ownership` sorts before `appointments_protect_status`, so PostgreSQL fires it first. The FR-068 status rules then see the final ownership values.
- The reschedule flow, inside one trusted transaction:
  1. moves the original from Booked to Rescheduled;
  2. calls `AppointmentRescheduleSession.DeclareAsync`, which runs `set_config('smartnutrition.reschedule_original_id', <original>, true)`;
  3. inserts the replacement;
  4. reloads it, so the tracked entity holds the trigger's values (D11).
- The marker is transaction-local: it ends with the commit or rollback and can never be seen by another request.
- A JWT session fails the `is_trusted_backend()` check before the marker is even read, so a client can never create a replacement.
- Another user's appointment is refused twice: by the API (the lookup filters by the caller), and by the trigger (UserID must match).
- A window of another dietitian, possibly in another clinic, is refused twice: by the API (the window must belong to the original's dietitian), and by the trigger (DietitianID must match). So a replacement can never carry one clinic's ownership to another dietitian.

### Policy guards (D4)

`pg_temp.fr073_policy_matches(policy, version)` takes the expected USING text from one temp table, which both scripts fill with identical text. It creates a scratch policy `fr073_expected_<name>` from that text on the same table, compares the following with the live policy, and drops the scratch policy at once:
- command;
- the permissive flag;
- roles;
- `pg_get_expr(polqual)`;
- `pg_get_expr(polwithcheck)`.

The comparison is exact, with no LIKE patterns. The migration's `Up()` does the same comparison with the same text.

### Locking strategy (D3, D6)

**Scripts.** Both scripts do the following, in this order:
1. `BEGIN`, then `SET LOCAL lock_timeout = '10s'`.
2. A refusal if any other session of `smartnutrition_trusted` or `smartnutrition_api` is connected.
3. The locks:
   - `Appointments`, `DietitianAvailability`, `Payments` and `Dietitians` ACCESS EXCLUSIVE;
   - `Clinics` and `Users` SHARE ROW EXCLUSIVE (ACCESS EXCLUSIVE in the rollback);
   - `ClientAssignments` SHARE;
   - the history tables ACCESS EXCLUSIVE if they exist.
4. The fingerprints.

A lock that is not free within 10 seconds fails the script and changes nothing. With the API stopped there is no other lock holder, so the fixed order cannot deadlock against the application.

**Application.** Every path takes its locks in the same order:
1. The per-dietitian advisory lock.
2. The dietitian row FOR SHARE. The clinic availability flow takes it in `ClinicDietitianAsync`; booking takes it in the ownership trigger.
3. The window row FOR UPDATE.

FR-072 add and remove lock only the dietitian row (FOR UPDATE) and take no advisory lock, so no cycle exists. If a dietitian leaves the clinic just before the row lock, the membership read sees it and the API answers 404. If the audit trigger still refuses, the API answers 404 too, never 500.

### D7: creating a dietitian profile

| Session | Insert with `ClinicID` NULL | Insert with a `ClinicID` |
|---|---|---|
| Signed-in (JWT) user | allowed | allowed, with `ClinicID` forced to NULL |
| Trusted backend, table owner or any other non-JWT session | allowed | **refused**: `clinic_assignment_requires_existing_dietitian` |

The only way to associate a dietitian with a clinic is to update an existing dietitian through the FR-072 flow, which requires a validated clinic administrator of the clinic or clinics involved. There is no seeding or onboarding bypass. Demo or test dietitians are created without a clinic and then added through FR-072. The membership history trigger now fires on UPDATE only.

### EF migration safety (D8)

- **`Up()` performs no DDL.** It runs one `DO` block that collects every missing or incorrect object:
  - both columns with their type, nullability and default;
  - the 11 constraints, each on its own table, and the index;
  - both history tables, with RLS on and no policies;
  - the 8 FR-073 triggers on the right tables, calling the right functions, enabled;
  - the 5 SECURITY DEFINER functions with the fixed search_path, and `session_actor_user_id()`;
  - effective table and function privileges for every client and API role;
  - both policies, compared exactly.

  If anything is missing it raises `fr073 migration refused: run Scripts/ApplyAppointmentClinicOwnership.sql first; missing or incorrect: …`, and EF records nothing.
- An ordinary `dotnet ef database update` therefore **cannot** apply FR-073, partially or at all. It succeeds only after the companion script has run correctly, and then it only records the migration.
- **`Down()` performs no DDL.** It refuses while any FR-073 object exists.
- `DatabaseMigrationRunner.TargetMigration` stays pinned at `20261114105432_AddMealCatalogSeed`.

## Second review (2026-12-15, D12–D14)

### D12: account deletion and the history foreign keys

New references and their owners:

| Column | References | Written for |
|---|---|---|
| `DietitianClinicChanges.DietitianID` | Dietitians | every dietitian with a clinic (Baseline) or a membership change |
| `DietitianClinicChanges.ChangedByUserID` | Users | the ClinicAdmin who added or removed a dietitian |
| `DietitianAvailabilityChanges.DietitianID` | Dietitians | every dietitian whose window changed |
| `DietitianAvailabilityChanges.ActorUserID` | Users | the signed-in Dietitian, ClinicAdmin or Admin, or the declared clinic administrator |

All are ON DELETE RESTRICT. The shape and actor checks require the actor for ClinicAdmin rows and for Dietitian, ClinicAdmin and Admin actors, so SET NULL is not possible without weakening the audit.

Current deletion behaviour:
- FR-004 (`Deletion/DeletionService.cs`, `RequireUserAsync`): only a stored role of `User` may request, cancel or view deletion. Dietitian, ClinicAdmin and Admin get `NotRegularUser` (403, `Controllers/AccountDeletionController.cs`). This rule predates FR-073.
- Processing (`Deletion/PostgresDeletionStepExecutor.cs`, `RequireNoBlockingReferenceAsync`) stops with `blocking_retention_reference` while the account manages a clinic or still has a `Dietitians` row (`DeletionSql.BlockingReferenceCounts`).
- No other deletion, deactivation or anonymisation workflow exists for dietitians, clinic administrators or administrators. Removing a dietitian from a clinic (FR-072) only clears `ClinicID`, so the `Dietitians` row remains.
- A stored role changes only through the trusted backend (`protect_user_role`). No application code changes a role.

So, today:
- a dietitian with a Baseline row, a former dietitian, a clinic administrator who changed membership, and a dietitian or administrator with availability audit rows all could not delete their account before FR-073 either. The new references change none of these outcomes;
- a regular user's deletion is unaffected: regular users are never written to either history (the triggers record only Dietitian, ClinicAdmin or Admin actors, and only dietitians as subjects);
- appointment anonymisation (`UPDATE "Appointments" SET "UserID" = NULL`) and deletion of held appointments are compatible. The ownership trigger blocks only changes to ClinicID, ClinicAttribution and the reschedule link. An anonymised appointment cannot be rescheduled, because the trigger requires a user on the original.

**Remaining edge (operator action only).** If an operator changes a ClinicAdmin, Dietitian or Admin account to `User` through the trusted backend, and that user later requests deletion, the final `DELETE FROM "Users"` would fail on the RESTRICT foreign key. The failure would show as a database error rather than the clean `blocking_retention_reference` code. The request would stay Failed and be retried, with no data lost.

**Fix (approved and implemented 2026-12-15):**
- `Deletion/DeletionSql.cs`: `BlockingReferenceCounts` gains two counts, after the existing eight:
  - `SELECT COUNT(*) FROM public."DietitianClinicChanges" WHERE "ChangedByUserID" = @userId`;
  - `SELECT COUNT(*) FROM public."DietitianAvailabilityChanges" WHERE "ActorUserID" = @userId`.
- `Deletion/DeletionInventory.cs`: a new **Professional audit** entry (Retain, `BlocksDeletion: true`). The record gained an optional `BlocksDeletion` flag; every other entry keeps the default `false`.
- `Deletion/AccountCleanup.cs`: the in-memory account model used by the lifecycle tests gains `ProfessionalAudit`. It counts as a blocking reference and is never changed.

How deletion now behaves:
- A user recorded as an audit actor stops at the end of the RetainedRecords step with the existing `blocking_retention_reference`. Auth and the `Users` row are never touched, so the foreign key is never hit.
- The existing queue re-evaluates Failed requests on later runs, as for every blocking reason. Each run stops at the same check with the same code, and nothing further is deleted.
- Audit rows are never anonymised, updated or deleted. Foreign keys and the audit-retention rules are unchanged.
- As before FR-073, and for every blocking reason, the PersonalData and Storage steps run before the RetainedRecords check.

**Deployment:** the counts read the FR-073 tables, so this API build must not run against a database without the FR-073 schema. That is already required: deploy only after `Scripts/ApplyAppointmentClinicOwnership.sql`. The counts run on the owner connection (`ApplicationDbContext`, `DefaultConnection`), not the trusted login, so they need no grant (D14).

### D13: rollback confirmation for Baseline rows

The rollback now counts **every** `DietitianClinicChanges` row, Baseline included, towards the confirmation requirement. It refuses unless `SET smartnutrition.confirm_fr073_rollback = 'discard-recorded-ownership'` has been set whenever any of the following exists:
- an appointment with an attribution other than Unresolved;
- any membership row;
- any availability row.

These are all the categories the rollback discards. Immediately after a first application, the Baseline rows alone are enough to require the confirmation.

### D14: trusted-backend access to the histories

- `smartnutrition_trusted` is defined as `NOINHERIT LOGIN BYPASSRLS` (`Scripts/ProposedSupabaseAuthRlsAndStorage.sql`; `Docs/implementation/remaining-work.md`). Its live attributes were not re-read, because no database connection was allowed.
- No application code reads either history table.
- The SELECT grant was therefore unnecessary and has been removed. No role has any privilege on either table, and the privilege checks in the script and the migration now treat any privilege as a violation.
- RLS with no policies admits only the table owner or a BYPASSRLS role. The script and the migration therefore also verify that each history table is owned by the owner of its SECURITY DEFINER writer, and that RLS is not forced. Without that, the audit inserts themselves would be refused.
- If a reporting feature later needs to read the histories, it needs its own grant and review.

### Reschedule marker (verified in code)

- `RescheduleAsync` opens one trusted scope (`_trusted.BeginAsync`, which runs `BeginTransactionAsync` and `UseTransaction`). In that same scope and transaction it:
  1. moves the original to Rescheduled;
  2. declares the marker;
  3. inserts the replacement;
  4. transfers the deposit;
  5. confirms the replacement and commits.
- `set_config(..., true)` is transaction-local. It ends at commit or rollback, so it cannot reach another transaction or a later user of the pooled connection.
- A marker cannot be reused within its own transaction either: a second replacement for the same original is refused (`appointment_reschedule_already_replaced`), and any other original fails the comparison.

## Deployment sequence

Every step needs separate explicit approval. Use only the isolated project `oyfkgluxjnflnppkijyb`; the shared and production projects are out of scope.

**Apply:**
1. Stop the API, including the hold sweeper. The scripts refuse while an API login is connected.
2. As the table owner (postgres), run `Scripts/ApplyAppointmentClinicOwnership.sql`. It is one transaction and fails closed.
3. Optionally, run `dotnet ef database update 20261215122420_AddAppointmentClinicOwnership`. It only verifies the schema and records the migration.
4. Run the rolled-back trigger verification (below).
5. Deploy and start the FR-073 API build.

**Rollback:**
1. Stop the API and the hold sweeper.
2. If recorded ownership or history exists, `SET smartnutrition.confirm_fr073_rollback = 'discard-recorded-ownership';`.
3. Run `Scripts/RollbackAppointmentClinicOwnership.sql`.
4. If the migration was recorded, remove its EF history row through `Down()`, which is now a no-op.
5. Deploy the pre-FR-073 API build.

## FR-070 and FR-071 changes (part of FR-073)

- `Payments/PaymentHistoryService.Visible`, clinic administrator branch: `Payments.ClinicID` in the manager's clinics, **or** an appointment deposit whose appointment's stored `ClinicID` is in them. The `Dietitians.ClinicID` path is removed. Payer and dietitian access are unchanged.
- `Clinics/ClinicManagementService`:
  - The upcoming count is `Appointments.ClinicID = clinic AND Booked AND StartsAt ≥ now`. On the isolated demo clinic this is expected to go **from 8 to 0**, because all 29 appointments are Unresolved.
  - Clients come from appointments stored for the clinic, plus active assignments of current clinic dietitians, flagged `hasCurrentAssignment` / `assignedDietitianNames`.
- The app wording changed in three places:
  - Payments: "Deposits for appointments booked with your clinic."
  - Clients: "People who booked with your clinic, or are currently assigned to one of its dietitians."
  - FR-072 removal confirmation: appointments booked with the clinic stay with it, marked as a former dietitian.

FR-070 and FR-071 stay **CV**. Their condition was met on 2026-12-15: after the schema was applied to the isolated project, their regression and iPhone checks passed (user-confirmed). The final read-only database check also showed the clinic manager sees only clinic-owned appointments and deposits. Dated notes are in their documents.

## App (Expo)

- The **Appointments & availability** tile is enabled and opens `/clinic/appointments`. The Profile **Clinic tools** section gains "Clinic appointments" and "Clinic availability".
- `/clinic/appointments` (read-only):
  - the neutral notice; Upcoming and Past tabs; a dietitian filter that marks former dietitians "(former)";
  - each row shows the time range, client name, dietitian ("(former dietitian)" when they have left), mode and status;
  - loading, empty, error with Try again, and Show more (next page);
  - a "Manage availability" link.
- `/clinic/availability`:
  - a dietitian filter and Add availability;
  - each window shows time range, dietitian, mode and status, with Edit and Remove only when allowed;
  - removal needs confirmation, and the list reloads after success or a conflict.
- `/clinic/availability-edit`: the dietitian, the FR-062 date and time controls (same helpers), and the visit types that dietitian offers. An edit sends the window exactly as loaded.
- The neutral notice also appears on the clinic clients screen and on the clinic administrator's Payments list.

## Tests (2026-12-15)

**New backend tests**, all in-memory or file-based (no database contacted):
- `ClinicOwnershipSchemaTests` (35), rewritten for the corrections (D13 and D14 tests added in the second review):
  - Migration and model:
    - migration order and pinned target; the snapshot matches the model; model columns and checks;
    - D8: `Up()` has no DDL, fails closed and checks every object, privilege and policy; its policy text equals the apply script's;
    - D8: `Down()` refuses and drops nothing.
  - Apply script:
    - one transaction; checks first; expects 29; never backfills;
    - D3: lock_timeout, the API check and the lock order before the fingerprints, in both scripts;
    - D2: JSON fingerprints in both scripts;
    - D9: every constraint lookup matches `conrelid`;
    - D1: replacement authorization order and checks; immutability for every login; the marker set only by `RescheduleAsync`, before the insert, with the reload;
    - D7: insert rules; UPDATE-only history trigger;
    - D5: table and function revokes including `service_role`, the single grant and the privilege postconditions;
    - D4: the exact matcher; base before any change; FR-073 before a re-run.
  - Rollback and base script:
    - the same definitions in the apply, rollback, base and migration;
    - rollback confirmation and policy verification.
  - Application code:
    - D6: row-lock order and the 404 mapping;
    - actor declaration; locks; registrations.
- `ClinicAppointmentsTests` (13 with theory cases):
  - stored ownership only (Unresolved, other-clinic and Independent excluded); former dietitian marked; upcoming and past order;
  - no contact, price, deposit or payment data; dietitian filter; pages of 50 with cursor; invalid scope and cursor;
  - roles, other clinics, outage; endpoint 401/403/404/400/200; no write methods.
- `ClinicAvailabilityTests` (14 with theory cases):
  - current dietitians only; create; FR-062 messages; overlap and touching;
  - independent and other-clinic dietitians refused; expected-value conflict; blocking appointment; soft removal once;
  - roles; endpoint 200/400/404/409; FR-062 message texts unchanged.
- `AppointmentBookingServiceTests.Fr073` (8):
  - a clinic booking is Booking; an independent booking is Independent; an idempotent replay keeps ownership;
  - a replacement keeps the original clinic after the dietitian moves; a replacement of an Unresolved appointment stays Unresolved;
  - a removed window is refused;
  - D1: another user cannot reschedule (404, no replacement, the original unchanged);
  - D1: another clinic's dietitian's window cannot carry the original's clinic (refused, no replacement, the original still Booked with its clinic).
- `ClinicAvailabilityTests`, for D6 (6 more, theory cases included):
  - an audit-trigger refusal during create, edit or remove maps to 404, never 500, and nothing changes;
  - any other database refusal is not mistaken for it;
  - `IsChangeNotAuthorised` matches only P0001 with `availability_change_not_authorised`.
- `PaymentHistoryFr073Tests` (2): deposits follow the stored clinic (current and former dietitian visible; Unresolved, Independent and other-clinic hidden; payer and dietitian unchanged); clinic-level payments still visible.

**Updated backend tests:**
- Migration-order assertions in `PaymentRecordLossTests`, `PaymentAttemptsSchemaTests` and `PaymentConfirmationEmailSchemaTests`.
- The "no clinic migration" assertions in `ClinicManagementTests` and `ClinicDietitianTests`.
- `ClinicManagementTests`, whose test world now records ownership. It adds an Unresolved booking that is no longer counted and a former dietitian's booking that still is: upcoming 2 → 3, by design.
- `PaymentHistoryTests`, whose test world records ownership.

**Frontend** (`src/lib/clinicAdminUi.test.js`):
- 5 new tests: appointment picking and rows; page merge and empty states; availability rows and expected values; API client; screens.
- 3 updated tests: the FR-073 tile is now available; client relationship line; removal wording.

**Results after the second review (D12, D13, D14):** backend **1,505 / 1,505**, including `DeletionProfessionalAuditTests` (6, theory cases included) (filter `FullyQualifiedName!~FoodPhotoConfirmConcurrencyPostgres`, as before) and frontend **637 / 637**, run 2026-12-15.
- Before the corrections, the result was 1,475 / 1,475.
- No frontend file changed in the correction round, so the earlier Android, iOS and Web exports (exit 0) still apply.

**Final results after the checkpoint 3 fixes (2026-12-15):** backend **1,513 / 1,513** (same filter) and frontend **637 / 637**. Build: 0 warnings, 0 errors. The 8 new backend tests are:
- `AppointmentBookingServiceTests.ListBatching` (5): each user and dietitian list item equals the single-appointment response (dietitian with and without the trusted login), and the query count is constant for 3 and 30 appointments.
- `AppointmentBookingServiceTests.RescheduleSlots` (3): the original's time and type is not offered, other times and the other type are, and new bookings are unchanged.

The database rules (triggers, RLS, the exclusion constraint, the advisory lock and the audit rows) were then tested against the isolated database. See **Deployment and verification record**.

## Verification plan (each step needs separate approval)

1. **Apply** `Scripts/ApplyAppointmentClinicOwnership.sql` to the isolated project `oyfkgluxjnflnppkijyb` only (approval checkpoint 1).
2. **Rolled-back trigger verification** (approval checkpoint 2). In one transaction ending in ROLLBACK, check:
   - a booking is stamped Booking or Independent;
   - a client-supplied clinic is ignored;
   - ownership updates and changes to the reschedule link are refused for every login;
   - a replacement inherits ownership, including Unresolved;
   - a JWT replacement insert is refused, a trusted one without the marker or with another original's marker is refused, and a cross-user or cross-dietitian original is refused;
   - a JWT dietitian insert with a clinic gets NULL, and a trusted or owner insert with a clinic is refused;
   - a JWT dietitian and a clinic manager cannot change `ClinicID`;
   - the trusted backend without an actor, with a non-admin actor, or with only one of the two clinics is refused;
   - add and remove write history;
   - history UPDATE, DELETE and TRUNCATE are refused;
   - availability changes are audited for both flows, and a forged actor is refused;
   - an overlapping Open window is refused;
   - RLS: clinic A cannot read clinic B's or Unresolved appointments or deposits.
3. **Integration and iPhone checks** (approval checkpoint 3 for test data). Approved strategy:
   - use the existing demo accounts, accepting permanent test records;
   - use a dedicated synthetic test dietitian for the former-dietitian case, and keep it with its append-only history;
   - delete no payment or audit record.

   Checks:
   - dashboard upcoming count 8 → 0;
   - the notice on appointments, clients and payments;
   - a new booking appears for the clinic;
   - the former-dietitian booking stays visible and marked;
   - availability create, edit and remove from the clinic, and a blocked edit;
   - the dietitian's own availability screen unchanged;
   - FR-063/FR-065/FR-068 booking, deposit and reschedule regression;
   - FR-070 payments per role; FR-071 dashboard and clients; FR-072 add and remove.

## Deployment and verification record (2026-12-15)

Every step had its own explicit approval. Only the isolated project `oyfkgluxjnflnppkijyb` was used. The shared project and production were never connected to.

### Checkpoint 1: apply

- **Preflight:** the Apply script SHA-256 was `0de73b01c93383bfa0090707476aa9fb7f16e6bf2897e02eded60724ddfb91e3` (1,054 lines), checked twice. The target project and the owner login were confirmed, the API was stopped, and no API session existed.
- **Run:** `Scripts/ApplyAppointmentClinicOwnership.sql` ran with error-stop and committed.
  - It installed 4 policy definitions and recorded 1 Baseline membership row (the demo dietitian in the demo clinic).
  - Its own check reported 29 appointments and 28 payments unchanged.
- **Not run:**
  - `dotnet ef database update`: the FR-073 migration is **not recorded** in `__EFMigrationsHistory` (checked again at the end), and the pinned `DatabaseMigrationRunner.TargetMigration` is unchanged.
  - The Rollback script (SHA-256 `a513031f…`, 310 lines).

### Checkpoint 2: rolled-back database verification: 168 / 168 PASS

- **Method:** three sessions, each one transaction ending in `ROLLBACK`.
  - Owner login with simulated JWT claims and RLS as `authenticated`: 96 / 96.
  - Trusted login: 55 / 55.
  - API login: 17 / 17.
- **Coverage:** the full list in **Verification plan** step 2.
- **After the run:** no setting, transaction or temporary table remained, and the data fingerprints were identical before and after.
- **Gaps carried into checkpoint 3:**
  - membership history content (only counted);
  - trusted availability audit rows (only counted);
  - positive clinic payment visibility;
  - the Admin actor.

### Checkpoint 3: isolated API, test data, iPhone checks

**Environment:**
- The API ran in `Fr060Isolated`, bound to `127.0.0.1:5227`, behind the LAN proxy on 5228, with Expo/Metro on 8081 and Expo Go on an iPhone.
- `.env`, appsettings and User Secrets were unchanged (hash-checked).
- Outbound email was off for the run: empty `PaymentConfirmationEmail` and `Deletion:CompletionEmail` SMTP settings on the command line. No mail connection was observed.
- Simulated Card, Whish and OMT were switched on with command-line settings (`Payments:Methods:*=Simulated`) rather than a file change. Before that, the app used the FR-063 isolated test deposit, which is why two IsolatedTest deposits exist.
- The hold sweeper ran with the API. It had no expired hold to release.

**Test data (kept permanently, as approved):**
- **Synthetic dietitian "FR073 Test Dietitian":**
  - Account: `fr073.test.dietitian@example.com`, ID `daff2149-1a1b-45ea-89b9-472ba0957788`.
  - The project owner created the Auth user in the Dashboard. One `Users` row and one `Dietitians` row (Verified, no clinic, 40.00 USD, online) were seeded on the trusted login.
  - Clinic membership was set only through the Clinic Admin app.
- Appointments, availability and payments were created through the app by the demo accounts.
- No legacy appointment was backfilled, and no history or payment record was deleted.

**Fixes made during checkpoint 3 (each approved; both are earlier FR-063/FR-065 behaviour, not FR-073 rules):**

1. **Appointment lists timed out.**
   - **Cause:** `ListMineAsync` and `ListForDietitianAsync` made about 4–6 queries per appointment, one after another. The demo Regular User has 25 appointments, which took 37–61 s at 0.3–0.6 s database round-trip latency, beyond the app's 25 s timeout.
   - **Fix:** both lists now load each lookup once for the whole list (7 queries for 3 or 30 appointments), in the same user transaction and under the same RLS.
   - **Unchanged:** the responses. The dietitian's deposit outcome keeps its existing read-only trusted lookup, now one query per list. The app timeout was not changed.
2. **Rescheduling offered the appointment's own time.**
   - **Cause:** `ListBookableAsync` offered the original's own window and type, which `RescheduleAsync` then refused with "Choose a different time or appointment type."
   - **Fix:** the list no longer offers that combination. The same window with the other appointment type is still offered.
   - **Unchanged:** `RescheduleAsync`.

**iPhone verification:** passed (user-confirmed 2026-12-15) for the Clinic Admin, Regular User and Dietitian accounts:
- the clinic dashboard;
- the clinic appointments list and clinic ownership;
- client visibility;
- availability create, edit and remove, including validation and overlaps;
- dietitian membership add and remove;
- the former dietitian's booking shown and marked;
- payment visibility;
- booking, simulated Card payment and reschedule;
- Regular User and Dietitian regression.

One correction to the original checklist: the former dietitian's Cancelled booking starts on 17 Dec 2026. Tabs are split by start time, not status, so it appears under **Upcoming**, marked "(former dietitian)". **Past** was correctly empty, because every appointment that has already started is an Unresolved legacy appointment.

### Final read-only database verification (2026-12-15, read-only transactions, ROLLBACK)

| Check | Result | Evidence |
|---|---|---|
| Reschedule keeps ownership | PASS | Original `ed53fc10-596c-b1d6-078b-8385bc239823` is Rescheduled. Replacement `c1c961c5-e438-f3ca-86c7-99b7bbb1015c` is Booked on the 28 Dec 04:00–05:00 UTC window `1f82a1a6…`, with the same user and dietitian. Clinic `4c5619f1…`/`Booking`, 55.00 USD and deposit 27.50 are kept. Exactly 1 replacement. |
| No second charge | PASS | The one deposit `d6266c7c-cf33-462c-a86b-5d38b2225b41` (IsolatedTest, Card, Succeeded, 27.50 USD) moved to the replacement. No appointment has two Succeeded deposits. |
| Simulated Card payment | PASS | `e222d4ca-1140-439b-ae44-2c9a66a53309`: Simulated Card, Succeeded, 27.50 USD = the appointment's required deposit. Verified, with a provider reference; the payer is the client. Appointment `340e1e90…` is Booked. |
| Payment records | PASS | 3 payments were created on 2026-12-15 (2 IsolatedTest, 1 Simulated), 31 in total. The 28 earlier payments have fingerprint `0b6255db…`, identical to checkpoint 2. |
| Former dietitian's appointment | PASS | `e75fa568-0c33-1bb1-8bb8-0e0013fea9e7`: Cancelled, still clinic `4c5619f1…`/`Booking`. Deposit `51075854-01bb-48f0-b411-299854f44787` (IsolatedTest, Card, Succeeded, 20.00 USD) is still linked and visible to the clinic through the appointment's stored clinic. The synthetic dietitian has no clinic. |
| Membership history | PASS | Baseline `bf0e8224…`, unchanged (`87b424c8…`). Add `b4786351…` at 18:32:55 UTC and remove `dacb2ec5…` at 19:52:59 UTC, both `ClinicAdmin`, actor FR060 Demo Clinic Manager. |
| Availability audit | PASS | 8 rows. ClinicAdmin (Demo Clinic Manager): Created, Edited, Created, Removed. Dietitian (demo dietitian): Edited, Created, Edited, Created (the 28 Dec window). Each actor type matches the actor's role. The 28 Dec window is Open and now occupied by the replacement. The 20 untouched original windows plus the edited window's previous values reproduce the checkpoint 2 fingerprint `a5193ba0…`, so no change went unaudited. |
| Legacy appointments | PASS | 29 Unresolved with NULL `ClinicID`, fingerprint `1e68aa73…`, identical to checkpoint 2. The clinic manager sees none of them, through RLS (simulated as `authenticated`) or through the clinic endpoints. |
| Clinic view through RLS | PASS | The manager sees 4 appointments (all `Booking`) and 3 payments (all on clinic-owned appointments). |
| Other data | PASS | Clinics (`ad8ecb8d…`) and client assignments (`3c4215a9…`) are unchanged. The 10 FR-073 triggers, including the append-only and no-truncate guards, are present and enabled. |
| RLS policies, structure and behaviour | PASS | `appointments_read` and `payments_access` use the stored `ClinicID`, confirmed by the manager view above. |
| RLS policies, byte-for-byte identity with the applied text | **NOT VERIFIED** | No snapshot of the applied policy text was stored, so a byte comparison is not possible. No DDL ran after the apply. |
| Platform Admin actor | **NOT TESTED** | No platform Admin account exists in the isolated project, and none was created. |

## Limitations

- The 29 pre-FR-073 appointments are Unresolved and belong to no clinic (`ClinicID` NULL), so no clinic sees them, their deposits or their clients. This is a deliberate, approved decision: their original clinic cannot be established. No ownership was guessed or backfilled. The final verification confirmed all 29 are unchanged.
- The in-person address shown to clients and dietitians (FR-063 `MapAppointmentAsync`, and the batched list mapping added in checkpoint 3) still comes from the dietitian's **current** clinic, not the stored one. Changing what clients see was outside the approved scope.
- Baseline rows record memberships observed at apply time, not joining dates.
- The clinic's own data (appointments, deposits) is read through the trusted login with filters in every query, as in FR-070 to FR-072. The updated RLS policies protect direct client access.
- Appointment pages use an offset cursor: an appointment added or removed between two page loads can shift one row between pages (no row is shown twice; the app merges by ID).
- The audit trigger refuses a signed-in change by any role other than Dietitian, ClinicAdmin or Admin. Today only dietitians, through RLS, can write their own windows.
- Applying or rolling back requires stopping the API and the hold sweeper (a short outage). The scripts refuse otherwise and fail within 10 seconds if a lock is held.
- `smartnutrition_trusted` (the API's trusted login) can still create appointments, but a replacement only within the reschedule transaction that declares its original. A compromised trusted login is outside this protection, as it is for FR-068 and FR-072.
- Policy guards compare against the exact text recorded on 2026-12-15. Any manual change to those two policies since then makes both scripts refuse until it is reviewed.
- The privilege postconditions cover the five known client and API roles. A role created later would need its own review.
- D12: account deletion for dietitians, clinic administrators and administrators remains unavailable, as before FR-073. An account recorded as an audit actor cannot be deleted. It stops cleanly with `blocking_retention_reference` and stays Failed, and the existing queue re-checks it on later runs. Resolving that needs an operator and a separate decision.
- The trusted login's BYPASSRLS attribute is taken from the role definition and documentation. It has not been re-read live, and FR-073 no longer depends on it for the histories.
- **Applied to the isolated project only.** The shared and production projects are not applied. They need their own approval and the same deployment sequence. The FR-073 EF migration is not recorded, and the pinned `TargetMigration` is unchanged, as for FR-068 to FR-070.
- **RLS policy byte-identity: NOT VERIFIED.** The structure and behaviour of the stored-ownership policies were verified. A byte-for-byte comparison with the text installed by the Apply script is not possible, because no snapshot of the applied policy was stored. This is not a failed test.
- **Platform Admin actor: NOT TESTED.** No platform Admin account exists in the isolated project, and none was created. The Admin paths (audit actor type `Admin`, Admin RLS branches) are covered only by script-text and in-memory tests. This is not a failed test.
- **Backend availability actor:** not exercised live. No app flow writes availability on the trusted login without declaring a clinic administrator. The `Backend` rows were counted in the rolled-back checkpoint 2 run, but their contents were not read back there.
- **Past tab with a former dietitian:** the only former-dietitian appointment starts on 17 Dec 2026, so the Past tab has not yet shown a former dietitian's appointment on the phone. Its Upcoming display and marking were verified.
- The simulated payment methods were switched on for checkpoint 3 with command-line settings only. No settings file enables them, so a normal start of the isolated API offers the FR-063 test deposit again.
