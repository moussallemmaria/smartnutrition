# FR-072 Dietitian Management Within Clinic

**Status:** CV (Complete and Verified) for the approved isolated university-project prototype scope, 2026-12-15. All 10 iPhone and database checks passed: the iPhone checks were user-confirmed, the database checks and the final restoration database-confirmed.  
**Date:** 2026-12-15  
**Depends on:** FR-071 Clinic Management (CV), FR-060 dietitian directory, FR-067 dietitian profile and clinic link.

## Requirement

A clinic administrator can see the dietitians associated with their clinic, add an existing dietitian account to it and remove a dietitian from it.

## Design

- The association is the existing nullable `Dietitians.ClinicID` (FK to `Clinics`). **No schema change and no migration.** `DatabaseMigrationRunner.TargetMigration` is unchanged.
- Add sets `ClinicID` to the clinic; remove sets it to `NULL`. Nothing else is written: no account is created, and no appointment, availability window, client assignment, payment or user row is created, cancelled, moved or deleted.
- All work runs in `Clinics/ClinicDietitianService.cs` through the trusted backend connection (`ITrustedDatabase`), with the caller's role and clinic ownership checked first in every call (the FR-071 helpers `IsClinicAdminAsync` and `Owned`).
- Concurrency: on PostgreSQL the dietitian row is locked (`SELECT … FOR UPDATE`) before the state is checked and changed, so two administrators adding the same dietitian, or an add and a remove, run one after the other and the second sees the stored clinic.

### Who can be added

The candidates are the accounts the FR-060 directory already treats as bookable independents: a `Users` row with role `Dietitian`, a `Dietitians` row with `VerificationStatus = Verified`, and `ClinicID IS NULL`. The administrator picks one of the existing accounts; nothing is created. A search by name (2–80 characters, case-insensitive) narrows the list, which is capped at 20.

### Removal and upcoming appointments

No existing business rule says what should happen to a dietitian's upcoming appointments when they leave a clinic. Removal does have effects that are derived at read time from the current `ClinicID`:

- the in-person address of the dietitian's appointments (`AppointmentBookingService`, from the dietitian's current clinic);
- the clinic administrator's view of the dietitian's payments (FR-070 `PaymentHistoryService`), clients and overview counts (FR-071);
- the clinic shown in the directory and availability (FR-060, FR-064).

**Business-rule decisions (recorded 2026-12-15):**

1. **Removal stays blocked while the dietitian has upcoming appointments.** Upcoming means status `Booked`, or `PendingDeposit`, with a start time that has not passed. The server answers 409 with the count, and the app explains that those appointments stay booked and are not moved or cancelled. There is no automatic cancellation, refund or reassignment. The administrator can remove the dietitian once those appointments have taken place or been cancelled through the existing appointment flows. *Implemented and verified on the iPhone (check 2).* **Narrowed 2026-12-19 by BR-105 (FR-076):** an independent appointment (`ClinicID` NULL, attribution `Independent`) no longer blocks removal or counts in the roster's upcoming appointments; clinic-attributed and `Unresolved` appointments still block.

2. **Historical clinic records should stay available to the original clinic, read-only, after a dietitian is removed.** *Kept as a documented requirement for later work (FR-073/FR-074). Not implemented under FR-072, because it needs an approved schema change.* Today the history stays in the database, but the clinic's views find it through the dietitian's **current** `ClinicID`, so a removal hides it from the clinic:

   | Clinic view | How it finds records today | Effect of removal today |
   |---|---|---|
   | FR-070 payments (`PaymentHistoryService`) | `Payments.ClinicID` in the clinic **or** the appointment dietitian's current clinic. Nothing writes `Payments.ClinicID` today, so deposits rely on the second rule | The dietitian's past deposits disappear from the clinic's payment list |
   | FR-071 clients list and overview counts (`ClinicManagementService`) | Appointments and assignments of the clinic's current dietitians | Their clients and appointments disappear from the clinic's lists and counts |
   | In-person appointment address (`AppointmentBookingService`) | The dietitian's current clinic address | Not reachable while removal is blocked by rule 1 |
   | FR-073 clinic appointments (not built) | — | Would have the same issue unless designed with a stored clinic |

   **Schema implications** (all need approval; none applied):
   - **`Appointments.ClinicID`** (new nullable column with an FK to `Clinics`, `ON DELETE RESTRICT`, and an index): set from the dietitian's clinic when an appointment is booked or rescheduled, and backfilled once for existing rows from the dietitian's current clinic (today only the demo clinic). The clinic views (clients, counts, and later FR-073) would then use `Appointments.ClinicID` instead of the current roster for history. Optionally, also store the clinic address at booking so a later address change does not alter past in-person appointments.
   - **`Payments.ClinicID`**: the column already exists. Setting it when a deposit is created (code change), plus a one-off backfill from the appointment, would make FR-070 clinic visibility follow the original clinic with no schema change.
   - **`ClientAssignments`**: no clinic column. Assignment-only clients (with no appointment) would leave the clinic's list after removal unless a `ClinicID` column is added there too. This could be a smaller follow-up.
   - **Row-level security:** the `appointments_*` and `payments_*` policies would need a clinic-manager read path based on the stored clinic. The app reads these through the trusted backend, so the API views can change first.
   - **Read-only:** none of the clinic endpoints edit appointments or payments. Keeping the history visible needs only read paths, no new write path.
   - **Process:** this needs a migration under a later, approved change, and an update to the pinned `DatabaseMigrationRunner.TargetMigration`. It would naturally go with FR-073, which needs clinic appointment history anyway.

