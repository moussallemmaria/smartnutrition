# FR-023 / FR-059 / FR-060 — AI Nutrition Assistant Access

## Requirements (SRS)

| ID | Rule |
|---|---|
| FR-023 | Free users get **limited** AI nutrition assistant access; Premium users get **unlimited** access. Product decision: **5 questions per calendar month**. |
| FR-059 | Users can ask nutrition questions and receive assistant replies through the product UI. |
| FR-060 | The assistant stays in nutrition scope (food, calories, meals, water, plan, etc.); unrelated topics are refused. |
| BR-006 | Aligns with nutrition-only guidance; medical diagnosis is out of scope. |

Access is enforced by `PlanAccess` + `PlanEntitlements` (`AiAssistant`: Free `Limited` with `UsageLimit = 5`, Premium `Included`). No second subscription system.

## API (JWT subject ownership)

| Method | Path | Notes |
|---|---|---|
| GET | `/api/account/assistant/access` | Plan, canAsk, usage, providerConfigured |
| GET | `/api/account/assistant/conversations` | Caller's threads only |
| POST | `/api/account/assistant/conversations` | Creates an empty thread when AiAssistant is available |
| GET | `/api/account/assistant/conversations/{id}` | 404 if not owned by the caller |
| POST | `/api/account/assistant/messages` | Ask; 402 when Free monthly allowance exhausted; 503 when provider unavailable |

## Behavior

- **Free + `UsageLimit = 5` (seed):** counts the caller's own `AiMessages` with `Sender = User` whose `CreatedAt` falls in the **current calendar month** (profile `TimeZone`, UTC fallback). Cap returns HTTP 402. Allowance resets at the next local month boundary.
- **Premium Active covering today:** `Included` — unlimited asks.
- **Expired / Cancelled / missing Active Premium:** Free rules apply.
- **Out of scope:** persisted User + Assistant `Refused` without calling the provider (user question still counts).
- **Provider not configured / failure / timeout / empty:** HTTP 503; no message rows are saved (no usage consumed).
- Assistant replies never count toward the Free allowance.
- Frontend never grants Premium; `canAsk` comes from the API. Remaining copy: `X of 5 questions remaining this month`.

## Provider

`INutritionAssistantProvider`:

- `UnconfiguredNutritionAssistantProvider` when `NutritionAssistant:Endpoint` or `ApiKey` is missing (default).
- `OpenAiCompatibleNutritionAssistantProvider` when both are set (server-only secrets).

Do not register simulated “live” answers. Scope refusals still work without credentials.

## Database

Uses existing `AiConversations` / `AiMessages` tables. Free `UsageLimit` is seeded via `PlanEntitlements` / migration `20261201170000_SetFreeMonthlyAiAndFoodPhotoLimits` and `Scripts/ApplyFreeMonthlyUsageLimits.sql`. **Do not apply to shared Supabase without approval.** `DatabaseMigrationRunner.TargetMigration` stays pinned earlier so `migrate-database` does not auto-apply this change.

## App entry points

- Home card → `/assistant`
- Profile → “AI nutrition assistant”
- Profile plan card lists Premium extra: AI without the Free allowance (`subscriptionUi.js`)

On open, the app lists the caller’s conversations and reloads the newest thread that already has messages (including scope refusals). It only POSTs a new conversation when none exist.

## Configuration

See `Docs/implementation/configuration.md` (`NutritionAssistant:*`). Set via User Secrets / host env only.

## Production entitlement note

Shared Supabase Free `AiAssistant` `UsageLimit = 5` was verified by the team (Premium remains `Included` / NULL). Do not reset those rows without approval.

## Provider billing

Upstream `insufficient_quota` / `credit_balance_exhausted` maps to HTTP 503 with a client-safe billing message. Those failures do **not** consume the monthly Free allowance.
