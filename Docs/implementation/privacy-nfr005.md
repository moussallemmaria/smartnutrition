# NFR-005 Privacy: audit and verification report

**Date:** 2026-12-24. **Status:** CV (P → IT on 2026-12-24, section 11; IT → CV on 2026-12-27, section 17). Sections 1 to 10 are kept as written at the time.
**SRS:** NFR-005 (Must, Whole System).

- User level: "Users shall have control over their personal and body-image data."
- System level: "The system shall restrict access to personal, medical, nutrition, progress, and photographic information according to user roles and permissions and shall provide the user with the ability to delete eligible personal information."
- Verification criterion: "Access-control and privacy tests shall confirm that protected information is available only to authorized roles."

This session was code reading, in-memory tests and documentation. **No database, Supabase project, Storage, AI provider or device was contacted, no SQL was run, and nothing was permanently deleted.** No application code changed.

## 1. Who can see what through the API

| Data | Owner | Assigned, verified dietitian | Other or ended or unverified dietitian | Another user | Clinic administrator | System administrator |
|---|---|---|---|---|---|---|
| Name | Yes | Yes | No client record¹ | No | Clinic's clients | User directory |
| Email | Yes | No | No | No | No | User directory (six fields) |
| Date of birth | Yes | No | No | No | No | No |
| Goal, height, weight, gender | Yes | Yes | No | No | No | No |
| Medical conditions | Yes | No | No | No | No | No |
| Allergies, preferences | Yes | Yes | No | No | No | No |
| Nutrition targets, plans | Yes | Yes (summaries) | No | No | No | No |
| Progress records | Yes | Yes | No | No | No | No |
| Progress photos | Yes | No | No | No | No | No |
| Body-assessment photos, estimate | Yes | No | No | No | No | No |

¹ A dietitian can see the name of a client who booked with them (assignable list, own appointments), without the client record.

This table describes the API. What the database itself permits is wider in three places: see section 4.

## 2. Tests

New: `SmartNutrition.Tests/PrivacyAccessMatrixTests.cs`, **26/26 passed** (27 with the later script-text check in section 7). One owner has marked data in every category and each role asks for it through the services the API uses.

| Area | What is shown |
|---|---|
| Owner | Reads their own profile, medical condition, photos and body assessment |
| Assigned dietitian | Gets care data; the response has no email, birth date, condition, body estimate, photo link or storage path |
| Dietitian never assigned, assignment ended, Pending, Rejected | Refused, no data |
| Ending an assignment | Access stops at once |
| User, Clinic administrator, System administrator | Refused on client records |
| Every role except the owner, including an assigned dietitian | No profile, no photo link signed, no photo deleted, no body assessment |
| Endpoints | Only five actions accept another person's id (dietitian client detail and assignment, admin suspend and reactivate); a new one fails the test until reviewed |
| Professional responses | No declared response field for contact, medical, photo, budget or payment-provider data |
| Deletion request and cancel | Only the owner can do it; neither removes any owner row |
| Committed settings | `PermanentProcessingEnabled` is false |

Limits of these tests: they use the in-memory provider, so they prove application rules and not row-level security. The endpoint check matches parameter names; ownership of other ids (appointment, plan, payment) is covered by the existing service tests.

Existing privacy-related tests were reused, not duplicated: dietitian client management, body-photo security and retention, progress photos, deletion, payment history, clinic statistics and appointments, admin user directory, profile, assistant and endpoint authorization. Result with the new class: **358/358 passed**.

### Full suites on the merged branch (`ab21f0f` plus the new test file)

- Frontend: 849/849.
- Backend: 2,455 run, 2,440 passed, **15 failed; none is a privacy or access-control test**.
  - 14 fail identically on both parents of the merge (`dafe2bd` and `dce9596`), so they predate this work: eight tests that pin `AddCatalogRetirement` as the last migration, the migration-snapshot comparison, three script-hash tests, one simulated-checkout page text test and one scan for unguarded data sources.
  - `Fr060IsolatedEnvironmentTests.Local_appsettings_keeps_isolated_issuer_without_shared_ref` depends on the untracked local settings file; its text check expects different JSON spacing (the value is `false`).
  - They were reported, not fixed (outside this requirement).
