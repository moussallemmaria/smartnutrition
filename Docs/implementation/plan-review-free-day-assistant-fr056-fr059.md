# FR-056 to FR-059: plan review, free day, AI assistant and its scope

Numbering follows the current SRS detailed tables. No migration; `TargetMigration` unchanged.

| FR | Title | Acceptance |
|---|---|---|
| FR-056 | Review/Modifying | The user can review the generated schedule and access the applicable modification options |
| FR-057 | Free Day (Should) | A designated flexible day has no generated meal schedule but remains available for nutrition and activity tracking |
| FR-058 | AI Assistant | A user can open the assistant (from the app's navigation) and receive responses to supported nutrition questions |
| FR-059 | AI Assistant Scope Restriction | An unrelated question receives a scope response rather than a normal unrelated answer |

## FR-056 Review/Modifying

The plan screen shows a **Review & modify** card for the selected day, built by `describeDayModification` (`src/lib/mealPlanUi.js`) from the swap status:

- Past days: view only.
- Today and upcoming days: choosing among options is free; switching cook/order is free; new options follow FR-016/FR-020/FR-021 (1 free change today, unlimited on Premium) and FR-022 (other days need Premium).
- The card holds the free-day switch (FR-057) where it is allowed.

The modification actions themselves already existed (FR-014 selection, FR-015 new options, FR-034 cook/order).

## FR-057 Free Day

`PUT /api/account/meal-plans/days/{planDayId}/flexible` with `{ "isFlexible": true | false }` uses the existing `PlanDays.IsFlexibleDay` column.

| Rule | Behavior |
|---|---|
| Free day | `isFlexibleDay: true`, `slots: []` in the plan; meal choices cleared; slot statuses reset to Planned |
| Undo | The same meal options come back (they are hidden, not deleted) |
| Eligibility | Today for every user; other upcoming days need multi-day editing (Premium, FR-022, 402); past days refused; a day with a meal already marked Completed is refused |
| Meal actions on a free day | Select, new options, cook/order, and meal status are refused (400) |
| Tracking | Water tracking continues (scheduled glasses and logs); food photos and activity are unaffected |
| Grocery list | Free days contribute nothing |
| Progress analytics and weekly report | Free days are not counted as missed meals |
| Swap quota | Not used: no `MealChanges` row |

Mobile: "Make this a free day" / "Bring back planned meals" on the review card; a free day shows a 🌿 card with links to food photo logging and activity tracking, and the water card stays.

## FR-058 AI Assistant

The assistant already answered nutrition questions (FR-023). It was reachable only from cards on Home and Profile. Now a **💬 Ask AI** shortcut floats above the bottom tab bar on every tab screen (`ASSISTANT_SHORTCUT` in `src/lib/bottomNav.js`); the five tabs are unchanged. Screens leave extra room at the bottom so the shortcut never covers content.

## FR-059 Scope restriction

`NutritionAssistantScope` was tightened:

- **Follow-up loophole closed.** Before, once any nutrition question was asked, every later message in the conversation went to the AI provider. Now a message is answered only if it is about nutrition itself, or it is a short follow-up (≤ 12 words) with no off-topic signal in a nutrition conversation (`IsInScope`).
- **Whole-word matching.** Short markers no longer match inside other words ("fat" ≠ "father", "bmi" ≠ "submit"), and "plan" alone no longer counts ("plan a trip"), only phrases like "meal plan".
- **More off-topic signals** (code, weather, sports, news, travel, finance, jokes, translation, and so on), which win over nutrition words and over the conversation history.

Out-of-scope messages get the fixed scope response and never reach the provider.

## Tests

- `SmartNutrition.Tests/FreeDayFr057Tests.cs`: free day and undo, refused meal actions, water still tracked, past day, Free vs Premium on other days, completed-meal guard.
- `SmartNutrition.Tests/NutritionAssistantScopeFr059Tests.cs`: in-scope questions, unrelated questions, short follow-ups, unrelated requests inside a nutrition conversation.
- JS: `bottomNav.test.js` (Ask AI shortcut), `mealPlanUi.test.js` (review card rules, free-day mapping).
