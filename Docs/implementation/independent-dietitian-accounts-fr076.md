# FR-076 Independent Dietitian Accounts

**Status: CV** (complete and verified 2026-12-20: automated suites, database-login probes, HTTP role checks and the owner-confirmed iPhone scenario, steps 1–15, all pass on the isolated project). Updated 2026-12-20.

Authoritative SRS: v0.2 Merged (2026-12-12). (The outdated repository `.docx` numbers this requirement FR-077; IDs are not changed.)

- User level: an independent dietitian shall be able to operate without belonging to a clinic.
- System level: the system shall support independent dietitian accounts and clinic-affiliated dietitian accounts.
- Acceptance criterion: a dietitian can operate as an independent provider without being assigned to a clinic.
- Preserves BR-021 (independent or clinic member) and BR-022 (at most one clinic).

## What existed before

`Dietitians.ClinicID` was already optional. Booking, pricing, attribution (`ClinicAttribution = Independent`) and the clinic screens (FR-072 to FR-075) already handled dietitians without a clinic. Missing: any way to create a dietitian account (they were seeded with trusted SQL), a server-side Verified gate on availability and client management, the affiliation display, self-editing of professional details, and the "Independent" label in the directory.

## Business rules

| ID | Rule |
|---|---|
| BR-095 | "Register as a Dietitian" creates a new Supabase Auth sign-in (normal sign-up and e-mail confirmation) and one **Pending** application. The application grants no role, no verification and no access. |
| BR-096 | Dietitian accounts are separate. An identity that already has a SmartNutrition account (any role), or an e-mail used by one, cannot apply. An applicant identity can never create a Regular User profile (database trigger). |
| BR-097 | Provider tools (availability, client management) require a **Verified** dietitian; booking and the directory already show only Verified dietitians. FR-067 rule 7 is kept: a Pending dietitian may set a hidden price. |
| BR-098 | Only the stored System Administrator role (`Admin`) lists, approves or rejects applications. The database re-checks the declared administrator. |
| BR-099 | "Approve & Verify" creates, in one trusted transaction, the `Users` row (role `Dietitian`, same identity), the `Dietitians` row (`Verified`, `ClinicID = NULL`) and the languages, then records the decision with reviewer and time. |
| BR-100 | Rejection requires a reason (3 to 500 characters), shown to the applicant. No account or role is created. |
| BR-101 | A decision is made once: a decided application never changes; at most one Pending and one Approved application per identity; no duplicate `Dietitians` row. |
| BR-102 | Applications are permanent history (no delete or truncate, Auth accounts are never deleted). A rejected applicant may apply again. |
| BR-103 | A Verified dietitian may edit only specialization, languages and visit modes. Role, verification, clinic, decisions and history are never editable. No document uploads. |
| BR-104 | Clinic membership changes only through the Clinic Administrator (FR-072, trusted backend, `DietitianClinicChanges` audit). Removal makes the dietitian independent again. Independents pay no platform fee (FR-075 unchanged). |
| BR-105 | Only appointments that involve a clinic block leaving it. An upcoming (Booked, or PendingDeposit not yet started) appointment with `ClinicID = NULL` **and** `ClinicAttribution = Independent` neither blocks a Clinic Administrator from removing the dietitian nor counts in the clinic roster's upcoming appointments. Clinic-attributed, `Unresolved` and other-clinic appointments still block, as in FR-072. Adding or removing membership never changes an existing appointment's clinic, attribution, price or deposit (already enforced by the `appointments_clinic_ownership` trigger). Approved by the owner 2026-12-19; FR-077 rules start at BR-106. |

## Implementation

**Backend**
- `Professional/DietitianApplicationService.cs`: submit, own status, admin list (status filter, Pending count), approve, reject; trusted login, per-applicant advisory lock, row lock on decisions, database refusal codes mapped to precise 403/404/409 responses.
- `Professional/DietitianProfileService.cs`: own profile (`Independent dietitian` / `Member of {clinic}`), Verified-only update of the editable fields.
- Controllers: `DietitianApplicationController` (`GET/POST api/account/dietitian-application`), `AdminDietitianApplicationsController` (`GET api/admin/dietitian-applications`, `POST …/{id}/approve`, `POST …/{id}/reject`), `DietitianProfileController` (`GET/PUT api/account/dietitian-profile`). The user ID and e-mail come from the validated token only; bodies bind only professional details or the reason.
- Verified gate: `MealPlanOutcome.DietitianNotVerified` in `DietitianAvailabilityService` and `DietitianClientManagementService`, mapped to 403 with a clear message.
- `ProfileController`: an applicant identity trying to create a personal profile gets 403 (database code `dietitian_applicant_cannot_create_user_profile`).
- `Deletion/DeletionSql.cs`: the reviewing administrator is a blocking reference (14 checks).
- The `Dietitians` table has no description column, so the professional description stays on the application (seen by the reviewer).