- Not run, because they can open a real connection or read User Secrets: `AdminAuditServicePostgresTests`, `SuspendedAccountEnforcementPostgresTests`, `FoodPhotoConfirmConcurrencyPostgresTests`, `MealPlanExpiryIsolatedPostgresTests`, `PlatformClinicFeeDisposablePostgresTests`, `PaymentConfirmationEmailUserSecretsTests`, `AdminOverviewTests.Overview_matches_table_counts_in_the_isolated_database`, `AdminUserDirectoryTests.Directory_matches_table_counts_in_the_isolated_database`.

## 3. What the user controls

| Control | State |
|---|---|
| Edit personal data, conditions, allergies | Implemented (FR-002, CV) |
| Keep or delete body-assessment photos | Implemented (FR-007); closing the app is not consent; the text estimate stays after photo deletion |
| Delete a progress photo | Implemented (FR-080, CV): Storage object and row |
| Consent before a photo goes to the AI provider | Implemented (FR-006); the provider's own retention policy still applies |
| Request or cancel account deletion | Implemented (FR-004, CV): 30-day waiting period, account usable, cancellable until processing starts |
| Actual erasure after 30 days | **Implemented but disabled, never executed** |

**A deletion request is not a deletion.** It records a scheduled date and removes nothing. Permanent processing needs the setting on, a dedicated deletion-lab environment and matching host identities; it is off in every committed configuration. After 30 days a request therefore stays `Pending` and the data remains. FR-004 already carries this as an approved exception.

By design, when processing is enabled, some data is anonymized (conditions, billing, care relationships) and some retained (audit records, backups): see `Deletion/DeletionInventory.cs` and `deletion-fr004.md`.

## 4. Database level

"RLS unverified" in the tracking row was outdated. Reused evidence, not repeated: `security-nfr004.md` (isolated project, 2026-12-23). All 33 `UserID` tables have RLS; user A sees and changes 0 of user B's rows; `anon` is denied; assigned and unassigned dietitian reads pass for profiles, food logs, plans, progress, water, activity and nutrition assessments.

**Finding: the policy script allows more than the API shows.** Read from `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`; the live policies were not queried in this session.

1. `nutrition_photos_select` and `media_dietitian_read` let an actively assigned dietitian read a client's photo objects and rows, progress and body photos included. `progress-photos-fr080.md` already notes this.
2. `medical_conditions_dietitian_read`, `body_assessments_dietitian_read` and the full `UserProfiles` row (birth date, budget) are readable the same way.
3. `is_admin()` gives a system administrator read and write access to these health rows, but not to photo files.

The app has no screen for any of this, but someone with that role could reach it by calling Supabase directly with their own sign-in token. The SRS permits "relevant assigned client information" and does not name photographs. Whether this access is intended is an owner decision. Nothing was changed.

## 5. Not verified

- Dietitian and administrator access to `MediaFiles`, `MedicalConditions`, `BodyAssessments` and Storage objects on a real database.
- Body-assessment photos end to end with a real assessment (depends on FR-006).
- Permanent deletion or anonymization on any database, Storage or Auth.
- Cross-clinic isolation with a second clinic (owner-accepted limitation of NFR-004).
- The shared project. No new device check was made.

## 6. Decisions needed from the owner

1. **Permanent deletion exception.** Proposed wording: "Users can request, track and cancel account deletion, and can delete their photos immediately. Permanent erasure after the 30-day period is implemented but disabled, and was never executed or verified. Accepted for the isolated prototype scope." Without it, the SRS "ability to delete eligible personal information" is met only in part.
2. **Direct database access (section 4).** Either accept it as intended, or approve a separate change that narrows the policies.
3. **Isolated check.** Whether to approve one rollback-only check of the tables in section 5, or to accept the gap.
4. **Status.** Whether to move NFR-005 from P to IT. CV should wait for points 1 to 3.

## 7. Prepared for approval (2026-12-24, nothing run)

Maria agrees with the proposals in section 6. Sarah's explicit approval is still needed before any of this runs or the status changes.

| File | Purpose |
|---|---|
| `Scripts/VerifyNfr005PrivacyPoliciesIsolated.sql` | Run first. Shows who can read the data today, applies the change, checks again, then rolls everything back |
| `Scripts/ProposedNfr005PrivacyPolicies.sql` | The change itself: photos, body assessments and medical conditions become owner-only in the database |
| `Scripts/RollbackNfr005PrivacyPolicies.sql` | Restores the policies as written in the base script |

