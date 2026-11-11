# FR-006 AI Assessment — Design

**Status:** Approved direction (Approach A); plan amended 2026-11-11 for validation, orphan cleanup, replacement order, security verification, and expanded tests  
**Date:** 2026-11-11  

## Goal

Let a signed-in user start a body-assessment session, upload Front / Side / Back photos to private Supabase Storage, and receive a **clearly labeled simulated demonstration result**. A real AI provider can replace the stub later without changing the Expo UI or the HTTP contract.

## Non-goals

- No real body-composition estimates, weight predictions, diagnoses, or appearance judgments from photos.
- No local disk storage of body photos.
- No fake upload success when Storage is unavailable.
- No enabling `Deletion:PermanentProcessingEnabled`.
- No shared-database data edits or migrations for this pass (schema already has `BodyAssessments` / `MediaFiles`).
- No applying migrations or restarting the shared API in this pass.
- No FR-007 retention UX beyond keeping `PhotoRetentionChoice` on the entity (default unchanged).
- Personalized nutrition advice continues to come from profile / questionnaires (FR-005 path), not from photo evaluation.

## Existing anchors

- Entities: `BodyAssessment` (`EstimateSummary`, `PhotoRetentionChoice`), `MediaFile` (`BodyView` Front/Side/Back, `MediaType` BodyPhoto), path rules in `MediaPathGuard` and bucket `nutrition-photos`.
- Storage RLS already drafted in `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` (private bucket, folder = `auth.uid()`).
- FR-004 already deletes `MediaFiles`, `BodyAssessments`, and `nutrition-photos/{userId}/` when permanent processing runs.
- API style: `[Authorize]` controllers + `IUserDatabase` services (see `AccountDeletionController` / `DeletionService`).
- Expo: auth + profile only; pastel UI in `src/components/ui.js` and `src/theme.js`.

## Architecture

```
Expo UI  →  /api/account/body-assessments*  →  BodyAssessmentService
                                              ├─ IBodyPhotoStorage (Supabase or Unconfigured)
                                              └─ IBodyAssessmentAiProvider (Simulated now; real later)
```

Identity comes only from the validated access token (`sub` / claims). Controllers never accept a client-supplied user id.

### Interfaces

1. **`IBodyAssessmentAiProvider`**
   - Input: assessment id, user id, list of uploaded view names (not image bytes).
   - Output: simulated text summary + `IsSimulated = true`.
   - Contract: must not accept or read photo bytes in the simulated implementation.

2. **`IBodyPhotoStorage`**
   - Upload / delete objects in `nutrition-photos` at paths from `MediaPathGuard.BuildOwnedPath(userId, fileName)`.
   - Upload uses the caller’s Supabase access token so Storage RLS enforces user scope.
   - Project URL from config / JWT issuer host.
   - Unconfigured or transport failure → typed failure, never a silent success.
   - Delete is used only after a successful DB replacement commit (see replacement rules).

3. **`BodyAssessmentService`**
   - Create assessment row (user-scoped DB); ownership = token user.
   - Upload photo: validate → Storage upload to a **new** object path → DB insert/update → only then delete previous object (if any).
   - If Storage succeeds and DB insert fails → delete the new object (orphan cleanup).
   - Analyze: require ownership and **at least one** uploaded view; call simulated provider with view names only; persist labeled summary.
   - Get latest / get by id: ownership checks on every read.

### Image validation

| Rule | Value |
| --- | --- |
| Views | Exactly `Front`, `Side`, or `Back` (`DomainRules.BodyViews`) |
| Formats | `image/jpeg`, `image/png`, `image/webp` (extensions `.jpg` / `.jpeg` / `.png` / `.webp`) |
| Max size | 5 MiB (5 × 1024 × 1024 bytes) |
| Content | Reject empty files; verify magic bytes / image header match declared type (not extension alone) |

Invalid input → 400 with a clear title; no Storage call.

### Upload and replacement rules

1. **First upload for a view:** validate → upload new object → insert `MediaFiles`. On DB failure after Storage success → delete the new object.
2. **Replace existing view:** validate → upload to a **new** path (do not overwrite in place) → update/insert `MediaFiles` to the new path in one DB commit → **only then** delete the previous Storage object. If upload or DB fails, leave the previous photo and DB row unchanged.
3. Never delete the existing photo when replacement fails.
4. Never report upload success if Storage failed.

### Security verification (implementation checklist)

- Confirm bucket `nutrition-photos` is **private** (`public = false`) and RLS policies from `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` are the intended contract (select/insert/update/delete limited to folder `auth.uid()`).
- If live verification against the shared project is impossible (e.g. DNS down), document the check as blocked and still implement code to the scripted contract; do not fake privacy.
- Every endpoint: `[Authorize]`; assessment `UserID` must equal token subject; JWT for Storage from the authenticated request, never from the body.
- No AI or admin keys in Expo or `appsettings.json`.

### HTTP API

| Method | Path | Behavior |
| --- | --- | --- |
| `POST` | `/api/account/body-assessments` | Create empty assessment for token user |
| `POST` | `/api/account/body-assessments/{id}/photos` | Multipart `view` + `file`; validation + Storage + DB rules above |
| `POST` | `/api/account/body-assessments/{id}/analyze` | Requires ≥1 uploaded view; simulated result only |
| `GET` | `/api/account/body-assessments/latest` | Latest owned assessment + views |
| `GET` | `/api/account/body-assessments/{id}` | Owned assessment only (404 otherwise) |

Errors: 401 unauthenticated; 403 wrong role if applicable; 404 unknown or non-owned assessment; 400 invalid view/file; 503 Storage unavailable / user DB unavailable.

### Simulated result content

Fixed demonstration copy that:

- States this is a **simulated demonstration**, not a genuine AI assessment.
- Lists which views were received (by name only).
- States photos were **not** medically or nutritionally analyzed.
- Points users to profile / questionnaire-based nutrition guidance for personalization.

### Expo UI

- New route (e.g. `src/app/assessment/index.js`) linked from profile.
- Three view slots + note that non-personal sample images may be used for UI testing.
- Upload and analyze actions; banner for Storage / validation errors; result panel with simulated labeling.
- API module `src/api/bodyAssessment.js` — no AI keys; no user id fields in requests.

### FR-004

Unchanged. New photos use the same bucket/path conventions already covered by deletion inventory and storage cleanup. Do not enable permanent deletion.

### Configuration

- No new secrets in `appsettings.json`.
- Storage upload needs reachable Supabase Storage + user JWT; if missing/unreachable, UI shows a clear error.
- Future real AI keys stay in user secrets / host env only.

## Testing

Cover at least:

- Simulated provider: no byte input; always labeled simulated.
- Invalid format, oversized file, empty file, mismatched magic bytes, invalid view.
- Storage unconfigured / unreachable → fail closed.
- Storage success + DB failure → new object deleted (orphan cleanup); no `MediaFiles` row.
- Replacement: DB/upload failure leaves old object and old row; success updates DB then deletes old object.
- Unauthorized (no token); cross-user access to another user’s assessment id → 404/403.
- Analyze with zero views → 400; with ≥1 view → simulated only.
- Path ownership via `MediaPathGuard`.

No live shared DB destructive writes; no enabling permanent deletion; no migrations; no shared API restart in this pass.
