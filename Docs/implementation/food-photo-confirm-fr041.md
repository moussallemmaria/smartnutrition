# FR-041 — Confirmation (food photo → daily log)

**SRS:** Desktop detailed tables — Confirmation (Must).  
**AC:** An analyzed food is not added to the daily record until the user confirms it.  
**Status:** Complete and verified (including concurrency + quantity hardening).  
**Owner-accepted verification exception (2026-12-23):** `UX_FoodPhotoAnalyses_FoodLog` was applied and verified on the isolated project (unique, valid, predicate `"FoodLogID" IS NOT NULL`; 0 duplicates). Earlier concurrency evidence exists from the `FoodPhotoConfirmConcurrencyPostgresTests` run against the shared project. The isolated-project concurrency suite could **not** run: the isolated pooler connection was refused by the existing test safety guard (it cannot read the pooler username at connection time; the guard was intentionally left unchanged), and the direct host `db.oyfkgluxjnflnppkijyb.supabase.co` resolves only to IPv6 while this PC has no IPv6 internet route (one attempt, all 5 tests failed at connection; 0 test records created). **No isolated concurrency test is claimed as passed**, and no further attempts are authorized. The project owner accepts this verification limitation; the SRS wording and the CV status are unchanged.  
**Related:** FR-040 analyze-only creates `PendingConfirmation` without a `FoodLog`. FR-042 correction edits pending items before confirm — see `food-photo-correct-fr042.md`.

## Behavior

1. User reviews a pending analysis (`GET .../food-photo-analyses/{id}`).
2. User confirms (`POST .../food-photo-analyses/{id}/confirm`).
3. In one user-scoped DB transaction the service:
   - On PostgreSQL, locks the analysis row with `SELECT … FOR UPDATE` (multi-instance safe).
   - Rejects confirmation when any item lacks a valid positive `QuantityGrams` (no invented `1 g`).
   - Creates one `FoodLogs` row (`Source = AI`, `ConfirmedByUser = true`).
   - Creates matching `FoodLogItems` from analysis items (preserving AI grams).
   - Sets analysis `Status = Confirmed`, `FoodLogID`, `ConfirmedAt`.
   - Links each `FoodPhotoAnalysisItems.FoodLogItemID`.
4. Repeat confirm is **idempotent** (returns the existing confirmed analysis; no duplicate logs).
5. Concurrent confirms for the same analysis serialize on the row lock; the loser resolves to the confirmed result. Unique-violation recovery on `UX_FoodPhotoAnalyses_FoodLog` / `UX_FoodPhotoAnalysisItems_FoodLogItem` is a second line of defense.
6. Ownership: another user’s analysis ID returns **404**.
7. Discarded / non-pending / empty-item / invalid-quantity analyses return **400**. Failed quantity validation leaves the analysis `PendingConfirmation` with no FoodLog rows.
8. Analyze alone never creates a `FoodLog` and never invents grams (FR-040 preserved).

`ConsumedAt` on the FoodLog uses the analysis `CreatedAt` (photo time).

## Quantity accuracy

- Valid positive AI grams are rounded to 2 dp and written to FoodLog / FoodLogItems unchanged in meaning.
- Missing, zero, or negative grams are **not** coerced to `1 g`.
- Confirmation refuses with a clear message when grams are still missing; users can set grams via FR-042 correction before confirm.
- UI disables confirm and shows a portion-size hint when any item lacks valid grams (`hasValidConfirmableQuantities`).

## API

| Method | Path | Notes |
|---|---|---|
| POST | `/api/account/food-photo-analyses/{analysisId}/confirm` | JWT subject; 200 + analysis DTO; 400/404/503 |

Response includes `status`, `confirmedAt`, `foodLogId`, and per-item `foodLogItemId` when confirmed.

## App

- Screen: `src/app/food-photo/index.js`
- Confirm button only when `PendingConfirmation`, items exist, and every item has valid positive grams
- Busy guard prevents double submit; server still enforces concurrency
- On success: `invalidateUserData()` refreshes sync/nutrition caches
- Missing portion: hint text from `describeConfirmState`

## Database

Uses existing schema and checks:

- `CK_FoodPhotoAnalyses_Confirmed`
- `CK_FoodLogs_AiConfirmed` (`Source = AI` ⇒ `ConfirmedByUser`)
- `CK_FoodLogItems_Quantity` / `CK_FoodLogs_Quantity` (`QuantityGrams` > 0)
- `CK_FoodPhotoAnalysisItems_Quantity` (null or > 0)
- `UX_FoodPhotoAnalysisItems_FoodLogItem`
- **`UX_FoodPhotoAnalyses_FoodLog`** — filtered unique index on `FoodLogID` where not null (at most one analysis per FoodLog)

**EF migration:** `20261203210000_AddFoodPhotoAnalysisFoodLogUniqueIndex`  
**Companion SQL:** `Scripts/ApplyFoodPhotoAnalysisFoodLogUnique.sql` (idempotent; aborts if duplicate FoodLogID references exist)  
**`TargetMigration` unchanged:** `20261114105432_AddMealCatalogSeed` — `migrate-database` does not auto-apply this index; production receives the companion SQL under FR-041 approval.

**Production (`punnhqbwgvprdjrvtwpf`):** duplicate `FoodLogID` check returned 0; companion SQL applied; `UX_FoodPhotoAnalyses_FoodLog` present (verified by `FoodPhotoConfirmConcurrencyPostgresTests.Production_project_has_no_foodlog_duplicates_and_unique_index`).

*2026-12-23 (isolated project):* `Scripts/ApplyFoodPhotoAnalysisFoodLogUnique.sql` was applied once to the isolated project (`oyfkgluxjnflnppkijyb`) with owner approval, after a read-only check found 0 duplicate `FoodLogID` references (0 analyses). Verified afterwards: `UX_FoodPhotoAnalyses_FoodLog` exists, unique, valid and ready, with predicate `"FoodLogID" IS NOT NULL`. The PostgreSQL concurrency suite has **not** been run against the isolated project: it reads its connection from User Secrets (the shared project, refused by the test guard), so running it on the isolated project needs a test-code change that awaits separate approval.

## Concurrency model

| Layer | Mechanism |
|---|---|
| Transaction | User-scoped Npgsql transaction; uncommitted work rolls back on dispose |
| Row lock | `FOR UPDATE` on the owned `FoodPhotoAnalyses` row |
| Uniqueness | `UX_FoodPhotoAnalyses_FoodLog` + existing item→FoodLogItem unique |
| Idempotent read | Confirmed + FoodLogID ⇒ return existing response |
| Unique race recovery | On 23505 for the unique indexes, re-read and return confirmed result |

In-process locks alone are not relied on; the guarantee holds across API instances sharing PostgreSQL.

## Tests

- `SmartNutrition.Tests/FoodPhotoAnalysisServiceTests.cs` — confirm, idempotent, ownership, discarded/empty, quantity reject/preserve, analyze-null-grams, analyze-without-log
- `SmartNutrition.Tests/FoodPhotoConfirmConcurrencyPostgresTests.cs` — simultaneous confirms on real Npgsql, ownership, repeated confirm, invalid quantity rollback, production unique-index apply/verify against `punnhqbwgvprdjrvtwpf`
- `src/lib/foodPhotoUi.test.js` — `canConfirm` / missing-portion UI / link fields

## Limitations

- When grams are missing, use FR-042 correction (or re-analyze) before confirm.
- SQLite/InMemory unit tests cannot reproduce `FOR UPDATE` races; concurrency coverage is the PostgreSQL suite.
- Nutrition macros from the AI are stored as returned; they are not re-scaled when grams are present.