- *Superseded for the check script by section 8.* **None was run on any database, and their syntax has not been checked against PostgreSQL.** One offline test confirms that the change and the check contain the same statements and that the check never commits.
- Code search found nothing in the app that relies on the wider access: admin services use the trusted login, and no dietitian service reads these tables.
- **Medical conditions need a deliberate choice.** The SRS sends users with a condition to a dietitian, so read access may be wanted later. That line can be left out of the change (the check script and the guards then need the same edit).
- **Not covered:** an assigned dietitian and an administrator can still read the whole `UserProfiles` row, birth date and budget included. Hiding single columns needs a separate design.
- If the change is approved and applied, add it to `ProposedSupabaseAuthRlsAndStorage.sql` too, so that running the base script again does not undo it.

## 8. Rolled-back check on the isolated project (2026-12-24)

Sarah's approval was relayed by Maria. Script: `Scripts/VerifyNfr005PrivacyPoliciesIsolated.sql` at commit `8a8e441`, SHA-256 (LF) `2e070c28e0608eb8cb10c9720fb13966eac39d108d8c74d078e02fd0c657fb52`. A one-off runner accepted only that hash, the isolated project's pooler and port 6543 (not 5432). A first attempt was refused at login (28P01) and ran nothing; the second ran once and reached `ROLLBACK`.

**Result: 24 counted checks, 24 passed, 0 failed.** No fixture was refused.

- **The finding in section 4 is confirmed live.** Today an assigned dietitian reads the client's medical condition, body assessment, media row and photo object. An administrator reads the first three, but not the photo object.
- **With the proposed change,** only the owner reads them. The assigned dietitian keeps the profile. Unassigned dietitians and other users see nothing before or after.
- The seven live policies match what `RollbackNfr005PrivacyPolicies.sql` restores.

**The change is not applied:** the live access is still the "before" state. No separate query was made afterwards; that nothing was kept rests on the single transaction ending in `ROLLBACK`. The test rows were temporary, so this shows access rules and not the real photo flow. Reads were tested, not writes. The shared project was not contacted.

Raw output (labels are cut at 40 characters by the script; the policy listing is left out):

```
INFO | before: MedicalConditions / owner        | client owns 1 | sees 1
INFO | before: MedicalConditions / assigned die | client owns 1 | sees 1
INFO | before: MedicalConditions / other dietit | client owns 1 | sees 0
INFO | before: MedicalConditions / other user   | client owns 1 | sees 0
INFO | before: MedicalConditions / administrato | client owns 1 | sees 1
INFO | before: BodyAssessments / owner          | client owns 1 | sees 1
INFO | before: BodyAssessments / assigned dieti | client owns 1 | sees 1
INFO | before: BodyAssessments / other dietitia | client owns 1 | sees 0
INFO | before: BodyAssessments / other user     | client owns 1 | sees 0
INFO | before: BodyAssessments / administrator  | client owns 1 | sees 1
INFO | before: MediaFiles / owner               | client owns 1 | sees 1
INFO | before: MediaFiles / assigned dietitian  | client owns 1 | sees 1
INFO | before: MediaFiles / other dietitian     | client owns 1 | sees 0
INFO | before: MediaFiles / other user          | client owns 1 | sees 0
INFO | before: MediaFiles / administrator       | client owns 1 | sees 1
INFO | before: Photo objects / owner            | client owns 1 | sees 1
INFO | before: Photo objects / assigned dietiti | client owns 1 | sees 1
INFO | before: Photo objects / other dietitian  | client owns 1 | sees 0
INFO | before: Photo objects / other user       | client owns 1 | sees 0
INFO | before: Photo objects / administrator    | client owns 1 | sees 0
INFO | before: UserProfiles (kept) / owner      | client owns 1 | sees 1
INFO | before: UserProfiles (kept) / assigned d | client owns 1 | sees 1
INFO | before: UserProfiles (kept) / other diet | client owns 1 | sees 0
INFO | before: UserProfiles (kept) / other user | client owns 1 | sees 0
INFO | before: UserProfiles (kept) / administra | client owns 1 | sees 1
PASS | after: MedicalConditions / owner         | client owns 1 | sees 1
PASS | after: MedicalConditions / assigned diet | client owns 1 | sees 0
PASS | after: MedicalConditions / other dietiti | client owns 1 | sees 0
PASS | after: MedicalConditions / other user    | client owns 1 | sees 0
PASS | after: MedicalConditions / administrator | client owns 1 | sees 0
PASS | after: BodyAssessments / owner           | client owns 1 | sees 1
PASS | after: BodyAssessments / assigned dietit | client owns 1 | sees 0
PASS | after: BodyAssessments / other dietitian | client owns 1 | sees 0
PASS | after: BodyAssessments / other user      | client owns 1 | sees 0
PASS | after: BodyAssessments / administrator   | client owns 1 | sees 0
PASS | after: MediaFiles / owner                | client owns 1 | sees 1
PASS | after: MediaFiles / assigned dietitian   | client owns 1 | sees 0
PASS | after: MediaFiles / other dietitian      | client owns 1 | sees 0
PASS | after: MediaFiles / other user           | client owns 1 | sees 0
PASS | after: MediaFiles / administrator        | client owns 1 | sees 0
PASS | after: Photo objects / owner             | client owns 1 | sees 1
PASS | after: Photo objects / assigned dietitia | client owns 1 | sees 0
PASS | after: Photo objects / other dietitian   | client owns 1 | sees 0
PASS | after: Photo objects / other user        | client owns 1 | sees 0
PASS | after: Photo objects / administrator     | client owns 1 | sees 0
PASS | after: UserProfiles (kept) / owner       | client owns 1 | sees 1
PASS | after: UserProfiles (kept) / assigned di | client owns 1 | sees 1
PASS | after: UserProfiles (kept) / other dieti | client owns 1 | sees 0
PASS | after: UserProfiles (kept) / other user  | client owns 1 | sees 0
INFO | after: UserProfiles (kept) / administrat | client owns 1 | sees 1
SUMMARY | counted checks 24 | passed 24 | failed 0
```

