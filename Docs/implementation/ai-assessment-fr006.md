# FR-006 — AI Assessment: real vision provider (evidence report)

**Status:** **CV** (2026-12-26): owner phone test on 2026-12-25 after AI credits were added; the assessment worked as expected with the real provider. The simulated provider remains the fallback. Earlier status: **P**. This report records the implementation and automated evidence. FR-006 is **not** marked CV until the provider is configured and the live checks below pass.
**Date:** 2026-12-22
**SRS:** v0.2 merged (2026-12-12), unchanged:
- System-level: "The system shall allow the user to upload multiple body photographs, such as front, side, and back views, and shall produce AI-based estimates related to body composition and visible physical characteristics."
- Acceptance criterion: "The user can upload the required images and receive an assessment containing the supported estimated body-composition information."
**Decision:** Option A approved (real external vision provider, simulated provider kept as the fallback).

## What changed

| File | Change |
|---|---|
| `Assessments/IBodyAssessmentAiProvider.cs` | The contract now carries the photos (`BodyAssessmentPhoto`: view, content type, bytes) and a structured `BodyAssessmentEstimate`. Adds `SendsPhotosToExternalProvider` and two exceptions: `…AnalysisUnavailableException` and `…AnalysisNotUsableException`. |
| `Assessments/OpenAiCompatibleBodyAssessmentAiProvider.cs` (new) | The real provider and `BodyAssessmentAnalysisOptions`. `BodyAssessmentEstimateParser` validates the model's answer and formats the stored summary. |
| `Assessments/SimulatedBodyAssessmentAiProvider.cs` | Unchanged behaviour; declares that it sends nothing externally. |
| `Assessments/BodyAssessmentService.cs` | `AnalyzeAsync` gains optional `accessToken` and `externalAiConsent` parameters, and the consent gate. It downloads the owner's photos and calls the provider **outside** the database transaction. It refuses to save if the photos changed meanwhile. Adds new outcomes and `DescribeProvider()`. |
| `Assessments/IBodyPhotoStorage.cs`, `SupabaseBodyPhotoStorage.cs` | Add `DownloadAsync`: the user's own JWT on `storage/v1/object/authenticated/nutrition-photos/{userId}/…`, owner path guard, 5 MB cap. The default implementation fails closed. |
| `Assessments/BodyPhotoValidation.cs` | `DetectContentType` (JPEG/PNG/WebP by file signature). |
| `Controllers/BodyAssessmentController.cs` | New `GET /api/account/body-assessments/provider`. `POST /{id}/analyze` takes `{ "externalAiConsent": bool }`. New responses: 409 for consent required or photos changed, 422 for not usable, 503 for unavailable. |
| `Models/Account/BodyAssessmentDtos.cs` | `BodyAssessmentAnalyzeRequest`, `BodyAssessmentProviderResponse`, `BodyAssessmentEstimateDto`, `BodyAssessmentViewQualityDto`; `Estimate` added to the analyze response. |
| `Program.cs` | `CreateBodyAssessmentAiProvider` replaces the fixed simulated registration. |
| `src/api/bodyAssessment.js` | `analyzeBodyAssessment(token, id, { externalAiConsent })` (120 s timeout, **no automatic retry**); `getBodyAssessmentProvider`. |
| `src/lib/bodyAssessmentAiUi.js` (new) | Provider mode, consent wording, button title and result view model. |
| `src/app/assessment/index.js` | Provider-aware banner, subtitle and button; the consent panel (`AiConsentPanel`); the result card (`AnalysisResult`) separating AI estimates from the simulated demo. |
| Tests | `SmartNutrition.Tests/BodyAssessmentAiFr006Tests.cs` (new), `src/lib/bodyAssessmentAiUi.test.js` (new). No existing test was changed. |

There are **no schema changes and no migrations**. The structured estimate is stored as a readable, qualified summary in the existing `BodyAssessments.EstimateSummary` (`text`) column.

## Provider architecture

**Selection** (`Program.CreateBodyAssessmentAiProvider`):

| `BodyAssessmentAnalysis:Enabled` | Endpoint + API key resolve? | Provider used |
|---|---|---|
| false (default) | — | `SimulatedBodyAssessmentAiProvider` |
| true | no | Simulated, plus a startup warning |
| true | yes | `OpenAiCompatibleBodyAssessmentAiProvider` |

