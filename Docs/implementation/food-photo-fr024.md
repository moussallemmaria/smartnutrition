# FR-024 / FR-041 — Food Photo Analysis Access

## SRS

| ID | Rule |
|---|---|
| FR-024 | Free: **limited** food-photo analysis; Premium: **unlimited**. Product decision: **3 analyses per calendar month**. |
| FR-041 | Upload a food photograph; identify likely foods; estimate portions/nutrition; display results. |

FR-042 (confirm into food log) and FR-043 (edit before confirm) remain separate follow-ons. Analyses are stored as `PendingConfirmation` without writing a `FoodLog` until those FRs are implemented.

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

HTTP 402 when Free monthly allowance is exhausted. Remaining copy: `X of 3 analyses remaining this month`.

## Provider

`IFoodPhotoAnalysisProvider` with OpenAI-compatible **vision** chat completions (`image_url` data URL + JSON items). Credentials: `FoodPhotoAnalysis:*` or fall back to `NutritionAssistant:*` (same OpenAI-compatible host). Never invent detections when unconfigured.

## Storage

Reuses private `nutrition-photos` bucket via `IBodyPhotoStorage` / user JWT. `MediaFiles.MediaType = FoodPhoto`. Paths `{userId}/{file}`.

## App

- `/food-photo`
- Home + Profile entry points
- Profile Premium extras include food photo analysis

## Database

Uses existing `FoodPhotoAnalyses` / `FoodPhotoAnalysisItems` / `MediaFiles`. Free `UsageLimit` is seeded via `PlanEntitlements` / migration `20261201170000_SetFreeMonthlyAiAndFoodPhotoLimits` and `Scripts/ApplyFreeMonthlyUsageLimits.sql`. Shared Supabase Free `FoodPhotoAnalysis` `UsageLimit = 3` was verified by the team (Premium remains `Included` / NULL). Do not reset those rows without approval. `DatabaseMigrationRunner.TargetMigration` stays pinned earlier so `migrate-database` does not auto-apply the EF migration.

Upstream provider credit exhaustion returns HTTP 503 with a client-safe billing message and does **not** consume the monthly Free allowance.
