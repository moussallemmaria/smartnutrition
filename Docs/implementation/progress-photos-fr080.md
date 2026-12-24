# FR-080 — Progress Photos

**Status: CV (complete and verified, isolated prototype scope; owner-accepted verification exception).** Closed 2026-12-22.
- **Done:** the backend, the frontend and targeted automated tests are finished and pass.
- **Live checks:** items 1–8 passed on the phone against the isolated API on 2026-12-22. That covers upload, gallery, viewing, comparison, deletion, validation and access restrictions.
- **Owner-accepted exception (2026-12-22):** item 9 (existing body-assessment behaviour unchanged) is **NOT VERIFIABLE**, not passed and not failed. No body assessment or assessment photo existed on the test account. The project owner explicitly accepted this as a verification exception for closure (see "Closure review"). Automated body-assessment tests are supporting evidence only, not live verification.
- **Not committed:** commits need owner approval.

**SRS (Should):** a Regular User can save, organise, view and compare their progress photos.

## Scope and design

- **Storage, with no schema or storage change:**
  - Photos are rows in the existing `MediaFiles` table, with `MediaType = 'ProgressPhoto'`. That type is already allowed by `CK_MediaFiles_MediaType` and `DomainRules.MediaTypes`.
  - Those rows have no `BodyAssessmentID`, `ProgressRecordID` or `BodyView`.
  - The bytes go to the existing **private** `nutrition-photos` bucket, under `{userId}/progress-{guid}.{jpg|png|webp}`.
  - Uploads use the existing `IBodyPhotoStorage` with the user's own JWT, so the existing Storage RLS applies (the folder must equal `auth.uid()`).
  - No new table, migration, bucket or policy.
- **Owner:**
  - The owner is always the token's user. No user id is read from the request.
  - Every query runs on the user-scoped database (RLS `media_own`) and also filters by that user and by `ProgressPhoto`.
  - Another user's photo, or a body or food photo, answers **404**.
  - Regular Users only. Other roles get **403**.
- **Privacy:**
  - The API returns only short-lived **signed URLs** (15 minutes). It never returns a public URL or the storage path.
  - If signing fails, the photo is listed without a preview.
- **Image rules:** the existing photo rules (`FoodPhotoValidation`, the same as for body photos): JPEG, PNG or WebP, at most 5 MB, and the file content must match the type. Empty files are refused.
- **Limit:** up to 100 saved photos (409 once the limit is reached).
- **Failure handling:**
  - Upload stores the object first, then the row. If storage fails, nothing is saved. If the row fails, the uploaded object is deleted again.
  - Delete removes the private object first (an object that is already gone counts as removed), then the row. If storage cannot be reached, nothing is removed and the user can retry.
- **FR-006/007 are untouched:**
  - Body-assessment photos, their retention choice, cleanup queue and Progress history are not changed.
  - Body-assessment queries filter on `BodyView`/`BodyAssessmentID`. Progress-photo queries require both to be null.
- **No AI analysis and no body measurements.** This is personal tracking and comparison only.

## API (`[Authorize]`, `api/account/progress-photos`)

| Method | Path | Result |
|---|---|---|
| GET | `/` | 200 `{ photos: [{ photoId, createdAt, url, urlExpiresAt }], maxPhotos }`, newest first (at most 100) |
| POST | `/` (multipart field `photo`) | 201 the saved photo · 400 invalid image · 409 limit · 503 storage unavailable |
| DELETE | `/{photoId}` | 200 · 404 not yours or not found · 503 storage unavailable (nothing removed) |

401 without a token; 403 for non-Regular roles; 503 when the user database is unavailable.

## Frontend

- **Entry point:** Progress screen → a "Progress photos" row under the goal hero opens `/progress-photos`.
- **Adding a photo:** **Take photo** (camera) or **Choose photo** (library). This reuses the FR-024 picker helpers and the multipart pattern (expo-file-system `File` + `expo/fetch`; a browser `File` on web). "Saving your photo…" shows while it uploads, then the gallery refreshes.
- **Gallery:**
  - Newest first, with the date under each thumbnail.
  - Pull to refresh.
  - Loading, error (with Try again), empty and no-preview states.
- **Viewer:** a full photo with its date, and **Delete photo**, which leads to an in-screen confirm step ("Delete this progress photo?" with Cancel or Delete). After deleting, the gallery refreshes.
- **Compare** (shown with at least 2 photos):
  - Tap two photos (a third tap replaces the older choice).
  - The two appear side by side as **Before** and **After**, earlier on the left, each with its date, plus "N days apart" or "Same day".
