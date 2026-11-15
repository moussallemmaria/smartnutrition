# FR-023 / FR-059 / FR-060 — AI Nutrition Assistant Access

## Requirements (SRS)

| ID | Rule |
|---|---|
| FR-023 | Free users get **limited** AI nutrition assistant access; Premium users get **unlimited** access. The SRS does not state a numeric Free cap. |
| FR-059 | Users can ask nutrition questions and receive assistant replies through the product UI. |
| FR-060 | The assistant stays in nutrition scope (food, calories, meals, water, plan, etc.); unrelated topics are refused. |
| BR-006 | Aligns with nutrition-only guidance; medical diagnosis is out of scope. |

Access is enforced by `PlanAccess` + `PlanEntitlements` (`AiAssistant`: Free `Limited` with `UsageLimit = null`, Premium `Included`). No second subscription system.

## API (JWT subject ownership)

| Method | Path | Notes |
|---|---|---|
| GET | `/api/account/assistant/access` | Plan, canAsk, usage, providerConfigured |
| GET | `/api/account/assistant/conversations` | Caller's threads only |
| POST | `/api/account/assistant/conversations` | Creates an empty thread when AiAssistant is available |
| GET | `/api/account/assistant/conversations/{id}` | 404 if not owned by the caller |
| POST | `/api/account/assistant/messages` | Ask; 402 when Free allowance exhausted (only when `UsageLimit` is set); 503 when provider unavailable |

## Behavior

- **Free + `UsageLimit` null (seed):** can ask; no invented numeric cap. Message explains that the SRS has not defined a number yet.
- **Free + `UsageLimit` set (admin/seed later):** counts the caller's own `AiMessages` with `Sender = User`. Cap returns HTTP 402.
- **Premium Active covering today:** `Included` — unlimited asks.
- **Expired / Cancelled / missing Active Premium:** Free rules apply.
- **Out of scope:** persisted User + Assistant `Refused` without calling the provider.
- **Provider not configured / failure / timeout / empty:** HTTP 503; no partial message row is saved.
- Frontend never grants Premium; `canAsk` comes from the API.

## Provider

`INutritionAssistantProvider`:

- `UnconfiguredNutritionAssistantProvider` when `NutritionAssistant:Endpoint` or `ApiKey` is missing (default).
- `OpenAiCompatibleNutritionAssistantProvider` when both are set (server-only secrets).

Do not register simulated “live” answers. Scope refusals still work without credentials.

## Database

Uses existing `AiConversations` / `AiMessages` tables. **No new EF migration** for FR-023. Shared production DB `punnhqbwgvprdjrvtwpf` was not modified.

## App entry points

- Home card → `/assistant`
- Profile → “AI nutrition assistant”
- Profile plan card lists Premium extra: AI without the Free allowance (`subscriptionUi.js`)

On open, the app lists the caller’s conversations and reloads the newest thread that already has messages (including scope refusals). It only POSTs a new conversation when none exist.

## Configuration

See `Docs/implementation/configuration.md` (`NutritionAssistant:*`). Set via User Secrets / host env only.

## Live verification (local)

1. `powershell -ExecutionPolicy Bypass -File Scripts\Set-NutritionAssistantSecrets.ps1`  
   Endpoint must be a full OpenAI-compatible chat completions URL (e.g. `https://api.openai.com/v1/chat/completions`). API key is prompted securely; never put it in Expo or chat.
2. Restart Development API: `ASPNETCORE_ENVIRONMENT=Development` + `dotnet run --launch-profile http` (listens `0.0.0.0:5227`).
3. For phones: `node Scripts/dev-api-proxy.js` on **5228** (LAN, not localhost).
4. Sign in for a JWT: `Scripts\Get-Fr023AccessToken.ps1` then `Scripts\Verify-Fr023Live.ps1`  
   Optional second user: `FR023_OTHER_ACCESS_TOKEN` for cross-user 404.

Do not claim a live provider pass until `Verify-Fr023Live.ps1` prints PASSED with `providerIsLive=true`.