**Credentials and model** are taken from the first setting that is present, in the existing secure configuration (User Secrets / environment). Nothing is hard-coded.
- Endpoint and API key: `BodyAssessmentAnalysis:*`, then `FoodPhotoAnalysis:*`, then `NutritionAssistant:*`.
- Model: `BodyAssessmentAnalysis:Model`, then the food photo default model (`AiModelCatalog.FoodPhotoDefaults`). **The model must support image input.**
- Optional: `TimeoutSeconds` (default 90) and `ProviderDisplayName` (default "OpenAI"; shown in the consent step).

**Reused infrastructure:**
- the OpenAI-compatible chat-completions vision pattern from FR-040 (`image_url` data URLs, `json_object` response format);
- the `NutritionAssistantUpstreamErrorParser` error parser;
- `OpenAiCompatibleFoodPhotoAnalysisProvider.IsQuotaExhausted`;
- `IHttpClientFactory`;
- the existing credential sections.

**Request** to the provider:
- the system prompt and rules;
- the views provided and missing;
- for each photo, a "View: Front/Side/Back" label followed by its image;
- `temperature 0.1`, `store: false`.

**The prompt requires:**
- no diagnosis or medical conditions, no attractiveness judgments, no identification, no guessing of age or ethnicity;
- body fat only as a range at least 4 points wide, else null;
- confidence "low" or "medium";
- per-view usability;
- `insufficient_images`, or `refused` (including when the person may be under 18).

**Validation** (`BodyAssessmentEstimateParser`) never invents values:
- Only `status` values `ok`, `insufficient_images` and `refused` are accepted; anything else is "unreadable" (503).
- A body-fat range is kept only when both values are numbers, 3 ≤ low, high ≤ 60, and 3 ≤ width ≤ 15; otherwise it is dropped and a limitation is added.
- Confidence is "medium" only if the model said medium **and** all three views were usable; otherwise "low". "high" is never shown.
- Text containing medical or diagnostic words or appearance judgments is removed. Texts are capped at 280 characters and lists at 6 items.
- `refused`, a provider `refusal`, `insufficient_images`, no usable view, or nothing supported at all → not usable (422). **Nothing is saved.**
- HTTP errors, timeouts, network errors, empty answers or unreadable JSON → unavailable (503). **Nothing is saved**, and there is no fallback to simulated text.
- A fixed limitation is always added: "AI visual estimate from photographs only. It is not a medical, clinical or laboratory measurement and may be inaccurate."

**Stored summary:**
- It begins "AI ESTIMATE — not a medical or laboratory measurement.", then the estimated body fat range (or "not estimated") with confidence, body composition notes, visible characteristics, the views analyzed and the limitations.
- It never contains "SIMULATED", so `IsSimulated` stays false for FR-007, FR-008 and the progress view.

## Privacy and consent

- **Consent is enforced by the server, per request, for the current wording.** With a real provider, `POST /analyze` needs `{ "externalAiConsent": true, "consentVersion": "fr006-consent-v3" }`. A missing consent, a missing version or any other version (older, newer, different case) returns 409, and the service **neither downloads the photos nor calls the provider** (tested). The version constant is `Assessments/BodyAssessmentConsent.cs`; the app's copy is `CONSENT_VERSION` in `src/lib/bodyAssessmentAiUi.js`, and a test keeps the two equal. Consent is not stored yet (see "Consent record (phase 2)") and must be given each time.
- **In the app:**
  - "Get AI estimate" only opens the consent panel.
  - Version history: `fr006-consent-v2` (first transparency wording) was never released or agreed to; `fr006-consent-v3` (2026-12-22) corrects the retention point so 30 days is the default, not a maximum. The server accepts v3 only.
  - The panel (wording version `fr006-consent-v3`) says that:
    - the Front, Side and Back photos are sent to the named provider (OpenAI), an external AI provider based in the United States, so they are transferred outside the user's country and processed by it;
    - SmartNutrition sends `store: false`, asking the provider not to store the response as application state, which **does not guarantee zero retention**: under the provider's standard API policy, inputs including photos may be retained in abuse-monitoring logs for up to 30 days **by default**; longer retention may apply in limited circumstances (legal requirements, safety investigations); images flagged by safety systems may be retained for manual review;
    - the result is approximate, may be inaccurate, and is not a medical, clinical or laboratory measurement or a diagnosis;
    - the keep or delete choice in SmartNutrition is unaffected;
    - "Don't send" sends nothing.
  - Provider name and country come from `BodyAssessmentAnalysis:ProviderDisplayName` and `:ProviderCountry` (default "the United States") via `GET /provider`.
  - **Retention wording checked (2026-12-22):** the project owner checked OpenAI's current API data-controls documentation. The 30-day abuse-monitoring default is confirmed; the policy also allows longer retention when required by law or reasonably necessary to protect OpenAI's services or others, and has an exception for image inputs flagged by safety systems. The wording therefore presents 30 days as the default, not a maximum. Re-check it if the provider, the account's data-retention terms or OpenAI's policy change.
  - Only "I agree, send my photos to OpenAI" sends consent, with the version. "Don't send" only closes the panel.
  - If the mode is unknown, the app asks for consent, and the server refuses without it anyway.