**Further decision still open:** if removal with upcoming appointments is ever allowed, what happens to those appointments (kept as they are, cancelled with refunds, or reassigned)?

## API

`Controllers/ClinicDietitiansController.cs`, route `api/clinic-admin/clinics/{clinicId}/dietitians`, `[Authorize]`, `Cache-Control: no-store`.

| Method and path | Result |
|---|---|
| `GET /` | Roster: `dietitianId, name, specialization, verificationStatus, languages, offersOnline, offersInPerson, upcomingAppointmentCount` (no email or contact details) |
| `GET /candidates?query=` | Up to 20 eligible dietitians plus `hasMore`; 400 for a search shorter than 2 or longer than 80 characters |
| `POST /` `{ "dietitianId": "…" }` | 200 with the updated roster; 409 already in this clinic; 404 unknown, unverified, not a Dietitian account, or in another clinic (one message for all); 400 missing id |
| `DELETE /{dietitianId}` | 200 with the updated roster; 409 upcoming appointments (with the count); 404 not in this clinic or unknown |

| Caller | Result |
|---|---|
| Not signed in | 401 |
| Regular User, Dietitian, platform Admin, unknown account | 403 on every endpoint |
| Clinic administrator of another clinic | 404 (the clinic is not theirs) |
| Clinic administrator with no clinic | 404 |
| Trusted connection not configured or database unavailable | 503 with `Retry-After: 5` |

## App

- Clinic dashboard (FR-071): the **Dietitians** tile is now available and opens `/clinic/dietitians` for the selected clinic. The dashboard reloads on focus, so its dietitian count is up to date after returning.
- `src/app/clinic/dietitians.js`: loading, error with **Try again**, no-clinic and empty states; roster cards; **Remove** opens a confirmation panel. When upcoming appointments exist the panel explains why removal is not possible and shows no remove button; otherwise **Yes, remove from clinic** or **Keep dietitian**. **Add a dietitian** opens the candidate list with name search and **Add** per candidate. After an add or remove the roster comes from the server's response. Buttons are disabled while a change is in progress, and changes are never retried automatically.
- Profile (clinic administrator): Clinic tools now include **Clinic dietitians**.
- `src/api/clinicAdmin.js`: `listClinicDietitians`, `searchDietitianCandidates`, `addClinicDietitian`, `removeClinicDietitian`; no user id is ever sent.
- `src/lib/clinicAdminUi.js`: parsing, row text, removal confirmation text and search validation.

## Tests (run 2026-12-15)

- `SmartNutrition.Tests/ClinicDietitianTests.cs`: 26 tests covering:
  - the roster shows professional details only;
  - candidate eligibility and search, including search-length validation;
  - add updates the roster and the dashboard count;
  - a duplicate add is a conflict;
  - six kinds of ineligible or unknown dietitian get the same answer;
  - a missing id is invalid;
  - removal keeps the account, profile, appointments, payment and assignment;
  - removal is blocked by an upcoming appointment, which stays PendingDeposit;
  - removal is allowed once the appointment has started;
  - a removed dietitian can be added again;
  - another clinic's dietitian or an unknown dietitian cannot be removed;
  - User, Dietitian, Admin and unknown accounts get 403 on all four operations;
  - another administrator and an administrator with no clinic get 404, including cross-clinic add and remove;
  - 503 without the trusted connection;
  - an HTTP test for 401/403/404/400/409/200, no-store, and FR-071 and FR-070 regression;
  - a source check: service registered, no `AllowAnonymous`, no migration, no row deletion.
