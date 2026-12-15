# FR-071 Clinic Management

**Status (2026-12-15): CV — Complete and Verified** for the approved isolated university-project prototype scope. The clinic administrator dashboard, clinic information view and edit, clinic clients list, role routing and backend ownership checks are implemented, covered by automated tests (backend 1,395 / 1,395, frontend 625 / 625; Android, iOS and Web exports succeeded) and verified on an iPhone (all checks below passed, user-confirmed, with database evidence for the edit and its restoration). FR-072–FR-075 are separate requirements and are not covered by this status.

## Requirement (SRS v0.2)

- **User level:** the clinic administrator shall be able to manage the clinic.
- **System level:** the system shall allow a clinic administrator to manage clinic information, dietitians, appointments, availability, clients, statistics, reports, and clinic financial information.
- **Primary user:** Clinic Administrator. **Priority:** Must.
- **Acceptance:** the clinic administrator can perform the permitted management operations and view clinic-level information.
- **UC-08 Manage Clinic:** log in, manage clinic information, add/remove dietitians, manage availability and appointments, view statistics and financial information.

FR-071 is the umbrella. Its detailed parts have their own requirements, which are implemented separately in SRS order:

| Part | Requirement | In this build |
|---|---|---|
| Clinic information | FR-071 | **Implemented:** view and edit name and address |
| Dashboard and navigation | FR-071 | **Implemented** |
| Clients | FR-071 (no later FR covers it) | **Implemented:** read-only list |
| Clinic financial records | FR-070 / FR-074 | Clinic payments (FR-070) linked from the dashboard; totals by period under FR-074 |
| Dietitians (add/remove) | FR-072 | Entry point at FR-071 time; **implemented under FR-072** (CV 2026-12-15) |
| Appointments and availability | FR-073 | Entry point at FR-071 time; **implemented under FR-073** (CV 2026-12-15) |
| Statistics, reports, finances | FR-074 | Entry point at FR-071 time; **implemented under FR-074** (CV 2026-12-16; tile now titled "Statistics & finances") |
| Platform fee | FR-075 | Entry point only, labelled "planned under FR-075" |

Entry points for later requirements are visible but cannot be opened, and say which requirement delivers them. No placeholder screen or invented value is shown. (As of 2026-12-16, the FR-072, FR-073 and FR-074 tiles open their screens; FR-075 remains a labelled entry point.)

## Design

- **No schema change.** Uses the existing `Clinics` table (`ClinicID`, `ClinicName` ≤ 160, `Address` text, `ManagerUserID`), `Dietitians.ClinicID`, `Appointments`, `ClientAssignments` and `Users`. No migration and no SQL script; the pinned `DatabaseMigrationRunner.TargetMigration` is unchanged.
- **Who is a clinic administrator:** stored role `Users.Role = 'ClinicAdmin'` (read from the database, never from the token or the app).
- **Which clinic:** a clinic is managed by the account named in `Clinics.ManagerUserID`. An administrator may manage none, one, or several clinics.
- **Database access:** the trusted login (`ITrustedDatabase`), as FR-069/FR-070, with the role and ownership filters in every statement.

## Access (enforced in the backend)

| Caller | List clinics | Dashboard / clients | Edit |
|---|---|---|---|
| ClinicAdmin, own clinic | 200 | 200 | 200 |
| ClinicAdmin, another clinic or unknown ID | own list only | **404** (same as not existing) | **404**, nothing changed |
| ClinicAdmin with no clinic | 200, empty list | 404 | 404 |
| User, Dietitian, Admin | **403** | **403** | **403** |
| A clinic's `ManagerUserID` whose stored role is not ClinicAdmin | 403 | 403 | 403 |
| Not signed in | 401 | 401 | 401 |
| Trusted connection not configured | 503 + Retry-After | 503 | 503 |