**Database** (`Scripts/ApplyDietitianApplications.sql`, rollback `Scripts/RollbackDietitianApplications.sql`)
- Table `DietitianApplications`: FK applicant → `auth.users` (RESTRICT), reviewer → `Users` (RESTRICT); status, mode, review-shape and text checks; unique filtered indexes for one Pending and one Approved application per applicant.
- RLS on, no policies; only `smartnutrition_trusted` has SELECT, INSERT, UPDATE.
- `protect_dietitian_application` (SECURITY DEFINER, fixed search_path): trusted-only writes; inserts only Pending for identities without an account; only Pending → Approved or Rejected by a declared actor whose stored role is Admin; immutable details; Approved only when the Verified independent account exists; DELETE and TRUNCATE refused for every login.
- `protect_dietitian_applicant_user` on `Users` BEFORE INSERT: non-trusted inserts refused for applicant identities. Existing protections (`protect_user_role`, `protect_dietitian_verification`, `protect_dietitian_clinic`) are not changed.
- EF migration `20261216180351_AddDietitianApplications` performs no DDL: `Up()` verifies the script's schema and fails closed; `Down()` refuses while the objects exist. The pinned target `20261114105432_AddMealCatalogSeed` is unchanged.

**Frontend**
- `src/app/dietitian-application/register.js` ("Register as a Dietitian", linked from Sign up), `src/app/dietitian-application/index.js` (Pending Review / Approved / Rejected with reason, submit and resubmit), `src/app/admin/dietitian-applications.js` (Admin Home tile; list, filters, Approve & Verify, reject with reason, confirmations, loading/error/empty states), `src/app/dietitian-profile/index.js` (affiliation, status, editing).
- Home routes applicants (no profile, with an application or a saved draft) to their status screen; the dietitian hub and Profile link to the professional profile; the directory labels dietitians without a clinic "Independent".
- `src/lib/dietitianApplicationUi.js`, `src/lib/dietitianApplicationDraftStore.js` (professional details only, tied to the registered e-mail, cleared after sending), `src/api/dietitianApplications.js`, `src/components/ModeToggle.js`.

## Verification

| Check | Result |
|---|---|
| Backend suite (`FoodPhotoConfirmConcurrencyPostgres` excluded as before) | **1,697 / 1,697** pass, 0 warnings (2026-12-19, after BR-105; 1,689 before it) |
| FR-076 backend tests (`DietitianApplicationTests`, `DietitianApplicationSchemaTests`) | pass: lifecycle, validation, duplicates, every non-admin role refused, decisions final, rejection/reapply, profile affiliation and editing limits, Verified gate, schema/script/migration consistency |
| Frontend suite | **680 / 680** pass (2026-12-19, after the Maria UI merge at `6593ac5`; 16 FR-076 tests) |
| iOS export (`expo export --platform ios`) | bundles (2,117 modules, after the Maria UI merge) |
| Apply script rehearsal on the isolated project `oyfkgluxjnflnppkijyb` (owner login, one transaction, **rolled back**) | installed and verified twice (idempotent); owner insert refused `dietitian_application_requires_trusted_backend`; truncate refused `dietitian_application_history_is_permanent`; rollback script removed every object; nothing persisted |
| Migration guard rehearsal (rolled back) | fails on missing schema; passes on installed schema |
| Isolated project after rehearsals | table absent; Users 7, Dietitians 2; migration history unchanged |

**Script hashes (SHA-256)**
- `Scripts/ApplyDietitianApplications.sql`: `342a32fda08b523ff2f0692384ec392f7224964d26b0f7688410c5caa4589986`
- `Scripts/RollbackDietitianApplications.sql`: `38734b9a633fd303ae8392fa3cbfe67fe7f689795706e80a70c585d504703249`

## Isolated-project application (2026-12-19, owner-approved)

