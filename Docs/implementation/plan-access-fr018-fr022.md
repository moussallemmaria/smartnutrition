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

## Payment / Premium activation (not in-app)

The SRS does not define how a user buys Premium in the app. FR-070 covers payment methods for appointments only. **There is no purchase endpoint and no simulated payment success.**

Until a real payment integration exists:

- Premium is granted only by an **admin-created** row in `public."Subscriptions"` (`Status = Active`, dates covering today, plan = Premium).
- The Profile card and plan dialogs say **"Premium can't be bought in the app yet."**
- The API never trusts a client flag for Premium; it loads `PlanAccess` for the JWT subject only.

## Durable swap concurrency (database trigger)

Application checks + a per-user in-process lock cover one API host. For multiple API instances, apply (only after approval):

1. `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` (includes `enforce_meal_swap`), or
2. the focused companion `Scripts/ApplyMealSwapQuotaTrigger.sql`

Both create `meal_changes_enforce_swap` on `MealChanges` with `SELECT FOR UPDATE` on the quota (and Premium subscription) row. A second free swap raises `free_swap_limit`, which `MealPlanService` maps to HTTP 402 and rolls back the transaction (no partial option replace).

FR-022 multi-day editing remains enforced in `MealPlanService` (the trigger does not know "today vs other plan day").

## FR-023 AI assistant access

Implemented. See `Docs/implementation/assistant-fr023.md`.

- Entitlement: `AiAssistant` — Free `Limited` (`UsageLimit` null until the SRS defines a number) / Premium `Included`
- Enforcement: `AiAssistantService` + `PlanAccess` for the JWT subject; HTTP 402 only when a Free `UsageLimit` is set and exhausted
- App: `/assistant`, Home and Profile entry points

## FR-024 food photo analysis access

Implemented. See `Docs/implementation/food-photo-fr024.md`.

- Entitlement: `FoodPhotoAnalysis` — Free `Limited` (`UsageLimit` null until the SRS defines a number) / Premium `Included`
- Feature analysis: FR-041 upload + detect + estimate (confirm-to-log is FR-042)

## FR-025 adaptive meal plans

Implemented. See `Docs/implementation/adaptive-meal-plan-fr025.md`.

- Entitlement: `AdaptiveMealPlan` — Free `Basic` / Premium `Advanced`
- Vehicle: next-plan cycle FR-053–FR-056 (`/api/account/planning-review`, `/planning-review`)

## FR-026 grocery lists

Implemented. See `Docs/implementation/grocery-list-fr026.md`.

- Entitlement: `GroceryList` — Free `Basic` / Premium `Optimized`
- Entitlement: `RestaurantRecommendations` — Free `Limited` / Premium `Advanced` (see `restaurant-recommendations-fr027.md`)
- Vehicle: FR-033 consolidation from confirmed home-cooking selections (`/api/account/grocery-lists`, `/grocery`)

## Not covered yet

- FR-021 "applicable budget": **not applied**. `FoodPrices` is empty and no meal/food prices are seeded; replacements do not invent prices. Budget filtering waits on real price data. Grocery Optimized lists attach estimates only when `FoodPrices` rows exist.
