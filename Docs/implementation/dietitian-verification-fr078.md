# FR-078 Dietitian Verification

**Status: CV (complete and verified), isolated prototype scope.** Moved IT → CV on 2026-12-21.
- **Built and tested:** the backend, the frontend and targeted automated tests are done and pass.
- **Live checks:** passed on the phone against the isolated API, owner-confirmed.
- **Database:** a final read-only check of the isolated database matched every expected value (see "Live verification").
- **Not committed:** nothing is committed yet; that needs owner approval.

## What already existed (not rebuilt)

- `Dietitians.VerificationStatus` with the values `Pending`, `Verified` and `Rejected` (`DomainRules.VerificationStatuses`).
- **Directory and booking show Verified dietitians only:** `DietitianDirectoryService`, `DietitianBrowseService` and `AppointmentBookingService`.
- **A dietitian sees their own status:** the FR-076 professional profile and application status.
- **Database protection:** the `protect_dietitian_verification` trigger forces `Pending` on a client insert and refuses any status change from a session that is not the trusted backend (`verification_requires_trusted_backend`).
- **FR-076:** the System Administrator reviews dietitian *applications*. "Approve & Verify" creates a Verified independent dietitian.

**The missing part:** the System Administrator could not review or decide the verification status of existing `Dietitians` rows.

## Business rules

| Rule | Text |
|---|---|
| BR-117 | Only an active System Administrator may list dietitian verification records or decide them. The stored role is checked on the server; the caller is identified by the validated access token alone, and no role, status or identity is read from the request. |
| BR-118 | The only transitions are **Pending → Verified** and **Pending → Rejected**, using the existing statuses. A decided status is final here (409). Only an account whose stored role is Dietitian and that is Active can be decided. No role, clinic, price or other field changes. |
| BR-119 | Each decision is saved together with its audit entry, in one trusted transaction. The entry is `dietitian.verify` or `dietitian.reject`, on resource type `User` with the dietitian's user id, recording the status before and after. If the entry cannot be saved, the status does not change. |

## Backend

- **`Admin/AdminDietitianVerificationService.cs`**
  - `ListAsync`: every dietitian, Pending first, then by name. It has an optional `status` filter (Pending, Verified or Rejected; anything else gives 400) and a pending count. Each item has the name, e-mail, role, account status, verification status, specialization, languages, clinic name, visit modes, consultation price, and `canDecide`.
  - `VerifyAsync` and `RejectAsync`: these take an advisory lock and lock the row (`FOR UPDATE`).
  - Results: 403 for a non-admin (checked before any input), 400 for an empty id, 404 for an unknown dietitian, and 409 when the dietitian is already decided, is not a Dietitian account, or is suspended.
- **`Controllers/AdminDietitianVerificationController.cs`:** `[Authorize]`, with three routes:
  - `GET api/admin/dietitian-verification?status=`
  - `POST api/admin/dietitian-verification/{id}/verify`
  - `POST api/admin/dietitian-verification/{id}/reject`

  The POST routes take **no request body**.
- **`Program.cs`:** the service is registered.
- **No database change:** no migration, script, table or policy was added, and nothing was changed in the database.
  - The audit log already accepts resource type `User`, and the action names match its pattern.
  - The trusted login already passes the verification trigger.

## Frontend

- **`src/app/admin/dietitian-verification.js`**
  - Filters: Pending, Verified, Rejected and All.
  - Each card shows the status tag and the review details: e-mail, specialization, languages, visit modes, affiliation, price and account status.
  - Verify and Reject ask for confirmation first.
  - The screen handles loading, empty, error (with "Try again"), access denied (403) and session ended.
  - After a decision it shows a success message, updates the list straight away, then refreshes it.
  - Only one decision runs at a time: a ref guard prevents repeats and the buttons are disabled while it saves.
- **`src/api/adminDietitianVerification.js`:** POSTs are never retried and send no request body.
- **`src/lib/adminDietitianVerificationUi.js`:** pure helpers.
- **`src/components/SystemAdminHome.js`:** a new "Dietitian verification" tile. The existing tiles are unchanged.
- **`package.json`:** the new test file is added to `npm test`.

## Verification (2026-12-21)

| Check | Result |
|---|---|
| `AdminDietitianVerificationTests` (new) | **16 / 16.** Covered: list and review details; the filters; an unknown filter refused; no credential or medical fields; verify and reject saved with their audit entry; nothing else changed; decided statuses final; suspended, wrong-role, unknown and empty targets refused; User, Pending dietitian, Verified dietitian, Clinic Admin, suspended Admin and unknown callers refused; a forged Admin role claim refused (403); no request body; audit failure leaves the status unchanged; database unavailable |
| Targeted backend run (new class plus `DietitianBrowseServiceTests`, `DietitianDirectoryFr060Tests`, `AdminAuditServiceTests`) | **85 / 86.** The one failure, `DietitianDirectoryFr060Tests.Name_function_script_exposes_only_verified_dietitian_names_to_signed_in_users`, is environmental: it finds a SQL file by a fixed relative path from the default build folder. That folder was locked by the running API, so the tests were built into a separate folder. This FR doesn't change that test or its script |
| `AdminDietitianVerificationTests` + `DietitianApplicationTests` (FR-076 review, unchanged) | **65 / 65** |
| Backend build | 0 errors. The only warnings are the existing CS8601 warnings in `AdminClinicCreationService` |
| Frontend `adminDietitianVerificationUi.test.js` (new, 8), plus `adminUi.test.js` and `dietitianApplicationUi.test.js` | **38 / 38** |
| JSX syntax (Babel, `babel-preset-expo`) of the new screen, the API module and the home | Pass |