## 9. Revised change and second rolled-back check (2026-12-24)

**Maria's decision:** an assigned dietitian should keep read access to medical conditions and body assessments, because they need them for care. The three scripts were revised, replacing the version described in sections 7 and 8.

| Data in the database | Assigned dietitian | Administrator |
|---|---|---|
| Medical conditions, body assessments | Read (unchanged) | Access removed |
| Photo rows | Access removed | Access removed |
| Photo objects | Access removed | None (unchanged) |

Script at commit `f50691f`, SHA-256 (LF) `8328f91b0ae1eab9823b4face2c45db9b4f5160ab1713a96c24de86b8a04f4c1`; same runner, project and port. Ran once and reached `ROLLBACK`.

**Result: 24 counted checks, 24 passed, 0 failed.** Its "before" lines equal those in section 8, with one client row in each table again, so the first run left nothing behind.

*(At the time of this check; applied later, see section 10.)* **Still not applied.** Applying the revised `ProposedNfr005PrivacyPolicies.sql` needs Sarah's approval, since her earlier approval came before this revision.

**The app is unchanged:** no dietitian screen or API response shows medical conditions or body assessments. Showing them would be a separate feature.

```
PASS | after: MedicalConditions / owner         | client owns 1 | sees 1
PASS | after: MedicalConditions / assigned diet | client owns 1 | sees 1
PASS | after: MedicalConditions / other dietiti | client owns 1 | sees 0
PASS | after: MedicalConditions / other user    | client owns 1 | sees 0
PASS | after: MedicalConditions / administrator | client owns 1 | sees 0
PASS | after: BodyAssessments / owner           | client owns 1 | sees 1
PASS | after: BodyAssessments / assigned dietit | client owns 1 | sees 1
PASS | after: BodyAssessments / other dietitian | client owns 1 | sees 0
PASS | after: BodyAssessments / other user      | client owns 1 | sees 0
PASS | after: BodyAssessments / administrator   | client owns 1 | sees 0
PASS | after: MediaFiles / owner                | client owns 1 | sees 1
PASS | after: MediaFiles / assigned dietitian   | client owns 1 | sees 0
PASS | after: MediaFiles / other dietitian      | client owns 1 | sees 0
PASS | after: MediaFiles / other user           | client owns 1 | sees 0
PASS | after: MediaFiles / administrator        | client owns 1 | sees 0
PASS | after: Photo objects / owner             | client owns 1 | sees 1
PASS | after: Photo objects / assigned dietitia | client owns 1 | sees 0
PASS | after: Photo objects / other dietitian   | client owns 1 | sees 0
PASS | after: Photo objects / other user        | client owns 1 | sees 0
PASS | after: Photo objects / administrator     | client owns 1 | sees 0
PASS | after: UserProfiles (kept) / owner       | client owns 1 | sees 1
PASS | after: UserProfiles (kept) / assigned di | client owns 1 | sees 1
PASS | after: UserProfiles (kept) / other dieti | client owns 1 | sees 0
PASS | after: UserProfiles (kept) / other user  | client owns 1 | sees 0
INFO | after: UserProfiles (kept) / administrat | client owns 1 | sees 1
SUMMARY | counted checks 24 | passed 24 | failed 0
```

