# FR-018 to FR-022 Free and Premium access

What each plan allows comes from `public."PlanEntitlements"` (seeded in `Data/Model/BillingModel.cs`), not from numbers in code. Changing a row there changes the app's behavior.

## How the plan is chosen

`Billing/PlanAccess.cs` loads the caller's plan for today in their profile time zone:

- an `Active` subscription whose `StartDate`/`EndDate` cover today decides the plan (Premium wins if there are several)
- otherwise the user is on **Free**

Only the caller's own subscription rows are read, through the user-scoped session.

## Requirements

| FR | Rule | Entitlement used | Where |
|---|---|---|---|
| FR-018 Nutrition Assessment Access | Free and Premium both get the assessment once the profile is complete | `NutritionAssessment`: Included / Included | No gate; covered by tests |
| FR-019 Basic Meal Plan Access | Free and Premium both generate and view a basic plan | `BasicMealPlan`: Included / Included | No gate; covered by tests |
| FR-020 Daily Meal Swap | Free: new options for one meal a day | `DailyMealSwap`: Limited 1 / Included | `MealPlanService.GetSwapStatusAsync` |
| FR-021 Multiple Meal Swaps | Premium: no daily limit | `MultipleMealSwaps`: Unavailable / Included | same |
| FR-022 Multi-Day Plan Editing | Free: only **today's** meals can get new options. Premium: any **upcoming** day of the active plan | `MultiDayPlanEditing`: Unavailable / Included | `MealPlanService.ReplaceOptionsAsync` |

Everyone: meals on **past** days can't be changed (400). Choosing among the options already shown stays free and unlimited for everyone (FR-014).

A Free request for another day answers 402 with "Changing meals on other days of your plan is a Premium feature" and does not use the free daily change. The app shows the same message before sending anything (FR-017).

The plan response's `swapStatus` now also carries `canEditOtherDays`, `today` (the user's local date, so the app compares days the way the server does), and `planCode`.

## Subscription status

`GET /api/account/subscription` returns `{ planCode, isPremium, features: [{ featureCode, accessMode, usageLimit }] }` for the caller. Profile shows a "Your plan" card. For Free users it lists only the Premium differences the app already has (`src/lib/subscriptionUi.js`, `PREMIUM_EXTRA_LABELS`), so it never advertises features that are not built.

FR-029 Progress Analytics uses `ProgressAnalytics`: Free **Basic** / Premium **Detailed**. See [progress-analytics-fr029.md](progress-analytics-fr029.md).

FR-030 Weekly Nutrition Report uses `WeeklyNutritionReport`: Free **Unavailable** / Premium **Included**. See [weekly-nutrition-report-fr030.md](weekly-nutrition-report-fr030.md).

FR-031 Favorite Meals has **no** Free/Premium split in the SRS: both tiers can save, view, and remove favorites. Favorites are a soft preference in future plan generation only. See [favorite-meals-fr031.md](favorite-meals-fr031.md).

## Payment / Premium activation (not in-app)

The SRS does not define how a user buys Premium in the app. FR-069 covers payment methods for appointments only. **There is no purchase endpoint and no simulated payment success.**

Until a real payment integration exists:

- Premium is granted only by an **admin-created** row in `public."Subscriptions"` (`Status = Active`, dates covering today, plan = Premium).
- The Profile card and plan dialogs say **"Premium can't be bought in the app yet."**
- The API never trusts a client flag for Premium; it loads `PlanAccess` for the JWT subject only.

## Development-only Premium override (local testing)

For FR-027 and other Premium features, Development can temporarily treat **one allowlisted test account** as Premium **without** writing a `Subscriptions` row or touching shared Supabase.

### How it works

`PlanAccess.LoadAsync` (via `IPlanAccessLoader` / `PlanAccessLoader`) applies the override only when **all** of these are true:

1. `ASPNETCORE_ENVIRONMENT` is exactly `Development` (not Production, Staging, or anything else).
2. `DevelopmentPremium:Enabled` is `true`.
3. The JWT user matches an exact entry in `DevelopmentPremium:AllowedUserIds` **or** an exact email in `DevelopmentPremium:AllowedEmails` (email match is case-insensitive; no partial matches).

Then PlanAccess returns the real Premium plan ID and loads the existing Premium rows from `PlanEntitlements`. It does **not** invent entitlement objects, create subscriptions, or bypass feature checks in individual services.

If Premium plan/entitlement rows cannot be loaded, or the account is not allowlisted, behavior **fails closed** to normal Free resolution.

### Enable for one test account (User Secrets)