- Pre-checks: SHA-256 recalculated and matched `342a32fd…a4589986`; runner target `oyfkgluxjnflnppkijyb` (owner login); API stopped (no listener, 0 sessions of either API login); table absent.
- Applied once with `psql -v ON_ERROR_STOP=1`: one transaction, built-in verification passed (`fr076: DietitianApplications and its protections are installed and verified`), `COMMIT`. The rollback script was not run.
- After all checks: 0 applications; Users 7, Dietitians 2, DietitianLanguages 2 (demo dietitian profile restored exactly); FR-075 price `501142e3…` 30.00 USD from 2027-01-01, `BillingStartMonth` 2026-12-01, 0 fees, 0 fee payments; migration history still `20261114105432_AddMealCatalogSeed`.

## Database security probes (real logins, every probe rolled back): 24 / 24 PASS

`smartnutrition_trusted`: Pending insert accepted with `SubmittedAt` set by the database; refused: insert for an identity with an account, insert as Approved, a second Pending application, a decision without a declared actor, by an actor whose stored role is not Admin, by a Clinic Admin actor, with a reviewer other than the actor, Approved without the account, a second decision after approval or rejection, rejection without a reason, changed applicant details, DELETE, TRUNCATE; accepted: full approval (account, then decision) and rejection with a reason. `smartnutrition_api` (with and without a JWT): no SELECT, INSERT or UPDATE on applications; a self-inserted `Users` row is forced to role User and a self-inserted `Dietitians` row to Pending (existing protections still hold).

Not probed with a rolled-back transaction: the refusal of a personal profile for an identity that *has* an application (`users_protect_dietitian_applicant`), because it needs a committed application and applications are permanent. Covered by the iPhone scenario (step 4).

## HTTP checks (loopback API, Fr060Isolated): 44 / 44 PASS

Unauthenticated → 401 on all seven endpoints. Regular User, Verified dietitian (clinic member), Clinic Administrator and the FR-061 demo account: own status correct (`RegularAccount` / `DietitianAccount`), submission 409, admin list/approve/reject 403; non-dietitians get 403 on the professional profile. A submission carrying `role`, `status`, `verificationStatus` or `clinicId` is still refused (fields not bound). Verified dietitian: profile 200 ("Member of FR060 Demo Wellness Clinic"); invalid update 400 with field errors; an update carrying `clinicId`, `verificationStatus` and `role` changes only the editable fields; restored afterwards; availability and clients 200; directory 200. Invalid input: malformed JSON 400, oversized body 413, non-GUID id 404, wrong methods 405 (a GET on a POST-only `{id}` route returns 404, the same as the FR-075 routes; nothing runs). System Administrator actions are not scripted (no admin credentials in `.env.fr060`); covered on the iPhone.

**Timings** (30 calls each):

| Endpoint | Median | p95 | Max | Over 2 s |
|---|---:|---:|---:|---:|
| Own application status | 1,114 ms | 1,211 ms | 1,551 ms | 0 |
| Professional profile (after query reduction) | 1,109 ms | 1,547 ms | 2,214 ms | 1 |
| Admin list (refusal path) | 754 ms | 1,735 ms | 1,775 ms | 0 |

The first profile run (6 sequential queries) measured median 1,889 ms, p95 2,658 ms, 6/20 over 2 s; the profile is now loaded in one query plus languages. Backend suite rerun after the change: 1,689 / 1,689.

## BR-105: independent appointments and clinic removal (2026-12-19, owner-approved)

