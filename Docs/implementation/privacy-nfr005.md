# NFR-005 Privacy: audit and verification report

**Date:** 2026-12-24. **Status:** P (unchanged). **Proposed:** IT now; CV once the owner decides the open points in section 6.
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

- **None was run on any database, and their syntax has not been checked against PostgreSQL.** One offline test confirms that the change and the check contain the same statements and that the check never commits.
- Code search found nothing in the app that relies on the wider access: admin services use the trusted login, and no dietitian service reads these tables.
- **Medical conditions need a deliberate choice.** The SRS sends users with a condition to a dietitian, so read access may be wanted later. That line can be left out of the change (the check script and the guards then need the same edit).
- **Not covered:** an assigned dietitian and an administrator can still read the whole `UserProfiles` row, birth date and budget included. Hiding single columns needs a separate design.
- If the change is approved and applied, add it to `ProposedSupabaseAuthRlsAndStorage.sql` too, so that running the base script again does not undo it.
