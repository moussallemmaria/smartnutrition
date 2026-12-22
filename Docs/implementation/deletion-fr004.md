# FR-004 — Deletion

**Status:** **CV** (approved 2026-12-22), isolated prototype scope, with the documented permanent-processing exception below.
**SRS:** `Docs/requirements/Software_Requirements_Specification_Smart_Nutrition_v0.2_Merged_2026-12-12.docx`
**Environment for live checks:** isolated project `oyfkgluxjnflnppkijyb` (`Fr060Isolated`). The shared/production project was never used.

## SRS requirement

| Field | Text |
|---|---|
| Title | Deletion |
| User-level | "The user shall be able to request deletion of their account and personal data." |
| System-level | "The system shall provide an account deletion process with a 30-day waiting period after a deletion request, during which the account remains usable and cancellation is allowed until processing starts, and shall remove or anonymize eligible user data according to the system's data-retention rules." |
| Primary user / priority | Regular User / Must |
| Acceptance criterion | "A user can submit an account deletion request; the account remains usable for 30 days and may be cancelled until processing starts; after the waiting period the system processes eligible data according to the defined data-retention policy." |
| BR-029 | 30-day waiting period; the account stays usable; cancellation until permanent processing starts; then eligible data is deleted or anonymized per the approved retention dispositions. |
| Related | NFR-005 (Privacy): the user can delete eligible personal information. |
| Approved product decision | 30-day waiting period. Permanent deletion processing **disabled** outside approved isolated hosts (a dedicated deletion lab). |

## Permanent-processing exception (approved, not live-verified)

**Permanent deletion processing is implemented, but it has not been executed or verified against PostgreSQL, Supabase Storage or Supabase Auth.** It stays disabled outside the dedicated deletion-lab environment under the existing safety decision. **No permanent deletion has been performed** in any environment.

- The processor runs only when `PermanentProcessingEnabled` is true **and** `ASPNETCORE_ENVIRONMENT=DeletionIsolated` **and** the database, JWT issuer and Auth admin URL all match a dedicated deletion-lab host (`ConfigurationDeletionProcessingGate`, `DeletionHostIdentity`). Under `Fr060Isolated` and Development the gate cannot open.
- The deletion lab (`fr004-isolated-deletion-environment.md`, Phase B) has not been created.
- Not verified on a real database or service:
  - the delete and anonymize statements against the current schema, including the tables added for FR-069 to FR-082;
  - claiming due requests (`FOR UPDATE SKIP LOCKED`) and reclaiming stale `Processing` rows;
  - resuming from checkpoints after a failure;
  - deleting the Storage folder;
  - deleting the Supabase Auth user;
  - the completion email;
  - the 7-day reminder notification.
- What *is* covered for this part: in-memory processor tests and SQL-text tests (listed below).

## Implementation

### Request, cancellation and status

| Part | Where | Behaviour |
|---|---|---|
| API | `Controllers/AccountDeletionController.cs` (`[Authorize]`): `GET /api/account/deletion`, `POST /api/account/deletion`, `POST /api/account/deletion/cancel` | Always the token subject; no user id is accepted. 401 without a token; 404 when no `Users` row exists; 403 for roles other than Regular User; 409 when not cancellable; 503 when the database is unavailable. |
| Recent sign-in | `Deletion/RecentSignIn.cs`, `DeletionPolicy.IsRecentSignIn` | Creating a request needs an access token issued within the last **5 minutes** (`iat`), otherwise 401. The server never relies on a client flag. |
| Service | `Deletion/DeletionService.cs` | Creates one `AccountDeletionRequests` row: `Pending`, `ScheduledDeletionAt` = request + **30 days**, a subject fingerprint without the user id. A repeat request returns the existing row. Cancel sets `Cancelled` and `CancelledAt`; the row is kept. A new request after cancellation starts a new 30-day period. **No data is deleted here.** |
| Usable while pending | — | No access restriction applies to `Pending` accounts. |
| Sync | `Sync/SyncService.cs` | `/api/sync` returns the open request. |

### Re-confirmation in the app

| Account | Flow |
|---|---|
| Email/password | The dialog asks for the password and signs in again (`signIn`) to get a fresh token. |
| Google-only (added 2026-12-22) | The dialog shows no password field. "Confirm with Google and delete" runs the existing Google OAuth PKCE flow again (`runOAuthReauthentication` in `src/lib/oauthClient.js`, pending mode `reauth`, authorize URL with `prompt=select_account`). The exchanged session must belong to the signed-in user; a session for another account is revoked and never saved. The Google password is never asked for or stored. |

- **Files:**
  - `src/lib/deletionReauth.js` (new): method choice and `confirmAndRequestDeletion`;
  - `src/app/profile/index.js`: dialog, a double-tap guard and the submit handler;
  - `src/lib/oauthClient.js`, `src/lib/oauthFlow.js`, `src/lib/oauthProviders.js`: re-authentication run and the `prompt` option;
  - `src/app/auth/callback.js`: a re-authentication callback returns to Profile;
  - `src/api/deletion.js` and `src/lib/deletionUi.js`: unchanged.
