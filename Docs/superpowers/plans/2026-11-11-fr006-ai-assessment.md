# FR-006 AI Assessment Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship modular body-assessment infrastructure and Expo UI with a simulated AI provider and real Supabase Storage uploads that fail clearly when Storage is unavailable—without activating real photo-based body analysis.

**Architecture:** `BodyAssessmentService` orchestrates user-scoped DB rows, `IBodyPhotoStorage` (Supabase, RLS via user JWT), and `IBodyAssessmentAiProvider` (simulated stub). Expo talks only to `/api/account/body-assessments*`. Identity and JWT come only from the authenticated request. FR-004 deletion paths stay untouched; permanent deletion stays off. No migrations, no shared DB data edits, no shared API restart in this pass.

**Tech Stack:** ASP.NET Core 9, EF Core / `IUserDatabase`, Expo Router, existing pastel UI tokens.

**Spec:** `docs/superpowers/specs/2026-11-11-fr006-ai-assessment-design.md`

---

## Hard constraints (every task)

- Preserve all existing FR-004 deletion and retention logic.
- Do **not** set `Deletion:PermanentProcessingEnabled` to true.
- Do **not** modify shared database data, apply migrations, or restart the shared API.
- Do **not** store body photos on local disk or report upload success when Storage failed.
- Do **not** put API keys or admin credentials in Expo or `appsettings.json`.
- Simulated AI must never inspect photos or invent body metrics, diagnoses, or appearance judgments.

---

## File map

| Path | Role |
| --- | --- |
| Create `Assessments/IBodyAssessmentAiProvider.cs` | AI provider contract + result DTO |
| Create `Assessments/SimulatedBodyAssessmentAiProvider.cs` | Fake provider (no bytes, labeled simulated) |
| Create `Assessments/BodyPhotoValidation.cs` | Format, size, magic-byte, view validation |
| Create `Assessments/IBodyPhotoStorage.cs` | Upload + delete contracts + failure codes |
| Create `Assessments/UnconfiguredBodyPhotoStorage.cs` | Fail-closed when Storage not usable |
| Create `Assessments/SupabaseBodyPhotoStorage.cs` | Upload/delete in `nutrition-photos` with user JWT |
| Create `Assessments/BodyAssessmentService.cs` | Orchestrator (ownership, orphan cleanup, replace order) |
| Create `Models/Account/BodyAssessmentDtos.cs` | Request/response DTOs (`isSimulated`, views, errors) |
| Create `Controllers/BodyAssessmentController.cs` | HTTP endpoints; token subject only |
| Modify `Program.cs` | DI registration only (no deletion flag changes) |
| Create `src/api/bodyAssessment.js` | Expo API client (no user id fields) |
| Create `src/app/assessment/index.js` | UI screen |
| Modify `src/app/profile/index.js` | Link to assessment |
| Create `SmartNutrition.Tests/BodyAssessmentTests.cs` | Provider, validation, storage, service, auth cases |
| Create `SmartNutrition.Tests/BodyAssessmentSecurityTests.cs` | Ownership / cross-user / unauthorized |
| Modify `Docs/implementation/configuration.md` | FR-006 Storage + privacy verification note |

**Do not modify:** FR-004 processor/inventory/retention behavior, FR-005 feature code, shared migrations, user secrets contents (except documenting required keys).

---

### Task 1: AI provider interface + simulated implementation (TDD)

**Files:**
- Create: `Assessments/IBodyAssessmentAiProvider.cs`
- Create: `Assessments/SimulatedBodyAssessmentAiProvider.cs`
- Create: `SmartNutrition.Tests/BodyAssessmentTests.cs`

- [x] **Step 1: Write failing tests** — summary always contains “simulated”; lists only view names passed in; provider API has no image-byte parameter; `IsSimulated` is true.

- [x] **Step 2: Implement** `SimulatedBodyAssessmentAiProvider` with fixed demonstration copy (not medical/nutritional analysis).

- [x] **Step 3: Run** `dotnet test --filter FullyQualifiedName~BodyAssessment` using `artifacts` output path so the live API dll is not locked.

---

### Task 2: Image validation helper (TDD)

**Files:**
- Create: `Assessments/BodyPhotoValidation.cs`
- Modify: `SmartNutrition.Tests/BodyAssessmentTests.cs`

