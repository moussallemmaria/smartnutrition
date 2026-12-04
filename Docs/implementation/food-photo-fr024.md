# FR-024 / FR-040 — Food Photo Analysis Access

## SRS

| ID | Rule |
|---|---|
| FR-024 | Free: **limited** food-photo analysis; Premium: **unlimited**. Product decision: **3 analyses per calendar month**. |
| FR-040 | Upload a food photograph; identify likely foods; estimate portions/nutrition; display results. |

FR-041 confirmation is implemented separately — see [`food-photo-confirm-fr041.md`](food-photo-confirm-fr041.md). FR-042 correction — see [`food-photo-correct-fr042.md`](food-photo-correct-fr042.md). Analyze alone still stores `PendingConfirmation` without a `FoodLog`.

## Entitlements

`PlanEntitlements.FoodPhotoAnalysis`: Free `Limited` (`UsageLimit = 3`) / Premium `Included`.

Usage counts the caller’s own analyses with status `PendingConfirmation` or `Confirmed` whose `CreatedAt` falls in the **current calendar month** (profile `TimeZone`, UTC fallback). Failed validation, provider errors, and storage failures do **not** create rows and do **not** consume allowance. Allowance resets at the next local month boundary.

## API (JWT subject ownership)

| Method | Path |
|---|---|
| GET | `/api/account/food-photo-analyses/access` |
| GET | `/api/account/food-photo-analyses` |
| GET | `/api/account/food-photo-analyses/{id}` |
| POST | `/api/account/food-photo-analyses` (multipart field `photo`) |
| POST | `/api/account/food-photo-analyses/{id}/confirm` | FR-041 — see `food-photo-confirm-fr041.md` |

HTTP 402 when Free monthly allowance is exhausted. Remaining copy: `X of 3 analyses remaining this month`.

## Provider

`IFoodPhotoAnalysisProvider` with OpenAI-compatible **vision** chat completions (`image_url` data URL + JSON items). Credentials: `FoodPhotoAnalysis:*` or fall back to `NutritionAssistant:*` (same OpenAI-compatible host). Never invent detections when unconfigured.

## Storage

Reuses private `nutrition-photos` bucket via `IBodyPhotoStorage` / user JWT. `MediaFiles.MediaType = FoodPhoto`. Paths `{userId}/{file}`.

## App

- `/food-photo`
- Home + Profile entry points
- Profile Premium extras include food photo analysis
- **Add photos** opens a native action sheet / dialog: **Take a Photo** (camera permission on demand) or **Choose from Gallery** (library permission on demand). Cancel leaves the prior selection unchanged. Analyze stays disabled until a valid JPEG/PNG/WebP is selected or captured.

## Database

Uses existing `FoodPhotoAnalyses` / `FoodPhotoAnalysisItems` / `MediaFiles`. Free `UsageLimit` is seeded via `PlanEntitlements` / migration `20261201170000_SetFreeMonthlyAiAndFoodPhotoLimits` and `Scripts/ApplyFreeMonthlyUsageLimits.sql`. **Do not apply to shared Supabase without approval.** `DatabaseMigrationRunner.TargetMigration` stays pinned earlier so `migrate-database` does not auto-apply this change.