Found while preparing iPhone step 14: the FR-072 removal guard counted **every** upcoming appointment of the dietitian, so the independent booking from step 10 would have blocked the removal, and the clinic roster showed that independent booking in its upcoming count (which also hides the app's Remove button).

- **Change:** `Clinics/ClinicDietitianService.cs` has one shared condition, `CountsTowardClinicRemoval` (excludes only `ClinicID IS NULL AND ClinicAttribution = 'Independent'`), applied to the removal guard and to the roster's `UpcomingAppointmentCount`. No schema, migration, trigger, RLS, frontend, billing or audit change. Nothing is cancelled or re-attributed.
- **Tests** (`ClinicDietitianTests`, 8 new): a clinic-attributed appointment blocks; independent ones (Booked and PendingDeposit) do not, and appointments and payments stay byte-identical; with both kinds only the clinic one is counted; `Unresolved`, other-clinic `Booking` and an inconsistent Independent row with a clinic still block; the roster counts only blocking appointments; add then remove leaves an existing independent appointment unchanged. With the condition removed, the 4 exemption tests fail (mutation check).
- **Results:** focused class 34 / 34; backend suite **1,697 / 1,697**, 0 warnings. Frontend not changed (680 / 680 after the Maria merge, 2026-12-19).
- **Live API:** the isolated API must be restarted to serve BR-105 before iPhone step 14.

## iPhone acceptance scenario (2026-12-19, owner-confirmed): steps 1–15 PASS

Run on the iPhone against the isolated API (Expo `exp://192.168.10.45:8081`, proxy on 5228). Each step was confirmed by the owner and followed by a read-only database check.

| Step | Scenario | Result | Database evidence |
|---|---|---|---|
| 1–2 | Register as a Dietitian, confirm e-mail, sign in | Pass | One Pending application, no `Users` or `Dietitians` row; the applicant-profile refusal `dietitian_applicant_cannot_create_user_profile` confirmed through the API login (2 attempts, rolled back; probes now **25 / 25**) |
| 3–5 | System Administrator lists the application, rejection without a reason refused, Approve & Verify | Pass | `Approved` by "Platform Admin (FR-075 test)" (role `Admin`) at 21:28:46 UTC; `Users` role `Dietitian`, `Dietitians` `Verified`, `ClinicID = NULL`, languages copied |
| 6–8 | Dietitian workspace, "Independent dietitian", profile edits, price, availability | Pass | Specialization, languages and visit modes updated; 40.00 USD; one Online slot on 31 Dec 2026 with one `Created` audit entry; the application keeps the submitted details |
| 9–10 | Regular User directory and booking with the simulated deposit | Pass | One appointment, `Booked`, `ClinicID = NULL`, `ClinicAttribution = Independent`, price 40.00 / deposit 20.00 USD; one `IsolatedTest` Card payment of 20.00 USD, `Succeeded` (no real provider) |
| 11 | Clinic Administrator: appointments, statistics, payment history | Pass | The independent booking matches none of the clinic views' filters (clinic appointments 4, independent 0) |
| 12 | Clinic Administrator adds the dietitian | Pass | `ClinicID` = FR060 Demo Wellness Clinic; one history entry (22:10:03 UTC, actor FR060 Demo Clinic Manager, `ClinicAdmin`); the booking stays Independent |
| 13 | Profile "Member of FR060 Demo Wellness Clinic"; directory shows the clinic | Pass | Owner-confirmed on screen |
| 14 | Clinic Administrator removes the dietitian | Pass | Allowed by BR-105 (`DELETE …/dietitians/{id}` → 200); the old rule would have refused it |
| 15 | Profile "Independent dietitian" again; history shows both changes | Pass | See final check below |
| 16 | Second applicant rejected with a reason | **Optional, not performed** | Covered by `DietitianApplicationTests` (rejection with reason, reapply) |

**Final read-only database check (2026-12-19, after step 15):**

- Dietitian `Verified`, role `Dietitian`, `ClinicID = NULL`.
- Exactly two membership-history entries, both by FR060 Demo Clinic Manager (`ClinicAdmin`, the clinic's manager): add at 22:10:03 UTC, removal at 22:16:17 UTC.
- The 31 Dec appointment is still `Booked`, `ClinicID = NULL`, `Independent`, 40.00 / 20.00 USD. Its payment is still `Succeeded`, never updated and not reversed.
- Nothing unrelated changed. The only new rows are the scenario's own: 1 user, 1 dietitian, 2 language rows, 1 appointment, 1 payment and 2 history entries. The other dietitians and the clinic are unchanged, and FR-075 is unchanged (30.00 USD from 2027-01-01, billing start 2026-12-01, 0 fees, 0 fee payments).
- The scenario's records (application, account, appointment, payment, history) are kept on the isolated project as permanent evidence.

**HTTP role checks (44 / 44)** were run before BR-105. BR-105 changed only the removal check and the roster's upcoming count. Both are covered by the backend regression (8 new tests) and were exercised live in iPhone steps 12–15.

## Acceptance (CV, 2026-12-20)

All required checks pass: backend 1,697 / 1,697; frontend 680 / 680; iOS export 2,117 modules; database security 25 / 25; HTTP role checks 44 / 44 (before BR-105, see above); iPhone steps 1–15 owner-confirmed. Step 16 is optional and was not performed. Nothing is committed yet.

### Earlier plan (kept for history)

1. ~~Apply the script~~ done 2026-12-19. ~~Database-login probes~~ 24/24. ~~HTTP role checks and timings~~ 44/44.
2. iPhone end-to-end scenario, which also covers the Pending applicant, the System Administrator decisions and a Verified independent account over HTTP (register → confirm e-mail → Pending → approve → Independent profile → price and availability → booking with deposit → excluded from clinic screens → added to a clinic ("Member of …") → removed → independent again, with both changes in the clinic history). **Done:** steps 1–15 passed, owner-confirmed 2026-12-19.