- `src/lib/clinicAdminUi.test.js`: 7 new tests for parsing, row text, the removal confirmation, search validation, the API client (no user id, no retry) and the screen (session gate, states, single remove action inside the confirmation). The FR-071 section test now expects Dietitians to be available.
- Full suites: backend **1,421 / 1,421** (excluding the existing `FoodPhotoConfirmConcurrencyPostgres` integration filter), frontend **632 / 632**. API and test projects build with 0 warnings and 0 errors.
- Exports: Android, iOS and Web succeed, and the FR-072 screen text is present in each bundle.

## Manual verification (iPhone and database) — passed 2026-12-15

**Setup:**
- Isolated environment `Fr060Isolated`, project `oyfkgluxjnflnppkijyb`, Expo Go on an iPhone, signed in as "FR060 Demo Clinic Manager".
- The API (5227), LAN proxy (5228) and Expo/Metro (8081) were started for this test with approval and stopped afterwards; the ports were confirmed free.
- `.env` and `appsettings.Fr060Isolated.json` were unchanged (hash checked).
- A temporary Verified test dietitian with no clinic was created with approval for the add and remove checks, then removed (see the test data plan below).

| # | Check | Result | Evidence |
|---|---|---|---|
| 1 | Clinic roster | **Pass** (user-confirmed) | Dashboard count 1; roster shows the demo dietitian, Verified, with upcoming appointments; no contact details |
| 2 | Removal blocked by upcoming appointments | **Pass** (user-confirmed) | Blocked panel with the count, no remove button; no DELETE request was sent for the demo dietitian (proxy log) |
| 3 | Search validation | **Pass** (user-confirmed) | Searching "a" shows the 2–80 character message |
| 4 | Successful add | **Pass** (user-confirmed) | "FR072" search → Add → success; roster 2; dashboard count 2; proxy: one `POST …/dietitians` → 200 |
| 5 | Duplicate prevention | **Pass** (user-confirmed) | The added dietitian is no longer a candidate (the server's 409 for a duplicate is covered by automated tests) |
| 6 | Cancelled removal | **Pass** (user-confirmed) | Remove → Keep dietitian: nothing changes |
| 7 | Confirmed removal | **Pass** (user-confirmed) | Remove → Yes, remove from clinic: success; roster 1; dashboard count 1; proxy: one `DELETE …/dietitians/<test id>` → 200 |
| 8 | Roster and dashboard count updated | **Pass** (user-confirmed) | Counts 1 → 2 → 1 |
| 9 | Account and history preserved | **Pass** (database-confirmed, read-only) | Test Auth user, `Users` row (Dietitian) and `Dietitians` row (Verified) still present with no clinic and no price. Of the 37 tables that reference users or dietitians, none had a row for the test account. Demo dietitian still in the demo clinic. Users, Dietitians, Appointments (29), Payments (28), ClientAssignments (3), Clinics and Auth users (6) matched the baseline, leaving out only the test records |
| 10 | FR-071 and FR-070 regression | **Pass** (user-confirmed) | Dashboard and dietitian count; clinic information; clinic clients; payments, payment details and receipt |

## Test data plan (approved and executed 2026-12-15)

**Why it's needed:**
- A successful add and remove can only be tested on the phone with a Verified dietitian who belongs to no clinic.
- The isolated project (`oyfkgluxjnflnppkijyb`) has none.
- Its only dietitian has upcoming appointments, so it can't be used for a remove.

**Findings (read-only inspection, 2026-12-15):**
- `FK_Users_auth_users_id` (`Users.UserID` → `auth.users.id`, `ON DELETE RESTRICT`) is applied and validated. A test dietitian therefore needs a Supabase Auth user.
- There are no triggers on `auth.users`, so an Auth user never creates a `Users` row by itself.
- `protect_user_role` and `protect_dietitian_verification` allow `Role = Dietitian` and `VerificationStatus = Verified` only from the trusted backend login. The rows must therefore be written with the trusted connection; the `postgres` login would have the role forced to `User`.
- The trusted login cannot read the `auth` schema; the owner login is used only for read-only Auth checks.
- **Reuse:** no existing identity is suitable.
  - The 5 Auth users with a `Users` row are the demo clinic manager, demo dietitian, demo user and assignable client, all used by FR-060–FR-071 evidence, plus the owner's own account.
  - The one Auth user without a `Users` row is unconfirmed, has never signed in and is not on a reserved test domain, so it may belong to a real person.
- **Booking is impossible:** `AppointmentBookingService` refuses a dietitian without a consultation price, and the test dietitian would have no price and no availability. So no appointment, deposit or payment can be created for it.
- **Directory:** while it exists it is listed in the FR-060 directory as an independent dietitian named "FR072 Test Dietitian".

**Records created (and only these):**

| Where | Record | Values | Relationships |
|---|---|---|---|
| Supabase Auth | 1 user (+ 1 `auth.identities` row created by Supabase) | email `fr072.test.dietitian@example.com` (reserved domain, nothing is delivered), auto-confirmed, random password not kept | none in `public` |
| `public.Users` | 1 row | `UserID` = Auth id, `FullName` "FR072 Test Dietitian", same email, `Role` Dietitian | FK to `auth.users` |
| `public.Dietitians` | 1 row | same id, `VerificationStatus` Verified, `ClinicID` NULL, `Specialization` "FR-072 test account (temporary)", online only, no price | FK to `Users`; `ClinicID` changes only through the FR-072 add/remove under test |

There are no languages, availability windows, appointments, assignments, payments, profiles or sessions. The test dietitian never signs in.

**Setup** (script `fr072_test_dietitian.py`, kept outside the repository; each write step needs `--apply`):
1. `baseline`: read-only counts and fingerprints of users, dietitians, appointments, payments, assignments and clinics.
2. **Auth user, created by the project owner** in the Supabase Dashboard for project `oyfkgluxjnflnppkijyb`: Authentication → Users → Add user → Create new user, with the test email, a random password and *Auto Confirm User* ticked. No secret passes through the assistant.
3. `find-auth`: read-only lookup of that Auth user's id, by the test address only.
4. `seed --apply --id <id>`: one transaction on the trusted login. It refuses if a `Users` row already exists for the id or address, inserts the two rows, and requires each insert to affect exactly one row. The FK rejects an id with no Auth user.
5. `verify --id <id>`: shows the rows and confirms nothing references them.

**Cleanup:**
1. Make sure the test dietitian is not in a clinic (the phone sequence ends with a remove). The cleanup also works if it still is, because deleting its row removes the link.
2. `cleanup --apply --id <id>`: one transaction on the trusted login.
   - It first counts references to the id in every table with an FK to `Users` or `Dietitians`, read from the catalog. If anything references it, it aborts and deletes nothing.
   - It deletes the `Dietitians` row and then the `Users` row, each matched by id **and** the test name, address and specialization, and each required to match exactly one row.
   - The FKs are `RESTRICT`, so any unexpected reference also stops the delete.
3. The project owner deletes the Auth user in the Dashboard (Authentication → Users → the test address → Delete user). Its `auth.identities` and `auth.sessions` rows cascade.
4. `final-check --id <id>`: confirms no `public` or Auth row is left, and that every baseline count and fingerprint matches. The clinic fingerprint confirms the clinic is unchanged.

**Proposed iPhone sequence** (after setup; services started only with approval):

| # | Account | Step | Expected |
|---|---|---|---|
| 1 | Clinic admin | Dashboard → note the Dietitians count (1) → Dietitians tile | Roster: demo dietitian, Verified, N upcoming appointments |
| 2 | Clinic admin | Remove on the demo dietitian | Blocked panel with the count; no remove button; Close |
| 3 | Clinic admin | Add a dietitian → search "a" | Length message |
| 4 | Clinic admin | Search "FR072" → Add | Success message; roster shows 2; test dietitian "No upcoming appointments" |
| 5 | Clinic admin | Back to the dashboard | Dietitians count 2 |
| 6 | Clinic admin | Add a dietitian again | Test dietitian no longer listed (database also refuses a duplicate: automated test) |
| 7 | Clinic admin | Remove on the test dietitian → Keep dietitian | Nothing changes |
| 8 | Clinic admin | Remove → Yes, remove from clinic | Success; roster 1; dashboard count 1 |
| 9 | — | `verify` (read-only) | Test account still exists, `ClinicID` NULL; appointment and payment fingerprints match the baseline |
| 10 | Clinic admin | Clinic information, Clinic clients, Payments | FR-071 and FR-070 unchanged |

Then cleanup steps 2–4.

**Execution record (2026-12-15):**

1. **Baseline** (read-only):

   | Data | Count | Fingerprint |
   |---|---|---|
   | Users | 5 | `24e95a1f3d3a` |
   | Dietitians | 1 | `d25d77414ec2` |
   | Appointments | 29 | `81d086132634` |
   | Payments | 28 | `1143947b63ab` |
   | ClientAssignments | 3 | `38810eceb761` |
   | Clinics | 1 | `505c0a47fdb8` |
   | Auth users | 6 | `e48d1eb60219` |

   The test address was not present.
2. **Auth user:** created by the project owner in the Dashboard (auto-confirmed). The password was not shared or kept.
3. **`find-auth`:** exactly one Auth user for the test address, id `ea1317b3-7ade-49a6-8af6-1cbaf4813c7e`, confirmed, with one identity. The other 6 Auth users matched the baseline.
4. **`seed --apply`:** exactly one `Users` row and one `Dietitians` row inserted. Verified: no clinic, no price, no related records, and existing data matched the baseline.
5. **iPhone checks 1–8 and 10:** passed (user-confirmed). Check 9 (database, read-only): passed.
6. **`cleanup --apply`:** the reference guard found nothing; exactly one `Dietitians` row and one `Users` row deleted. The public tables matched the baseline exactly.
7. **Auth user:** deleted by the project owner in the Dashboard.
8. **`final-check`** (read-only): no public row and no Auth user or identity left for the test id or address. Every public count and fingerprint, and Auth users (6, `e48d1eb60219`), match the baseline. The clinic is unchanged ("FR060 Demo Wellness Clinic", "100 Example Street, Demo City", same manager; FR-071 clinic fingerprint `c8b86c5006f37c6e`).

The unconfirmed Auth user and all demo accounts and records were not touched.

## Gaps and limits

- Removal with upcoming appointments is blocked (decision 1).
- After removal, the clinic's FR-070 payments and FR-071 client views no longer include that dietitian's history. The data is kept, but the views follow the roster. Decision 2 proposes fixing this with a later approved schema change.
- There is no invitation or consent step for the dietitian; the requirement asks the administrator to add existing accounts, and the server limits this to verified dietitians in no clinic.
- The pre-existing broad RLS policy `dietitians_manage` (noted under FR-067) is unchanged; the app uses only the server endpoints.
- Not implemented here: FR-073 (clinic appointments), FR-074 (statistics), FR-075 (clinic fee), FR-077 (clinic seeding).

## FR-073 follow-up (2026-12-15, applied to the isolated project and verified)

Decision 2 is implemented under FR-073, without the backfill proposed above (approved FR-073 rule: no backfill or inference).
- `Appointments.ClinicID` is recorded by a database trigger at booking. The clinic views (appointments, clients, deposits) use it, so after a removal the original clinic keeps its appointments, marked as a former dietitian.
- `Dietitians.ClinicID` can now be changed only by the trusted backend for a validated clinic administrator managing the clinics involved. `ClinicDietitianService` declares the caller for the transaction (`ClinicActorSession`).
- Every add and remove is recorded in the append-only `DietitianClinicChanges`.
- The removal confirmation now says that appointments booked with the clinic stay with it.
- The 29 existing appointments stay Unresolved and belong to no clinic.

FR-072 behaviour (eligibility, the blocked-removal rule, messages) is unchanged. See [`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md).

**Verified 2026-12-15 (FR-073 checkpoint 3, isolated project only):**
- The clinic administrator added and removed the synthetic "FR073 Test Dietitian" in the app (iPhone, user-confirmed).
- The membership history recorded both changes with the clinic administrator as the actor, and the Baseline row was unchanged.
- The test dietitian's Cancelled appointment stayed with the clinic, marked as a former dietitian, with its deposit still visible to the clinic.
- The test dietitian now belongs to no clinic.
- Unlike the FR-072 temporary account, this synthetic account is **kept permanently**, as approved, because the append-only history references it.

FR-072 stays **CV**. The decision 2 limitation above is resolved by FR-073 for appointments booked after the schema was applied. The 29 earlier appointments stay Unresolved.