**Rules:**
- Views: `Front` / `Side` / `Back` only.
- Content types: `image/jpeg`, `image/png`, `image/webp`.
- Extensions: `.jpg`, `.jpeg`, `.png`, `.webp`.
- Max size: **5 MiB**.
- Reject empty buffers; verify magic bytes match the declared type.

- [ ] **Step 1: Tests** — invalid view; wrong extension; oversized; empty; JPEG bytes labeled as PNG; valid JPEG/PNG/WebP samples (tiny fixtures in test project).

- [ ] **Step 2: Implement** `BodyPhotoValidation.TryValidate(...)` returning typed invalid reasons.

- [ ] **Step 3: Run** body-assessment tests.

---

### Task 3: Storage interface + unconfigured + Supabase upload/delete

**Files:**
- Create: `Assessments/IBodyPhotoStorage.cs`
- Create: `Assessments/UnconfiguredBodyPhotoStorage.cs`
- Create: `Assessments/SupabaseBodyPhotoStorage.cs`
- Reuse: `Data/MediaPathGuard.cs`, bucket `nutrition-photos`

- [ ] **Step 1: Tests** — unconfigured → `storage_unavailable`; paths must be `userId/filename` via `MediaPathGuard`; delete refuses non-owned paths.

- [ ] **Step 2: Implement upload**
  - Inputs: userId, **accessToken from authenticated request**, stream, content type, safe file name segment.
  - Path via `MediaPathGuard.BuildOwnedPath`.
  - Call Supabase Storage REST with the **user** bearer (RLS folder = `auth.uid()`).
  - Project URL from privileged project URL or JWT issuer host (extract shared helper if needed **without** changing deletion semantics).
  - Missing URL / DNS / non-success HTTP → storage unavailable.

- [ ] **Step 3: Implement delete** for a single owned path (used for orphan cleanup and post-commit replacement). Same token + ownership checks.

- [ ] **Step 4: `Program.cs` factory** — HTTPS project root → Supabase impl; else Unconfigured. No Expo keys.

---

### Task 4: BodyAssessmentService — ownership, orphan cleanup, replacement order

**Files:**
- Create: `Assessments/BodyAssessmentService.cs`
- Create: `Models/Account/BodyAssessmentDtos.cs`

**Outcomes:** Success, AccountMissing, NotFound, ForbiddenOrNotOwned (map to 404), InvalidPhoto, NoPhotosForAnalyze, StorageUnavailable, UserDbUnavailable, DatabaseFailed.

**Upload / replace algorithm (mandatory):**

1. Resolve assessment by id; require `UserID == tokenUserId` else NotFound.
2. Validate image (Task 2); on failure do not call Storage.
3. Upload to a **new** Storage path (never in-place overwrite of the old object).
4. If Storage fails → return StorageUnavailable; DB unchanged.
5. In DB transaction: insert new `MediaFile` or update the row for that assessment+view to the new path.
6. If DB commit fails after Storage success → **delete the new Storage object** (orphan cleanup); leave any previous row/object intact; return DatabaseFailed.
7. If DB commit succeeds and an **old** Storage path existed → delete the old object. If old delete fails, log warning; DB already points at the new path (prefer keeping the new photo; document this edge).
8. Never delete the previous photo before a successful DB commit.

**Analyze algorithm (mandatory):**

1. Ownership check.
2. If zero uploaded views for that assessment → NoPhotosForAnalyze (400).
3. Call simulated provider with view names only; persist `EstimateSummary`; return `isSimulated: true`.

- [ ] **Step 1: Write service tests with fakes** covering:
  - Invalid file / oversized / bad view (no storage call).
  - Storage failure → no DB row.
  - Storage success + DB failure → delete new object invoked; old path unchanged.
  - Replacement success → DB updated then old delete invoked.
  - Replacement upload failure → old path retained; old delete not invoked.
  - Cross-user assessment id → NotFound.
  - Analyze with 0 views → NoPhotosForAnalyze; with ≥1 → simulated summary only.

- [ ] **Step 2: Implement service** against `IUserDatabase` following deletion/profile patterns.

- [ ] **Step 3: Run** body-assessment tests.

---

### Task 5: API controller + security wiring

**Files:**
- Create: `Controllers/BodyAssessmentController.cs`
- Create: `SmartNutrition.Tests/BodyAssessmentSecurityTests.cs`
- Modify: `Program.cs` (register service + `IBodyAssessmentAiProvider` → Simulated)

