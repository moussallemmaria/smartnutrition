# FR-042 — Food Correction

**SRS (detailed table):** The user shall be able to correct an AI-generated food estimate before confirming it. The system shall allow editing relevant food or portion information before confirmation.  
**Acceptance criteria:** The user can modify the food/portion information and confirm the corrected record.  
**Status:** Complete and verified.  
**Related:** FR-040 analyze → `PendingConfirmation`; FR-041 confirm → AI `FoodLog`. Correction never creates a FoodLog.

## User flow

1. Analyze a food photo (FR-040).
2. On a pending analysis, edit each item’s food name and/or portion (grams).
3. Tap **Save corrections** — server persists values and resolves nutrition.
4. Review updated macros and nutrition notes.
5. Confirm (FR-041) — FoodLog / FoodLogItems use the corrected persisted rows.

## API

| Method | Path | Body |
|---|---|---|
| PUT | `/api/account/food-photo-analyses/{analysisId}/items` | `{ items: [{ itemId, description?, quantityGrams? }] }` |

- JWT subject ownership only.
- Only `PendingConfirmation` without a `FoodLogID`.
- Confirmed / discarded → 400.
- Missing analysis / other user → 404.
- Empty name, non-positive grams, unknown item IDs → 400.
- Response: full analysis DTO (same as GET), including `isUserCorrected`, `nutritionSource`, `nutritionNote`.

## Nutrition resolution (`FoodPhotoNutritionCorrection`)

AI macros are for the **AI’s estimated portion** (not per-100 g), per the vision prompt.

| Strategy | When | Result |
|---|---|---|
| `CatalogPer100g` | Exact case-insensitive match on `Foods.Name` | `FoodID` set; macros = per-100g × grams/100 |
| `ProportionalAiPortion` | Same description; prior grams &gt; 0 with macros | Scale prior macros by newGrams/oldGrams |
| `Unavailable` | Identity changed without catalog match, or no safe scale basis | `FoodID` cleared; macros cleared (honest gap) |
| `AiEstimate` | Not user-corrected (read path) | Original AI values |

Assumptions documented in API notes and UI `nutritionNote`. No invented “1 g” or fake success. Catalog match does not fuzzy-match.

## Persistence

- Updates existing `FoodPhotoAnalysisItems` (`Description`, `QuantityGrams`, macros, `FoodID`, `IsUserCorrected = true`).
- No new tables/migrations (`IsUserCorrected` already existed).
- `TargetMigration` unchanged: `20261114105432_AddMealCatalogSeed`.
- Production SQL: **not required** for FR-042.

## Concurrency

- `SELECT … FOR UPDATE` on the analysis row (same pattern as FR-041 confirm).
- Correct and confirm serialize; failed SaveChanges rolls back with the user DB transaction.

## App

- Screen: `src/app/food-photo/index.js`
- Draft fields + **Save corrections** when status is pending
- Confirm is blocked while drafts differ from the last saved analysis (prevents confirming stale nutrition)
- Confirm still gated on valid positive grams after save
- Dirty drafts label macros as “Last saved nutrition” until Save succeeds

## Tests

- `FoodPhotoNutritionCorrectionTests`
- `FoodPhotoAnalysisServiceTests` correction suite (scale, catalog, clear macros, ownership, confirmed/discarded, confirm uses corrected)
- `foodPhotoUi.test.js` drafts/validation/wiring

## Limitations

- Free-text food names outside the catalog clear macros until the user picks a catalog name or only adjusts portion on the AI name.
- No fuzzy catalog search / autocomplete in this pass.
- Macros are estimates, not lab measurements.