- Role and ownership are checked **before** validation, so a caller learns nothing about other clinics from error messages.
- The edit changes only the name and address. The manager, the clinic ID and the dietitians are never changed here.
- FR-070 payment access is unchanged (clinic administrators still see only their clinic's deposits).

## API (`Controllers/ClinicManagementController.cs`, `Clinics/ClinicManagementService.cs`)

All under `api/clinic-admin/clinics`, `[Authorize]`, responses `no-store`.

| Method | Path | Result |
|---|---|---|
| GET | `/` | `{ clinics: [{ clinicId, name, address }] }`, ordered by name |
| GET | `/{clinicId}` | `{ clinic, overview: { dietitianCount, verifiedDietitianCount, upcomingBookedAppointmentCount, asOf } }` |
| GET | `/{clinicId}/clients` | `{ clinicId, items: [{ clientId, name, dietitianNames, appointmentCount, upcomingBookedAppointmentCount, nextAppointmentAt, lastAppointmentAt }], truncated }` (≤ 200) |
| PUT | `/{clinicId}` | body `{ name, address }` → the saved `{ clinicId, name, address }`; 400 with `errors.name` / `errors.address` |

**Validation (server, mirrored in the app):** name trimmed, required, 2–160 characters, no control characters; address optional, trimmed (blank → none), ≤ 300 characters, no control characters.

**Overview counts** are computed from stored rows when requested: dietitians whose `ClinicID` is the clinic (and how many are Verified), and Booked appointments with them that start from now on. They are not statistics in the FR-074 sense (no history, totals, revenue or reports).

**Clients** are accounts with an appointment, or an active assignment, with one of the clinic's dietitians. Only names, the dietitians' names and appointment counts/dates are returned: no email, profile, assessment or health data. Appointments of deleted (anonymised) accounts are not listed.

## App (Expo)

- `src/app/home.js`: Regular User → Today (unchanged); Dietitian → dietitian hub (unchanged); otherwise the app asks `GET /api/clinic-admin/clinics`, and a clinic administrator gets `ClinicAdminHome`. **The Regular User Today screen is never shown to this role** (the "Account data is for user accounts." error found during FR-070 is gone).
- `src/components/ClinicAdminHome.js`: greeting; clinic card (name, address, "Edit clinic information"); two overview tiles from the server; clinic switcher when the account manages several clinics; entry tiles (Clients, Payments; FR-072–FR-075 labelled); Profile. States: loading, error with "Try again", no clinic linked (with Payments and Profile still available).
- `src/app/clinic/edit.js`: clinic information form (save enabled only when something changed; field errors from the app and the server).
- `src/app/clinic/clients.js`: read-only client list with loading, error, empty and no-clinic states.
- `src/app/profile/index.js`: clinic administrator account view (name, email, role, clinic) with Clinic dashboard, Clinic information, Clinic clients and Payments links, instead of the Regular User error.
- `src/api/clinicAdmin.js`, `src/lib/clinicAdminUi.js`: API client and pure helpers. The edit is never retried automatically.

## Tests (2026-12-15)

- `SmartNutrition.Tests/ClinicManagementTests.cs` (31): own clinic only; no clinic → empty list; two clinics; dashboard counts (only this clinic, only upcoming Booked; zeros for a clinic without dietitians); other/unknown clinic → NotFound; User, Dietitian, Admin, unknown account and a manager whose role is User → Forbidden for list, dashboard, clients and edit, with nothing changed; trusted connection missing → Unavailable; edit trims and saves name and address only, blank address → none, other clinic untouched; invalid values (7 cases) → field errors and nothing changed; invalid values on another clinic still → NotFound; boundary lengths accepted; clients (appointment or active assignment; other clinic's clients and contact details never included; no dietitians → none); HTTP 401/403/404/400/200/503 with Retry-After and no-store; FR-070 payments still 200 for clinic administrators; Program registration; no new migration.
- `src/lib/clinicAdminUi.test.js` (14): payload parsing, overview rows, hub states, clinic choice, form validation and change detection, client rows, section availability and labels, account-kind order, Home and Profile routing (clinic branch after the dietitian check and before any Today code; Regular User and Dietitian paths unchanged), dashboard states, API client (no user id, no retry on edit), screen session gates.
- `src/lib/paymentHistoryUi.test.js`: the Profile Payments-link count changed from 3 to 4 (the new clinic administrator view).
- Full suites: backend **1,395 / 1,395**, frontend **625 / 625**. API and test builds 0 warnings, 0 errors. Android, iOS and Web exports succeeded and contain the FR-071 screens.

## Manual verification (iPhone, 2026-12-15, user-confirmed)

Isolated environment (`Fr060Isolated`, project `oyfkgluxjnflnppkijyb`), Expo Go on an iPhone. API, proxy and Expo/Metro were started for this test and stopped afterwards; `.env` and `appsettings.Fr060Isolated.json` unchanged (SHA-256 `cba0fa14…`, `c2d47cfe…`). Test accounts: "FR060 Demo Clinic Manager" (manages "FR060 Demo Wellness Clinic"), "FR060 Demo Verified Dietitian", "FR060 Demo Regular User".

"User-confirmed" means the result was reported from the phone; database and log evidence is listed where it exists.

| # | Check | Result | Evidence |
|---|---|---|---|
| 1 | Clinic Manager signs in → clinic dashboard with the clinic card and two overview counts; no Today screen and no "Account data is for user accounts." | **Pass** (user-confirmed) | Database at the time: 1 dietitian in the clinic, 8 upcoming Booked appointments |
| 2 | FR-072–FR-075 tiles show "planned under FR-07x" and do not open | **Pass** (user-confirmed) | — |
| 3a | A one-character clinic name is refused | **Pass** (user-confirmed) | Refused in the app; no request reached the API |
| 3b | " (test)" appended and saved; success message and new name on the dashboard | **Pass** (user-confirmed) | Proxy log: `PUT /api/clinic-admin/clinics/{id}` → 200 |
| 3c | Original name restored in the app | **Pass** (user-confirmed, database) | Second PUT → 200. Read-only check 10:18:18 UTC: name `FR060 Demo Wellness Clinic`, address `100 Example Street, Demo City`, manager unchanged; clinic fingerprint `c8b86c50…` identical to the baseline taken at 10:01:53 UTC. The fallback restore script was not needed |
| 4 | Clients list: names, appointment counts and next/last dates; no email, health or profile data | **Pass** (user-confirmed) | — |
| 5 | Payments (FR-070) still works and shows only this clinic's records | **Pass** (user-confirmed) | — |
| 6 | Clinic administrator Profile view with dashboard, clinic information, clients and Payments links | **Pass** (user-confirmed) | — |
| 7a | Dietitian Home and Profile unchanged | **Pass** (user-confirmed) | — |
| 7b | Regular User Home and Profile unchanged | **Pass** (user-confirmed) | — |

Other records unchanged (read-only, before and after): 1 dietitian linked to a clinic, 29 appointments, 3 client assignments, 28 payments, 5 users. No record was created or deleted.

## Dependencies and remaining gaps

- **FR-077 (System Administration):** not needed for FR-071's operations. Creating clinics, choosing a clinic's manager and giving an account the ClinicAdmin role remain database-seeded until FR-077; FR-071 does not create clinics or change managers. This is a genuine dependency for onboarding new clinics, not for managing an existing one.
- **Tab bar:** the shared bottom tab bar still shows Nutrition, Body scan and Compare (and the Ask AI shortcut) to clinic administrators, as it already does to dietitians; those screens answer with their user-only messages. A role-aware tab bar would change the dietitian experience too, so it is left for a separate decision.
- **Sign-in methods:** the clinic administrator Profile shows account details but not the Google-linking section the user and dietitian views have.
- **Reports:** grouped with FR-074 (statistics, reports and finances).
- Row-level security for ordinary-user reads is not used; access goes through the trusted login with filters in every query (the same documented limitation as FR-069/FR-070).

## FR-073 change to the dashboard and clients (2026-12-15, applied to the isolated project and verified)

FR-073 fixes a verified cross-clinic leak. The upcoming count and the clients list found appointments through the dietitian's **current** clinic. In code (`ClinicManagementService`):
- The **upcoming count** is the number of Booked appointments from now on whose **stored** `Appointments.ClinicID` is this clinic. On the isolated demo clinic it is expected to go **from 8 to 0**, because all 29 existing appointments are Unresolved (booked before ownership was recorded).
- **Clients** are people with an appointment stored for this clinic, including appointments with a former dietitian. Active assignments with dietitians currently in the clinic stay visible, flagged as a current relationship: `hasCurrentAssignment` and `assignedDietitianNames` in the API, and "Current client of …" in the app.
- The clients screen shows the notice "Appointments booked before clinic records began are not shown here."
- The dashboard's FR-073 tile is now enabled.

**Status:** FR-071 stays **CV**. The condition is met: on 2026-12-15 `Scripts/ApplyAppointmentClinicOwnership.sql` was applied to the isolated project `oyfkgluxjnflnppkijyb` only, and the FR-071 regression and iPhone checks passed (user-confirmed).
- The dashboard's upcoming count and the clients list now follow the stored appointment ownership.
- The 29 Unresolved appointments are not counted. At the final read-only check, the clinic owned 4 appointments; the 29 legacy appointments were unchanged and invisible to the clinic.

The shared and production projects do not have the script. See [`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md).