```bash
dotnet user-secrets set "DevelopmentPremium:Enabled" "true" --project SmartNutrition.csproj
dotnet user-secrets set "DevelopmentPremium:AllowedUserIds:0" "<TEST_USER_GUID>" --project SmartNutrition.csproj
# optional instead of / in addition to user id:
dotnet user-secrets set "DevelopmentPremium:AllowedEmails:0" "your-test@example.com" --project SmartNutrition.csproj
```

Restart the API with `ASPNETCORE_ENVIRONMENT=Development`. Log in as that test account only. Profile `GET /api/account/subscription` and restaurants Advanced mode use the same PlanAccess path.

Do **not** put real test emails or user IDs in committed `appsettings*.json` (defaults stay `Enabled: false` with empty allowlists).

### Disable

```bash
dotnet user-secrets set "DevelopmentPremium:Enabled" "false" --project SmartNutrition.csproj
# or clear AllowedUserIds / AllowedEmails
```

Restart the API. The account returns to Free unless a real Active Premium subscription exists.

### Why it cannot activate in Production

The environment name must equal `Development` exactly. Enabling the flag and allowlisting a user in Production/Staging configuration still leaves PlanAccess on normal subscription resolution.

## Durable swap concurrency (database trigger)

Application checks + a per-user in-process lock cover one API host. For multiple API instances, apply (only after approval):

1. `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` (includes `enforce_meal_swap`), or
2. the focused companion `Scripts/ApplyMealSwapQuotaTrigger.sql`

Both create `meal_changes_enforce_swap` on `MealChanges` with `SELECT FOR UPDATE` on the quota (and Premium subscription) row. A second free swap raises `free_swap_limit`, which `MealPlanService` maps to HTTP 402 and rolls back the transaction (no partial option replace).

FR-022 multi-day editing remains enforced in `MealPlanService` (the trigger does not know "today vs other plan day").

## FR-023 AI assistant access

Implemented. See `Docs/implementation/assistant-fr023.md`.

- Entitlement: `AiAssistant` — Free `Limited` (`UsageLimit = 5` per calendar month) / Premium `Included`
- Enforcement: `AiAssistantService` + `PlanAccess` for the JWT subject; HTTP 402 when Free monthly allowance is exhausted
- App: `/assistant`, Home and Profile entry points

## FR-024 food photo analysis access

Implemented. See `Docs/implementation/food-photo-fr024.md`.

- Entitlement: `FoodPhotoAnalysis` — Free `Limited` (`UsageLimit = 3` per calendar month) / Premium `Included`
- Feature analysis: FR-040 upload + detect + estimate (confirm-to-log is FR-041)

## FR-025 adaptive meal plans

Implemented. See `Docs/implementation/adaptive-meal-plan-fr025.md`.

- Entitlement: `AdaptiveMealPlan` — Free `Basic` / Premium `Advanced`
- Vehicle: next-plan cycle FR-052–FR-055 (`/api/account/planning-review`, `/planning-review`)

## FR-026 grocery lists

Implemented. See `Docs/implementation/grocery-list-fr026.md`.

- Entitlement: `GroceryList` — Free `Basic` / Premium `Optimized`
- Entitlement: `RestaurantRecommendations` — Free `Limited` / Premium `Advanced` (see `restaurant-recommendations-fr027.md`)
- Vehicle: FR-033 consolidation from confirmed home-cooking selections (`/api/account/grocery-lists`, `/grocery`)

## FR-031 favorite meals

Implemented. See `Docs/implementation/favorite-meals-fr031.md`.

- No Free/Premium entitlement split in the SRS — both tiers use the same favorites API and UI.
- Soft preference in `MealPlanGenerator` only; hard filters and FR-017 swap limits unchanged.

## Not covered yet

- FR-021 "applicable budget" during meal swaps: budget-aware ranking is implemented (2026-12-22): swaps rank replacements by the saved budget using `FoodPrices`, as a soft preference after the hard rules and only when every candidate is priced, and automated tests cover it. Ranking against real current prices is **not** verified, because the isolated database has no usable `FoodPrices` data (accepted exception; see the FR-021 entry in [fr-status-fr001-fr082.md](fr-status-fr001-fr082.md)). FR-028 (revised) recommends restaurant dishes/combinations within `DailyBudget` using menu prices — see [budget-optimization-fr028.md](budget-optimization-fr028.md). ingredient-level Budget Planning is out of scope (removed from detailed SRS tables). Grocery Optimized lists still attach estimates only when `FoodPrices` rows exist. No FX conversion.