- [ ] **Step 1: Endpoints** under `api/account/body-assessments`:
  - `POST /` create
  - `POST /{id}/photos` multipart
  - `POST /{id}/analyze`
  - `GET /latest`
  - `GET /{id}`
  - `[Authorize]`; user id and Storage JWT from `HttpContext` / bearer only—**never** from form/query/body user id fields.

- [ ] **Step 2: Map outcomes** to 400/404/503 with clear titles (Storage unavailable message user-friendly).

- [ ] **Step 3: Security tests** — missing auth; calling with another user’s assessment id does not return their data; analyze/upload require ownership.

- [ ] **Step 4: Build** to `artifacts` path only; do not restart shared API.

---

### Task 6: Supabase privacy verification (read-only)

**Files:**
- Modify: `Docs/implementation/configuration.md` (record verification result)
- Reference: `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`

- [ ] **Step 1: Read-only check** (when network allows): bucket `nutrition-photos` is private; policies match owner-folder insert/select/update/delete. Do **not** apply SQL or change shared data.

- [ ] **Step 2: If Supabase host is unreachable** — document “verification blocked (DNS/network)” and keep code aligned to the scripted private RLS contract; do not weaken privacy in code.

---

### Task 7: Expo API + assessment screen

**Files:**
- Create: `src/api/bodyAssessment.js`
- Create: `src/app/assessment/index.js`
- Modify: `src/app/profile/index.js` (link only)

- [ ] **Step 1: Client** — create, upload (`FormData` with `view` + `file`), analyze, getLatest/getById; surface server titles; no user id parameters.

- [ ] **Step 2: UI** — three views; validation/Storage errors; analyze disabled or error until ≥1 upload; simulated result banner; sample/non-personal image note.

- [ ] **Step 3: Profile** — navigate to `/assessment`.

---

### Task 8: Docs + full test pass

**Files:**
- Spec + this plan
- `Docs/implementation/configuration.md`

- [ ] **Step 1: Document** FR-006 Storage dependency, 5 MiB limit, simulated AI, privacy verification status.

- [ ] **Step 2: Run** `FullyQualifiedName~BodyAssessment` and `FullyQualifiedName~Deletion` tests (confirm FR-004 suite still green).

- [ ] **Step 3: Confirm** `appsettings.json` still has `PermanentProcessingEnabled: false`.

---

## Expanded test matrix

| Case | Expected |
| --- | --- |
| Invalid format / extension | 400; no Storage |
| Oversized (>5 MiB) | 400; no Storage |
| Empty file / bad magic bytes | 400; no Storage |
| Invalid view | 400; no Storage |
| Storage unavailable / unconfigured | 503; no MediaFiles row |
| Storage OK, DB insert fails | New object deleted; no row / old row kept |
| Replace: upload fails | Old object + old row kept |
| Replace: DB fails after new upload | New object deleted; old object + old row kept |
| Replace: success | DB points to new path; old object deleted after commit |
| No auth | 401 |
| Other user’s assessment id | 404 (or equivalent); no data leak |
| Analyze with 0 views | 400 |
| Analyze with ≥1 view | 200; `isSimulated: true`; no metrics from pixels |
| Path outside owner folder | Rejected by `MediaPathGuard` / storage |

---

## Acceptance checklist

- [ ] Frontend unchanged when swapping `IBodyAssessmentAiProvider`.
- [ ] Simulated provider never reads photos or invents body metrics/diagnoses.
- [ ] Results labeled simulated in API + UI.
- [ ] Image validation: formats, 5 MiB max, content/magic bytes, Front/Side/Back only.
- [ ] Orphan cleanup when DB fails after Storage success.
- [ ] Replacement: new upload → DB commit → then delete old; never delete old on failure.
- [ ] Analyze requires ≥1 uploaded view; returns simulated demonstration only.
- [ ] User id + JWT from authenticated request only; ownership on every endpoint.
- [ ] Privacy verification attempted/documented for private bucket + RLS.
- [ ] Storage private + user-scoped; fail closed when unavailable; no local disk store.
- [ ] FR-004 retention/deletion unchanged; permanent deletion still false.
- [ ] No shared DB migrations/data edits; no shared API restart.
- [ ] Expanded tests covering the matrix above.
- [ ] Keys backend-only.

## Explicitly deferred

- Real external AI model registration / “activating” real body-photo assessment.
- FR-007 save/delete photo UX.
- Enabling permanent deletion / live account wipe.
- Restarting the shared API / applying new shared migrations.