- **Photos are read only from the signed-in user's own Storage folder**, with their JWT (RLS) and the owner path guard. No service-role key is used. Another user gets 404 with nothing read or sent (tested).
- **No image data is logged.** No image bytes, base64, data URLs, Storage paths or API keys appear in logs; provider logs record only status, error type and code (tested). The API has no request-body logging middleware.
- **Cleanup warnings are redacted (2026-12-22).** The four photo-cleanup warnings in `BodyAssessmentService` no longer log `UserId` or the full `StoragePath` (which starts with the user ID). Where a cleanup row exists they log `AssessmentId` and `CleanupId`; otherwise `AssessmentId` and the generated object name (`front-<guid>.jpg`, via `StorageObjectName`). Cleanup behaviour, return values and the cleanup queue are unchanged (tested by `Cleanup_warnings_log_no_user_id_or_full_storage_path` and the existing orphan-cleanup test). Two non-cleanup warnings (photo DB remove failure, preview URL failure) still log `UserId` but no path; they were out of this phase's scope.
- **Provider storage:** `store: false` is sent. This is honoured by OpenAI chat completions; other OpenAI-compatible providers may ignore it, and each provider's own data-retention policy still applies.
- **The FR-007 retention policy is unchanged.** The keep or delete choice still applies after the assessment, and deleting photos keeps the estimate (tested).
- **One consent, one send:** the client never retries the analyze call automatically.

## Automated results (2026-12-22)

**Build:** test project build 0 errors, with the 5 existing warnings. The build used an in-repo, git-ignored folder, deleted afterwards. The running API's files were untouched.

**New backend class: `BodyAssessmentAiFr006Tests`, 26 tests, all passed:**

*Provider:*
- each view is sent with its own bytes and label, with `store: false`, the Bearer key and the model;
- missing views are named, and photos without bytes are never sent;
- structured parsing and a qualified summary;
- 7 cases where an unsupported body-fat value is dropped;
- medical or appearance wording is removed;
- confidence is capped;
- refusals and insufficient images;
- the provider `refusal` field;
- HTTP 500, quota exhausted, timeout, network error and unreadable answers, with no image data or key in the logs.

*Configuration:* simulated unless enabled **and** configured.

*Service:*
- declined consent → no download, no provider call, nothing saved;
- accepted consent → the owner's bytes are sent and a real estimate is saved;
- the simulated fallback needs no consent and reads no photos;
- another user → 404 with nothing read or sent;
- missing photos, storage down, a non-image object, a refusal or an unavailable provider → nothing saved;
- photos replaced during analysis → not saved;
- Supabase download uses the user's JWT on their own path only.

*FR-007 / FR-008:*
- retention is not offered before analysis;
- after analysis, comparison works with a real result next to an older simulated one;
- deleting photos keeps the estimate.

*Controller:*
- the provider endpoint;
- 409 without consent (no body, and false);
- 200 with consent;
- 422 and 503 mapping, with nothing saved.

**Backend regression, 183/183 passed** (all tests above included):
- `BodyAssessmentTests`, `BodyAssessmentSecurityTests`, `BodyAssessmentComparisonTests`, `BodyPhotoRetentionTests`;
- `ProgressPhotoServiceTests`, `FoodPhotoAnalysisServiceTests`, `AdminAiSettingsTests`, `DeletionLifecycleTests`, `ProgressAnalyticsServiceTests`.

**Frontend:**
- `bodyAssessmentAiUi.test.js` (7) plus the related body-photo, retention, upload and state tests: **32/32**;
- the full registered `npm test` list: **838/838**;
- `src/app/assessment/index.js` and `src/api/bodyAssessment.js` compile with `babel-preset-expo`.

**Fixed during testing:** an unknown `status` from the model was first reported as "insufficient images". It is now treated as an unreadable answer (503).

No test used a real photograph, the network, Supabase or a database server.

## Remaining limitations