## 10. Change applied to the isolated project (2026-12-24)

Sarah's approval of the revised change was relayed by Maria. `Scripts/ProposedNfr005PrivacyPolicies.sql` at commit `f50691f`, SHA-256 (LF) `f15b5aee0ed141582978ede42a11de6b0187ab1ca505fbb95afd2f485d1e8fa4`, ran once on the isolated project (pooler, port 6543) and reached `COMMIT`. Its built-in guard passed: every policy outside the five named ones is unchanged, and no wider access remains on these tables. No data was changed. **The shared project was not contacted and does not have this change.**

**Live check afterwards: 24 counted checks, 24 passed, 0 failed.** It was the section 9 check without its change block (SHA-256 `9e1dc973b9018b07bc4b33474b7063f890723ad640adc2039433194441f8f0c0`), so it tested the live policies. It ended in `ROLLBACK`.

Undo: `Scripts/RollbackNfr005PrivacyPolicies.sql` (not run).

**Still open**

- `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` still has the old policies. Running it again would undo this change, so it needs the same edit (shared file; owner's agreement needed).
- The owner has not yet answered on the permanent-deletion exception or on the status, so NFR-005 stays P.
- An assigned dietitian and an administrator can still read the whole `UserProfiles` row in the database.
- The app was not run on a device after the change. Body-assessment photos still need an end-to-end check (FR-006).

```
ROW | public | BodyAssessments | body_assessments_own | ALL | ("UserID" = auth.uid()) | ("UserID" = auth.uid())
ROW | public | MediaFiles | media_own | ALL | ("UserID" = auth.uid()) | (("UserID" = auth.uid()) AND ("StoragePath" ~ (('^'::text || ("UserID")::text) || '/[A-Za-z0-9._-]{1,200}$'::text)))
ROW | public | MedicalConditions | medical_conditions_own | ALL | ("UserID" = auth.uid()) | ("UserID" = auth.uid())
ROW | storage | objects | nutrition_photos_select | SELECT | ((bucket_id = 'nutrition-photos'::text) AND ((storage.foldername(name))[1] = (auth.uid())::text)) | -
PASS | after: MedicalConditions / owner         | client owns 1 | sees 1
PASS | after: MedicalConditions / assigned diet | client owns 1 | sees 1
PASS | after: MedicalConditions / other dietiti | client owns 1 | sees 0
PASS | after: MedicalConditions / other user    | client owns 1 | sees 0
PASS | after: MedicalConditions / administrator | client owns 1 | sees 0
PASS | after: BodyAssessments / owner           | client owns 1 | sees 1
PASS | after: BodyAssessments / assigned dietit | client owns 1 | sees 1
PASS | after: BodyAssessments / other dietitian | client owns 1 | sees 0
PASS | after: BodyAssessments / other user      | client owns 1 | sees 0
PASS | after: BodyAssessments / administrator   | client owns 1 | sees 0
PASS | after: MediaFiles / owner                | client owns 1 | sees 1
PASS | after: MediaFiles / assigned dietitian   | client owns 1 | sees 0
PASS | after: MediaFiles / other dietitian      | client owns 1 | sees 0
PASS | after: MediaFiles / other user           | client owns 1 | sees 0
PASS | after: MediaFiles / administrator        | client owns 1 | sees 0
PASS | after: Photo objects / owner             | client owns 1 | sees 1
PASS | after: Photo objects / assigned dietitia | client owns 1 | sees 0
PASS | after: Photo objects / other dietitian   | client owns 1 | sees 0
PASS | after: Photo objects / other user        | client owns 1 | sees 0
PASS | after: Photo objects / administrator     | client owns 1 | sees 0
PASS | after: UserProfiles (kept) / owner       | client owns 1 | sees 1
PASS | after: UserProfiles (kept) / assigned di | client owns 1 | sees 1
PASS | after: UserProfiles (kept) / other dieti | client owns 1 | sees 0
PASS | after: UserProfiles (kept) / other user  | client owns 1 | sees 0
INFO | after: UserProfiles (kept) / administrat | client owns 1 | sees 1
SUMMARY | counted checks 24 | passed 24 | failed 0
```

## 11. Owner decisions and status (2026-12-24)

Relayed by Maria from the project owner, Sarah:

- **Permanent-deletion exception accepted**, with the wording proposed in section 6: "Users can request, track and cancel account deletion, and can delete their photos immediately. Permanent erasure after the 30-day period is implemented but disabled, and was never executed or verified. Accepted for the isolated prototype scope."
- **Status P → IT approved.** NFR totals: CV 1, IT 9, P 0, M 2.

**Not CV yet. Remaining:**

1. ~~The base script `ProposedSupabaseAuthRlsAndStorage.sql` needs the same policies (shared file; not edited).~~ Done, see section 12.
2. ~~A device check after the policy change: add, view and delete a progress photo.~~ Passed, see section 14.
3. An end-to-end check of body-assessment photos (depends on FR-006).
4. ~~An owner decision on the full `UserProfiles` row, which an assigned dietitian and an administrator can still read directly in the database.~~ Closed to both, see section 15.

## 12. Base script aligned (2026-12-24)

With Sarah's agreement, relayed by Maria, `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` now carries the same five policy changes, so running it again does not restore the wider access. **File edit only: it was not executed.** `PrivacyAccessMatrixTests.Base_script_keeps_photos_owner_only_and_administrators_out_of_health_rows` guards it.

Tests that read SQL scripts: 275 run, 263 passed, 12 failed. All 12 are among the 15 known failures in section 2; none is new.

`RollbackNfr005PrivacyPolicies.sql` restores the earlier policies in the database only. If it is ever used, this file must be reverted too.

## 13. The 15 unrelated test failures are fixed (2026-12-24)

Fixed at Maria's request, separately from this requirement. Full backend run without the database tests listed in section 2: **2,457 of 2,457 passed.** Causes:

- **Eight migration-order tests** did not know `AddMealPlanExpiry`, which now follows `AddCatalogRetirement`.
- **Three script fingerprints and the checkout page test** depended on LF line endings and failed on a Windows checkout. The SQL files match their recorded fingerprints and were never changed.
- **Model snapshot:** six multi-line check rules took the line endings of the source file, and one snapshot entry had CRLF. Both are LF now. Only invisible characters changed: no migration and no database change.
- **Data-source scan:** `MealPlanExpiryIsolatedPostgresTests` now uses the guarded factory. That test was not run.
- **Local settings test** now reads the value and no longer depends on spacing.

## 14. Phone check after the policy change (2026-12-24)

Maria tested on an iPhone (Expo Go) as a regular user, with the API on the isolated project. **Choose, view and delete a progress photo: passed.** The proxy log shows the upload 201, the lists 200 and the delete 200. The log does not cover viewing, which is Maria's report.

The first two uploads were refused with 400 ("Use a JPEG, PNG or WebP photo."). The policy change was not the cause: the FR-080 screen sent iPhone HEIC files as they were. It now asks iOS for a compatible format, as the food-photo screen does (`src/app/progress-photos/index.js`). Frontend tests: 850/850.

Not checked: taking a photo with the camera, body-assessment photos, and Android after the fix.

## 15. Name-only profile access: applied to the isolated project (2026-12-24)

**Decision by Maria; Maria gave the go-ahead to apply it when asked whether Sarah had approved.** In a direct database read, an assigned dietitian gets only the client's name, and an administrator gets no other person's `Users` or `UserProfiles` row. In the app, an assigned dietitian keeps goal, activity level, gender, height, weight and meals per day (FR-061).

- **Server:** `DietitianClientManagementService` reads only those six fields through the trusted login, and checks the Active assignment again in the same query. Birth date, budget and planning notes are not read.
- **Database:** `Scripts/ProposedNfr005ProfileNameOnly.sql` changes three policies: drops `user_profiles_dietitian_read`, and removes administrator access from `user_profiles_own` and `users_select`. `Scripts/VerifyNfr005ProfileNameOnlyIsolated.sql` is the rollback-only check; `Scripts/RollbackNfr005ProfileNameOnly.sql` is the undo.
- **Order:** the server change first, then the policies. With the old server, the six fields would be empty.
- **Automated tests:** 2,461/2,461 backend tests without a database. The tests use an in-memory database and read the scripts as text, so they do not prove the live rules.

Unchanged: an assigned dietitian still directly reads medical conditions and body assessments (section 11 decision), and other related tables such as allergies keep their policies.

The state below is in time order: the rolled-back check, then the applied change.

### Rolled-back check (2026-12-24)

Run once with the approval relayed by Maria, on the isolated project (pooler, port 6543); script SHA-256 (LF) `b62ff07f3536db20fcbe2b4bc26ba5ecf7801108a91e95d76c771f32f99c36a1`. **24 counted checks, 24 passed, 0 failed.** It ended in `ROLLBACK`: the live policies are unchanged. The shared project was not contacted.

"Before" confirms today's access: the assigned dietitian reads the profile row; the administrator reads the profile and `Users` rows and can also change the profile.

```
target ok: isolated project oyfkgluxjnflnppkijyb, port 6543
ROW | public | UserProfiles | user_profiles_dietitian_read | SELECT | is_assigned_dietitian("UserID") | -
ROW | public | UserProfiles | user_profiles_own | ALL | (("UserID" = auth.uid()) OR is_admin()) | (("UserID" = auth.uid()) OR is_admin())
ROW | public | Users | users_select | SELECT | (("UserID" = auth.uid()) OR is_admin()) | -
INFO | before: UserProfiles row / owner         | rows 1
INFO | before: UserProfiles row / assigned diet | rows 1
INFO | before: UserProfiles row / other dietiti | rows 0
INFO | before: UserProfiles row / other user    | rows 0
INFO | before: UserProfiles row / administrator | rows 1
INFO | before: Users row / owner                | rows 1
INFO | before: Users row / assigned dietitian   | rows 0
INFO | before: Users row / other dietitian      | rows 0
INFO | before: Users row / other user           | rows 0
INFO | before: Users row / administrator        | rows 1
INFO | before: Profile update / owner           | rows 1
INFO | before: Profile update / assigned dietit | rows 0
INFO | before: Profile update / other dietitian | rows 0
INFO | before: Profile update / other user      | rows 0
INFO | before: Profile update / administrator   | rows 1
INFO | before: Client name / owner              | rows 0
INFO | before: Client name / assigned dietitian | rows 1
INFO | before: Client name / other dietitian    | rows 0
INFO | before: Client name / other user         | rows 0
INFO | before: Client name / administrator      | rows 0
PASS | after: UserProfiles row / owner          | expected 1 | got 1
PASS | after: UserProfiles row / assigned dieti | expected 0 | got 0
PASS | after: UserProfiles row / other dietitia | expected 0 | got 0
PASS | after: UserProfiles row / other user     | expected 0 | got 0
PASS | after: UserProfiles row / administrator  | expected 0 | got 0
PASS | after: Users row / owner                 | expected 1 | got 1
PASS | after: Users row / assigned dietitian    | expected 0 | got 0
PASS | after: Users row / other dietitian       | expected 0 | got 0
PASS | after: Users row / other user            | expected 0 | got 0
PASS | after: Users row / administrator         | expected 0 | got 0
PASS | after: Profile update / owner            | expected 1 | got 1
PASS | after: Profile update / assigned dietiti | expected 0 | got 0
PASS | after: Profile update / other dietitian  | expected 0 | got 0
PASS | after: Profile update / other user       | expected 0 | got 0
PASS | after: Profile update / administrator    | expected 0 | got 0
PASS | after: Client name / owner               | expected 0 | got 0
PASS | after: Client name / assigned dietitian  | expected 1 | got 1
INFO | after: Client name / other dietitian     | rows 0
PASS | after: Client name / other user          | expected 0 | got 0
PASS | after: Client name / administrator       | expected 0 | got 0
PASS | after: own Users row / assigned dietitia | expected 1
PASS | after: is_admin() / assigned dietitian   | administrator only
PASS | after: own Users row / administrator     | expected 1
PASS | after: is_admin() / administrator        | administrator only
PASS | after: trusted login can read profiles   | BYPASSRLS and SELECT
SUMMARY | counted checks 24 | passed 24 | failed 0
finished: script reached ROLLBACK
```

### Applied (2026-12-24)

`Scripts/ProposedNfr005ProfileNameOnly.sql`, SHA-256 (LF) `243854284cc8af8442f3186734a5a2082799970a8126ede49a22f80fc4bb31f5`, ran once on the isolated project (pooler, port 6543) and reached `COMMIT`. Its guard passed: every other policy is unchanged. No data was changed. **The shared project was not contacted and does not have this change.**

**Live check afterwards: 24 counted checks, 24 passed, 0 failed** (the same check without its change block, SHA-256 `22e9f1d94f079cc4450bc69219e662c8277ca3b3ad51e8d5da64fc69643d222e`; ended in `ROLLBACK`).

The base script `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` now carries the same three changes (file edit only, not executed); `PrivacyAccessMatrixTests` guards it. Any API on the isolated project needs this commit's server code: older code shows the six fields as empty in My clients.

**App check after the change (2026-12-24): passed.** Maria signed in as a dietitian and reported that all client details still show in My clients. The proxy log shows the client list and one client page returning 200. Undo: `Scripts/RollbackNfr005ProfileNameOnly.sql` (not run).

```
ROW | public | UserProfiles | user_profiles_own | ALL | ("UserID" = auth.uid()) | ("UserID" = auth.uid())
ROW | public | Users | users_select | SELECT | ("UserID" = auth.uid()) | -
PASS | after: UserProfiles row / owner          | expected 1 | got 1
PASS | after: UserProfiles row / assigned dieti | expected 0 | got 0
PASS | after: UserProfiles row / other dietitia | expected 0 | got 0
PASS | after: UserProfiles row / other user     | expected 0 | got 0
PASS | after: UserProfiles row / administrator  | expected 0 | got 0
PASS | after: Users row / owner                 | expected 1 | got 1
PASS | after: Users row / assigned dietitian    | expected 0 | got 0
PASS | after: Users row / other dietitian       | expected 0 | got 0
PASS | after: Users row / other user            | expected 0 | got 0
PASS | after: Users row / administrator         | expected 0 | got 0
PASS | after: Profile update / owner            | expected 1 | got 1
PASS | after: Profile update / assigned dietiti | expected 0 | got 0
PASS | after: Profile update / other dietitian  | expected 0 | got 0
PASS | after: Profile update / other user       | expected 0 | got 0
PASS | after: Profile update / administrator    | expected 0 | got 0
PASS | after: Client name / owner               | expected 0 | got 0
PASS | after: Client name / assigned dietitian  | expected 1 | got 1
PASS | after: Client name / other user          | expected 0 | got 0
PASS | after: Client name / administrator       | expected 0 | got 0
PASS | after: own Users row / assigned dietitia | expected 1
PASS | after: is_admin() / assigned dietitian   | administrator only
PASS | after: own Users row / administrator     | expected 1
PASS | after: is_admin() / administrator        | administrator only
PASS | after: trusted login can read profiles   | BYPASSRLS and SELECT
SUMMARY | counted checks 24 | passed 24 | failed 0
```

## 16. Owner decision (2026-12-24)

Relayed by Maria from Sarah: NFR-005 stays **IT**, and NFR-012 may start. Open for CV: the end-to-end check of body-assessment photos (depends on FR-006).

## 17. Continued (2026-12-26)

Approved by Maria. The only open item is the end-to-end check of body-assessment photos.

- **It does not need a real AI provider.** The server on Azure uses the simulated provider (the scan page says "Simulated demo"), so no photo leaves the project and nothing is paid.
- **Seen today with the demo account:** a front photo was uploaded, its owner sees it on the virtual Android phone, and the scan has a simulated result. The save-or-delete choice was still waiting.
- **Privacy tests again, on the code uploaded today (`f846aa4`):** 394 of 394. That version reads the summary, profile, readiness and meal plan in a new way (`performance-nfr002.md`, section 20); on a temporary local PostgreSQL its answers equalled the old ones, through the same row-level security.
- **Still to do on a phone:** save the photos, open the page again, delete them, and see that the photo is gone and the result stays.

**Result (2026-12-26 and 27): passed.** Maria saved and then deleted the photo on her iPhone. A freshly started app on a second phone with the same account then showed "0 of 3 added", "Deleted. Your result is kept." and the result still listed. The app shows that text only when the Storage clean-up is complete too. Saving is Maria's report: a check on the second phone before the deletion still showed no choice, so the saved state was not seen there.

**Nothing is open for the SRS criterion.** Accepted or outside this check: permanent account deletion stays disabled (exception of section 11), the shared project does not have the policy changes, side and back photos and the camera were not used, and a real AI provider was not tried.

**IT → CV on 2026-12-27, approved by Maria Moussallem (project owner),** with the limits above.
