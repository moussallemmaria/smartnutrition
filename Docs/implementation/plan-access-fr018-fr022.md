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

## Open question

The SRS does not define how a user buys Premium. FR-070 covers payment methods for appointments only. Until that is decided, a subscription can only be created by an admin (`subscriptions_admin` policy). The card says "Premium can't be bought in the app yet."

## Not covered yet

- FR-023 AI assistant access and FR-024 food photo analysis access: the features (FR-059, FR-041) are not built, and the SRS does not give the Free limits (`UsageLimit` is null for both).
- FR-025 adaptive plans: needs the next-plan cycle (FR-053 to FR-056) and tracking data.
- FR-026 grocery lists: needs FR-033.
- FR-021 "applicable budget": budget is not applied anywhere yet because no food prices are seeded.