Not run on purpose:
- the full backend and frontend suites;
- `FoodPhotoConfirmConcurrencyPostgresTests` and `PaymentConfirmationEmailUserSecretsTests`.

The production-database guard was not bypassed, and the automated tests contacted no database.

**Known environment-dependent failure (not an FR-078 defect):**
- **Which test:** `DietitianDirectoryFr060Tests.Name_function_script_exposes_only_verified_dietitian_names_to_signed_in_users` failed in the targeted run.
- **Why it failed:** it reads `Scripts/ApplyDietitianPublicNames.sql` through a fixed relative path (`AppContext.BaseDirectory/../../../../Scripts`). That path is correct only from the default `SmartNutrition.Tests/bin/Debug/net9.0` folder.
- **Why the default folder wasn't used:** the running API locked `bin/Debug/net9.0/SmartNutrition.dll`, so the tests were built with `--artifacts-path` into a temporary folder, which was deleted afterwards.
- **Scope:** FR-078 does not change this test or its script, and it was not re-run from the default folder.
- **Similar case:** in the first run, from a scratchpad folder, `AdminAuditServiceTests.Service_is_registered_and_uses_only_the_trusted_database` failed in the same way (repository root not found). It passed when the tests were built inside the repository.

## Live verification (2026-12-21)

### Test accounts (created with owner approval)

- **How they were created:**
  1. The owner created two Auth users in the Supabase Dashboard for the isolated project, with Auto Confirm and no invitation.
  2. One guarded transaction on the `smartnutrition_trusted` login then added a `Users` row and a `Dietitians` row for each.
  - Before inserting, the transaction re-checked the project, the login and duplicates. It required exactly 2 + 2 rows and checked the stored values.
- **Values:** both accounts have role Dietitian, account Active, status Pending, `ClinicID` NULL, specialization "FR-078 test account", online visits only, no price, and no languages or availability.

| Account | ID |
|---|---|
| FR078 Pending Verify (`fr078.pending.verify@example.test`) | `9c0e2661-9dd5-43d0-9b7a-0f91f05f04cd` |
| FR078 Pending Reject (`fr078.pending.reject@example.test`) | `ea63a78e-0c46-474e-be83-34e92a363370` |

### Blocker found and resolved during testing (not a code defect)

- **Symptom:** the screen first showed "This dietitian was not found."
- **Cause:** the API on :5227 was still the process started at 19:52, before the FR-078 build. The start script reuses an API that is already listening (`owned.api = false`), so the new route did not exist: `GET` returned **404**, while the FR-076 route returned 401.
- **Resolution:** the owner stopped the old API and proxy and started the stack again, after which the route answered as expected.
- **A cosmetic gap remains:** the API client shows a 404 on the *list* request as "This dietitian was not found". See the limitations.

### Phone checks (owner-confirmed, 2026-12-21)

All passed:
- **Approval and rejection:** the System Administrator verified one Pending dietitian and rejected the other.
- **Directory:** the verified dietitian is listed and the rejected one is hidden.
- **Non-admin access:** a non-admin is refused.
- **Audit log:** shows both decisions.

### Final read-only database check (isolated project `oyfkgluxjnflnppkijyb`)

| Check | Result |
|---|---|
| `fr078.pending.verify@example.test` | Role Dietitian, account Active, **Verified**, `ClinicID` NULL |
| `fr078.pending.reject@example.test` | Role Dietitian, account Active, **Rejected**, `ClinicID` NULL |
| Audit entries | Exactly 2 `dietitian.*` entries; the audit log went from 23 to 25. `dietitian.verify` for `9c0e2661…` was at 20:25:11 UTC and `dietitian.reject` for `ea63a78e…` at 20:27:11 UTC. Both are on resource type `User`, recording the status before and after (Pending → Verified / Rejected), with an Admin as the actor |
| Other accounts unchanged | The 8 earlier Users (`226695917d9c`), 3 earlier Dietitians (`bdb25ac75776`) and 11 earlier Auth users (`96e57cc6154b`) match the pre-test fingerprints exactly |
| Totals | Users 10, Dietitians 5 (4 Verified, 1 Rejected, 0 Pending); no appointments for the test accounts |
| Directory (Verified-only filter) | 4 Verified dietitians, including FR078 Pending Verify; FR078 Pending Reject is not included |

No unexpected change was found. The production/shared project was not contacted.


## Limitations

- **Booking with a newly verified dietitian was not tried live:** the test account has no price or availability, so it can't be booked. The Verified-only booking rule itself is unchanged and covered by the existing automated tests.
- **Database guarantees verified in memory only:** the trigger refusing a client-side status change (`protect_dietitian_verification`) was not probed again live. The transactional audit failure path is likewise covered in memory only.
- **No reason is stored for a rejection:** there is no column for it, and adding one needs a schema change. A rejected dietitian has no in-app path to reapply here; FR-076 applications are the onboarding path.
- **Decisions are final:** revoking a Verified dietitian is not supported, because it would affect existing bookings.
- **List size:** the list is capped at 500 entries, with no paging.
- **Misleading message on a 404 list response:** it shows as "This dietitian was not found". A one-line client fix is proposed, not applied.
- **Test records stay:** the two test accounts remain as permanent records (one Verified, one Rejected) unless a cleanup is approved. The Verified one appears in the directory as "FR078 Pending Verify".
- **Restarting the API:** the start script reuses an API that is already running. After a backend change, stop the old API by its PID before starting again.
