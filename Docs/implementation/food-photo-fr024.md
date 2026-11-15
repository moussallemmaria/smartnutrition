# FR-024 / FR-041 — Food Photo Analysis Access

## SRS

| ID | Rule |
|---|---|
| FR-024 | Free: **limited** food-photo analysis; Premium: **unlimited** supported analyses. No numeric Free cap is stated. |
| FR-041 | Upload a food photograph; identify likely foods; estimate portions/nutrition; display results. |

FR-042 (confirm into food log) and FR-043 (edit before confirm) remain separate follow-ons. Analyses are stored as `PendingConfirmation` without writing a `FoodLog` until those FRs are implemented.

## Entitlements

`PlanEntitlements.FoodPhotoAnalysis`: Free `Limited` (`UsageLimit` null) / Premium `Included`.

Usage counts the caller’s own analyses with status `PendingConfirmation` or `Confirmed`. Failed validation, provider errors, and storage failures do **not** create rows and do **not** consume allowance.

## API (JWT subject ownership)

| Method | Path |
|---|---|
| GET | `/api/account/food-photo-analyses/access` |
| GET | `/api/account/food-photo-analyses` |
| GET | `/api/account/food-photo-analyses/{id}` |
| POST | `/api/account/food-photo-analyses` (multipart field `photo`) |

## Provider

`IFoodPhotoAnalysisProvider` with OpenAI-compatible **vision** chat completions (`image_url` data URL + JSON items). Credentials: `FoodPhotoAnalysis:*` or fall back to `NutritionAssistant:*` (same OpenAI-compatible host). Never invent detections when unconfigured.

## Storage

Reuses private `nutrition-photos` bucket via `IBodyPhotoStorage` / user JWT. `MediaFiles.MediaType = FoodPhoto`. Paths `{userId}/{file}`.

## App

- `/food-photo`
- Home + Profile entry points
- Profile Premium extras include food photo analysis

## Database

Uses existing `FoodPhotoAnalyses` / `FoodPhotoAnalysisItems` / `MediaFiles`. **No new EF migration** for FR-024. Shared production DB was not modified.
