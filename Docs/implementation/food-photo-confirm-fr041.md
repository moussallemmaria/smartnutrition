# FR-041 — Confirmation (food photo → daily log)

**SRS:** Desktop detailed tables — Confirmation (Must).  
**AC:** An analyzed food is not added to the daily record until the user confirms it.  
**Related:** FR-040 analyze-only creates `PendingConfirmation` without a `FoodLog`. FR-042 (edit before confirm) is separate and not implemented here.

## Behavior

1. User reviews a pending analysis (`GET .../food-photo-analyses/{id}`).
2. User confirms (`POST .../food-photo-analyses/{id}/confirm`).
3. In one user-scoped DB transaction the service:
   - Creates one `FoodLogs` row (`Source = AI`, `ConfirmedByUser = true`).
   - Creates matching `FoodLogItems` from analysis items.
   - Sets analysis `Status = Confirmed`, `FoodLogID`, `ConfirmedAt`.
   - Links each `FoodPhotoAnalysisItems.FoodLogItemID`.
4. Repeat confirm is **idempotent** (returns the existing confirmed analysis; no duplicate logs).
5. Ownership: another user’s analysis ID returns **404**.
6. Discarded / non-pending / empty-item analyses return **400**.
7. Analyze alone never creates a `FoodLog` (FR-040 preserved).

`ConsumedAt` on the FoodLog uses the analysis `CreatedAt` (photo time). Missing AI gram estimates become **1 g** so `CK_FoodLogItems_Quantity` stays satisfied.

## API

| Method | Path | Notes |
|---|---|---|
| POST | `/api/account/food-photo-analyses/{analysisId}/confirm` | JWT subject; 200 + analysis DTO; 400/404/503 |

Response includes `status`, `confirmedAt`, `foodLogId`, and per-item `foodLogItemId` when confirmed.

## App

- Screen: `src/app/food-photo/index.js`
- Confirm button only when `PendingConfirmation` and items exist
- Busy guard prevents double submit
- On success: `invalidateUserData()` refreshes sync/nutrition caches

## Database

Uses existing schema and checks:

- `CK_FoodPhotoAnalyses_Confirmed`
- `CK_FoodLogs_AiConfirmed` (`Source = AI` ⇒ `ConfirmedByUser`)
- `UX_FoodPhotoAnalysisItems_FoodLogItem`

**No new EF migration** for FR-041.  
**`TargetMigration` unchanged:** `20261114105432_AddMealCatalogSeed`.

## Tests

- `SmartNutrition.Tests/FoodPhotoAnalysisServiceTests.cs` — confirm, idempotent, ownership, discarded/empty, analyze-without-log
- `src/lib/foodPhotoUi.test.js` — `canConfirm` / `describeConfirmState` / link field mapping