1. **No live call has been made.** There is no evidence yet against a real provider or real photographs.
2. **Estimate quality depends on the model.** It is a visual estimate, not validated against any measurement, and the provider may refuse some photos (for example minimal clothing).
3. **After a reload, only the saved summary text is shown.** The structured fields are returned only in the analyze response; there is no structured column.
4. **FR-008 compares the two summaries side by side.** There are no numeric differences, and its existing limitation notice remains accurate.
5. **External data processing:** `store: false` is a request to the provider, not a guarantee from SmartNutrition; the provider's retention policy applies.
6. **Consent is per analysis** and is not yet stored as a record. The phase-2 schema is prepared but not applied (below).
7. **Cost:** each analysis is a paid vision call with up to three images, and there is no usage limit for body assessments.
8. **Untracked files:** `bodyAssessmentAiUi.test.js` is not in the `package.json` `npm test` list (that file overlaps `stash@{0}`); run it with `node --test`. The new files are untracked and uncommitted.

## Consent record (phase 2) — prepared, NOT executed

Design approved 2026-12-22; nothing has been run against any database.

- **Columns:** `public."BodyAssessments"."AiConsentGrantedAt"` (`timestamptz NULL`) and `"AiConsentVersion"` (`text NULL`), with `CK_BodyAssessments_AiConsent` (both set or both NULL; version 1–64 characters). Existing per-row RLS covers them; FR-004 deletes them with the row.
- **Prepared files:** `Scripts/ApplyBodyAssessmentAiConsent.sql` and `Scripts/RollbackBodyAssessmentAiConsent.sql` (isolated project `oyfkgluxjnflnppkijyb` only, one transaction, idempotent, existing rows checked unchanged; rollback refuses while consent records exist).
- **Deliberately not done yet:** no entity property, no EF mapping, no EF migration or snapshot change. Mapping the columns would make every `BodyAssessments` query (FR-006, FR-007, FR-008, progress analytics, FR-004 cleanup) fail until the columns exist, so the running API does not depend on them.
- **Phase 2, after separate approval:** apply the script to the isolated project; then add the two properties, the model configuration, an EF migration matching the script and the snapshot; write the record in its own transaction just before the photos are downloaded and sent; add tests; rebuild and restart the API.

## Configuration needed (manual)

1. **Choose a vision-capable model** and confirm an API key with credits is available to the API process. The existing `FoodPhotoAnalysis` / `NutritionAssistant` credentials are reused if present.
2. **Enable it for one API run only**, without editing files, by setting these environment variables before starting the API:
   - `BodyAssessmentAnalysis__Enabled=true`
   - optionally `BodyAssessmentAnalysis__Model=<vision model>`
   - optionally `BodyAssessmentAnalysis__ProviderDisplayName=OpenAI`

   Alternatively, put them in User Secrets (Development only). Do not put keys in `.env` or the Expo app.
3. **Restart the API** on this build. The running API is still on the earlier build and is in simulated mode.

## Live verification steps (after configuration)

Use photographs of a **consenting adult team member in fitted clothing**, or licensed sample images. **Never** use real user photos. Use the existing test account.

1. **Mode:** open AI Assessment. The banner reads "AI estimate, not a medical measurement" and the button "Get AI estimate". Optionally, `GET /api/account/body-assessments/provider` returns `External`.
2. Upload Front, Side and Back.
3. **Decline:** tap "Get AI estimate" and the consent panel appears; tap "Don't send". Nothing is shown as analyzed, and the provider dashboard and API log show no request.
4. **Accept:** tap "Get AI estimate", then "I agree, send my photos". "Analyzing…" appears. The result card is headed "AI estimate (not a medical measurement)" and shows a body-fat range or "not estimated", confidence, notes, characteristics and limitations.
5. **Unsuitable photo:** replace one view with a photo of a wall or an empty room and run again (with consent). Expect a "not assessed" note or the "photos could not be assessed…" message, with nothing saved.
6. **Reload:** leave and reopen the screen. The stored summary shows under the AI heading, not "Simulated".
7. **FR-007:** choose Keep or Delete, and confirm that deleting photos keeps the estimate.
8. **FR-008:** Compare scans shows the AI summary next to an earlier assessment.
9. **Fallback:** restart the API without the variable. The banner and button return to the simulated demo, and analysis needs no consent.
10. **Logs:** the API log contains no image data, data URLs or keys.

**Evidence to capture:** screenshots for steps 1, 3, 4, 5, 6 and 9, and the provider usage entry for step 4.