- **When nothing is sent:** if Google is cancelled or fails, a password is wrong or empty, or the account doesn't match, no request is sent and the message says "No deletion request was made."
- **Choosing the method:** password whenever the account has an email/password identity or its identities could not be loaded; Google only when Google is the sole sign-in method.

### Permanent processing (implemented, disabled; see the exception)

- **Steps:** `DeletionProcessingWorker` → `DeletionProcessor` runs PersonalData → Storage → RetainedRecords → AuthAccount → Finalize. It saves a checkpoint after each step and records failures as `Failed`. The completion email never blocks completion.
- **Dispositions:** defined in `DeletionInventory`, `DeletionRetention.Production`, `DeletionOrder` and `DeletionSql`.
  - **Deleted:** profile and its lists, goal changes, plans and their children, logs, progress, assessments, photos (rows and the Storage folder), favourites, grocery lists, AI conversations, weekly reports, notifications and their preferences, then `Users`, then the Supabase Auth user.
  - **Anonymized:** medical conditions, payments (provider and reversal references cleared, after unresolved deposits are resolved), subscriptions, usage events and appointments.
  - **Removed:** client assignments.
  - **Kept:** professional audit actor references (these block deletion with `blocking_retention_reference`), the request row without the user id, and backups.

## Automated evidence (2026-12-22)

- **Frontend: 73/73 passed** (`node --test`):
  - new `src/lib/deletionReauth.test.js` (12 tests):
    - Google success sends exactly one request with the fresh token;
    - Google cancellation, failure, a thrown error, a different account or a missing user id sends nothing;
    - the email/password flow still works;
    - a wrong or empty password sends nothing;
    - a server refusal is passed through;
    - only re-authentication adds `prompt=select_account`;
    - the wiring: no password field for Google, and the double-tap guard;
  - existing `deletionUi`, OAuth (`oauthAuthScreens`, `oauthCallback`, `oauthLinking`, `oauthPkce`, `oauthProviders`, `oauthSecurity`) and `authSession` tests.
- **Backend: 114/114 passed:**
  - `AccountDeletionControllerTests`, `DeletionServiceTests`, `DeletionPolicyTests`, `DeletionRulesTests`;
  - `DeletionLifecycleTests`, `DeletionFailureRecoveryTests`, `DeletionDatabaseTests` (SQL text, no connection);
  - `DeletionJwtPipelineTests`, `DeletionHostIdentityTests`, `DeletionCompletionEmailTests`, `DeletionProfessionalAuditTests`;
  - `BodyPhotoRetentionTests`, `AuthJourneyFr001Tests`.
- **`DeletionJwtPipelineTests`: 8/8**, including three added tests:
  - a fresh Google OAuth token creates a request (201);
  - a stale Google token is refused (401, no row);
  - a stale token plus a client "reauthenticated" header, query value and body is still refused (401, no row).
- **Build:** backend build 0 errors (the 5 existing warnings).
- **Test environment:** no PostgreSQL or User-Secrets tests were run.

## Live phone evidence (iPhone, isolated project)

| Check | Result |
|---|---|
| Email/password account (`fr060.regular@example.test`): deletion request with password re-confirmation | Passed: `Pending`, scheduled 30 days after the request |
| Account usable while pending | Passed |
| Pending request after an app restart | Passed (still shown) |
| Cancellation | Passed |
| Cancellation after an app restart | Passed (still cancelled) |
| Existing Google test account: dialog offers Google confirmation, no password field | Passed |
| Google re-confirmation created the deletion request | Passed |
| Cancellation of the Google-created request | Passed |
| Force-close and reopen Expo Go | Passed: still signed in; the request remained cancelled |

No request was left pending. Permanent processing was not enabled, no schedule was changed and no data was deleted.

## Limitations

1. **Permanent processing is not live-verified** (the exception above). Nothing has been permanently deleted.
2. **The 7-day reminder** is an in-app `Notifications` row that is written only while processing is enabled; it has never been seen live.
3. **Blocking access during `Processing`:** `DeletedAccountAccess` is not wired into the request pipeline. The account is removed on completion.
4. **Recent-sign-in window:** the server checks token freshness (`iat`, 5 minutes). A token from an automatic refresh within that window would also pass; the app always re-confirms before sending.
5. **`prompt=select_account`:** relies on Supabase forwarding it to Google; if it is not forwarded, the OAuth exchange is still fresh and server-checked.
6. **Mixed accounts:** an account with both a password and Google is asked for its password.
7. **`npm test` list:** `deletionReauth.test.js` is not registered in the `package.json` list (left untouched because it overlaps `stash@{0}`); run it directly with `node --test`.
8. **Untracked files:** `src/lib/deletionReauth.js` and `src/lib/deletionReauth.test.js` are untracked and uncommitted.