- **Permissions:** if camera or library access is denied, a message says how to allow it. Unsupported files show a message.

## Files

| Area | File | Change |
|---|---|---|
| Backend | `Progress/ProgressPhotoService.cs` | New: list, upload, delete; validation, ownership, limit, storage ordering |
| Backend | `Controllers/ProgressPhotosController.cs` | New: GET/POST/DELETE, 400/401/403/404/409/503 |
| Backend | `Program.cs` | One DI line (`ProgressPhotoService`) |
| Tests | `SmartNutrition.Tests/ProgressPhotoServiceTests.cs` | New, 16 tests |
| Frontend | `src/lib/progressPhotosUi.js` | New pure helpers: ordering, dates, selection, comparison, states, messages |
| Frontend | `src/api/progressPhotos.js` | New: list, upload (multipart), delete |
| Frontend | `src/app/progress-photos/index.js` | New screen: gallery, viewer, delete confirm, compare |
| Frontend | `src/app/progress/index.js` | "Progress photos" link row |
| Tests | `src/lib/progressPhotosUi.test.js` | New, 8 tests; registered in `package.json` `npm test` |

## Verification (2026-12-22)

| Check | Result |
|---|---|
| `ProgressPhotoServiceTests`: a valid upload is stored privately under the owner, the response carries no storage path; invalid type, mismatched content, empty and over-5-MB files are refused with nothing stored; storage failure and row failure leave nothing behind; the list holds only the user's own progress photos, newest first (body, food and other users' photos excluded); a failed signed URL means no preview; delete removes the object and then the row; a storage delete failure keeps the row; another user's, body and food photos cannot be deleted (404); only Regular Users; the 100-photo limit; the controller takes the owner only from the token | 16/16 |
| Regression: `ProgressAnalyticsServiceTests`, `BodyAssessmentServiceTests`, `FoodPhotoAnalysisServiceTests` (with the new class) | 62/62 |
| Regression: `BodyAssessmentTests`, `BodyPhotoRetentionTests`, `BodyAssessmentSecurityTests` | 42/42 |
| Frontend: `progressPhotosUi`, `mainAppLock`, `progressUi`, `progressVisualization`, `foodPhotoPick`, `foodPhotoUpload` | 53/53 |
| Babel syntax check of the 4 changed or new JS files | Pass |
| Backend build (`--artifacts-path`, temporary folder deleted afterwards) | 0 errors |

No full suites were run. `FoodPhotoConfirmConcurrencyPostgresTests` and `PaymentConfirmationEmailUserSecretsTests` were not run. No database or Storage was contacted, and nothing was migrated or written.

## Limitations

- **Owner-only:** an assigned dietitian could already read a client's `MediaFiles` rows and bucket objects under the existing RLS (`media_dietitian_read`, `nutrition_photos_select`), but FR-080 shows no dietitian view. Progress photos appear only to their owner.
- **No pagination:** the list returns at most 100 photos, which matches the save limit.
- **Signed URLs expire after 15 minutes:** refresh the list (pull down) if a preview stops loading.
- **No note or tag per photo:** photos are organised by their creation date only.
- **Account deletion:** this already removes `MediaFiles` rows (`AccountCleanup`/`DeletionSql`). How the existing account-deletion path handles bucket objects is unchanged by FR-080.

## Live verification (owner-confirmed, isolated API, phone, 2026-12-22)

### Passed

| # | Check | Result |
|---|---|---|
| 1 | **Add from the library:** the Progress photos screen opens, and uploading a photo from the phone gallery succeeds | Passed |
| 2 | **Add from the camera:** taking and uploading a photo succeeds; photos appear with correct dates, newest first | Passed |
| 3 | **View:** full-size viewing | Passed |
| 4 | **Compare:** two photos side by side. The earlier one is on the left as Before and the newer one on the right as After; dates and the days-between gap are correct; a third selection replaces the older choice | Passed |
| 5 | **Delete:** Cancel keeps the photo; confirming removes it; it stays gone after reopening the gallery | Passed |
| 6 | **Refused files:** an unsupported file type is rejected with a clear error and not saved; an image over 5 MB is rejected and not saved | Passed |
| 7 | **Other user:** a different Regular User cannot see the first user's photos | Passed |
| 8 | **Other roles:** access is refused for a Dietitian, a Clinic Administrator and a System Administrator | Passed |

### Not verifiable

| # | Check | Status |
|---|---|---|
| 9 | Existing body-assessment photos, their retention choice and Progress history behave as before | **NOT VERIFIABLE**, not failed and not passed. Progress Details showed no body assessments in the selected seven-day window, and Compare Scans had no completed assessments to select. The account had no existing body-assessment history or assessment photo to use for a preservation test. No artificial assessment records were created and no new AI assessment was triggered just to make test data. |
| 10 | Optional read-only database check of the new rows | Not run (optional; not a blocker) |

**Automated coverage of item 9 (not live verification):**
- The FR-006/007 regression classes pass: `BodyAssessmentTests`, `BodyPhotoRetentionTests` and `BodyAssessmentSecurityTests` (42/42), and `ProgressAnalyticsServiceTests` and `BodyAssessmentServiceTests` within 62/62.
- `ProgressPhotoServiceTests` shows that body photos are neither listed nor deletable as progress photos.
- FR-080 changed no body-assessment source file. It added new files, plus one DI line in `Program.cs` and a link row in `src/app/progress/index.js`.

## Closure review (2026-12-22)

- **SRS FR-080 (Should):**
  - Acceptance criterion: "The user can save, view, and compare eligible progress photos." It **passed live** (items 1–5).
  - The privacy and access checks (6–8) also passed live.
- **Item 9:** a non-interference regression check that this document listed among the checks needed for CV. It is not an SRS acceptance criterion.
- **Convention:** in this project, an FR closes with a listed check unverified only on the owner's explicit acceptance of that exception (FR-075, FR-077, FR-079). It is not assumed.
- **Earlier decision (2026-12-22, before the acceptance):** FR-080 stayed IT, because no owner acceptance was recorded.
- **Decision (2026-12-22): FR-080 moved IT → CV for the isolated prototype scope**, on the project owner's explicit acceptance.

**Owner-accepted exception (recorded 2026-12-22):** the project owner explicitly accepted the body-assessment preservation check (item 9) as a verification exception for FR-080.
- **Not an SRS criterion:** it was an additional regression check, not an original SRS acceptance criterion.
- **No data available:** the test account had no existing completed body assessments or retained assessment photos. Progress Details and Compare Scans confirmed that no assessment data was available.
- **No data manufactured:** no artificial assessment data was created, and no new AI assessment was triggered.
- **Status of item 9:** **NOT VERIFIABLE**, not PASSED and not FAILED.
- **Supporting evidence only:** the automated body-assessment tests listed above. This is not live verification.
- **Follow-up:** item 9 can still be checked live, and recorded, on an account that already has a body assessment with retained photos.

## Live phone checks planned (original list, isolated API)

The running API must be restarted on the FR-080 build first, otherwise the route returns 404.

1. **Add from the library:** Progress → Progress photos shows the empty state, then Choose photo adds a JPEG, which appears with today's date after "Saving your photo…".
2. **Add from the camera:** Take photo adds a second photo, and the gallery is newest first.
3. **View:** tap a photo, and it opens full size with its date.
4. **Compare:** select two photos; Before is on the left with the earlier date, and the gap label is correct.
5. **Delete:** Delete photo, then Cancel keeps the photo; Delete photo, then Delete removes it and the gallery refreshes. Reopen the screen to confirm it is still gone.
6. **Refused file:** a non-image or an over-5-MB photo gives a clear message and saves nothing.
7. **Other user:** another Regular User sees none of the first user's photos.
8. **No access for other roles:** a Dietitian, a Clinic Administrator or a System Administrator does not get the feature (403 message).
9. **Body assessment unchanged:** the body-assessment photos and their retention choice behave as before, and Progress history is unchanged.
10. **Optional, read-only database check:** the new rows have `MediaType = 'ProgressPhoto'`, a null `BodyView` and `BodyAssessmentID`, and a path under the owner's folder.

## iPhone library photos (fixed 2026-12-24)

Photos chosen from an iPhone library were uploaded as HEIC and refused with 400. The screen now passes `preferredAssetRepresentationMode: Compatible`, like the food-photo screen. Found and confirmed on an iPhone by Maria: refused before the fix; saved, viewed and deleted after it. A test in `progressPhotosUi.test.js` checks that the setting stays. The camera path is unchanged and was not retested. Status unchanged (CV).
