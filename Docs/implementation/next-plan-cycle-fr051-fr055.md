# FR-051 to FR-055 Next-plan cycle

Builds on FR-025 adaptive meal plans (`adaptive-meal-plan-fr025.md`). Numbering follows the current SRS detailed tables (see `Docs/requirements/srs-numbering-baseline.md`). No migration; `TargetMigration` unchanged.

**Early expiry (FR-082, 2026-12-22).** Period completion (status `Completed`, end date passed) is separate from early expiry (status `Expired`, set when a recalculation after a goal change saves new targets). An expired plan never starts the FR-052/053 review or questionnaire and never becomes an adaptive `PreviousPlanID`; its replacement uses the regular generator. "One plan at a time" (FR-054) still holds, but expired plans no longer block a new plan. Migration `AddMealPlanExpiry` applied to the isolated project 2026-12-22 (`Scripts/ApplyMealPlanExpiry.sql`). See `goal-modification-fr082.md`.

| FR | Title | SRS acceptance |
|---|---|---|
| FR-051 | Future Planning | A subsequent plan is generated using available current and historical user information rather than treating each period independently |
| FR-052 | Period Completion | After the period ends, the planning-review screen is presented when the user next accesses the main app (user is notified) |
| FR-053 | Next-Plan | The user answers core and dynamic questions one at a time and submits them (preferences, expectations, desired meals, upcoming schedule) |
| FR-054 | Access Rule | With an expired period, the main app is locked until the questionnaire is done; profile and settings stay available |
| FR-055 | Next Plan Generation | After Generate, a new personalized plan is produced and displayed |

## What changed

### FR-051: history changes the plan, not only its explanation

Before, completed/skipped meals, water, activity and progress were read for Premium only and mostly produced reason text. Now, for **every** user, `NextPlanHistory` summarizes the previous period and `MealPlanGenerator` uses it:

| Signal | Effect on generation |
|---|---|
| Meal completed last period | Variety penalty eased (`CompletedBonus`) |
| Meal skipped and never completed | Offered less (`SkippedPenalty`) |
| More meals skipped than completed | Stronger variety |
| ≥ 3 workouts (Premium / Advanced) | Higher weight on reaching the protein target |
| Drinks completed / skipped | Drink slots follow the same completed / skipped rules |
| Water logged vs plan water targets | Reason line; below half adds a suggestion to use water reminders |
| Steps and workouts | Reason line; ≥ 3 workouts suggests updating the profile activity level |
| Logged weights | Reason line; a latest weight ≥ 1 kg from the profile suggests updating the profile |

Targets still come from the nutrition assessment (FR-009 gate, BR-004). Nothing invents calories, water amounts, or weights; suggestions ask the user to update the profile instead. Premium keeps its extra depth from FR-025 (dynamic questions, stronger cuisine emphasis, protein emphasis).

### FR-053: desired meals

New optional core question `desired_meals`: "Which meals or foods would you like more of?" Entries (comma, semicolon, or new line separated) are matched to catalog meals by name and ingredient with the same whole-word matcher as dislikes, and matching meals are favored (`DesiredBonus`). Unmatched text is reported, never invented. Restrictions (allergens, diet, dislikes) still filter first.

### FR-052: period-end notification

`schedulePlanPeriodReminder` schedules one local notification for 09:00 the morning after the plan's last day ("Your planning period is complete"). It is refreshed whenever Home or the Plan opens, replaces the previous one, and is only scheduled when notifications are already allowed (no new permission prompt). The review screen still appears on the next app open regardless.

### FR-054: every main screen is locked

Before, only Home and Plan redirected. Now the root layout checks the review status on every navigation (cached 30 s) and sends any main screen to `/planning-review` while `mainAppLocked`. Open while locked: `/profile/*`, `/water-reminders` (settings), `/nutrition-assessment` (the next plan needs a current assessment), `/planning-review`, and the sign-in screens. Errors fail open; Home and Plan still check on load.

**Changed 2026-12-08 (product decision):** the app no longer redirects when the period ends. The app opens on Home, which shows a "Time to renew your meal plan" reminder tile (or "Your next plan is ready to create" once the questionnaire is done) with a button to `/planning-review` (`describeRenewReminder` in `src/lib/homeToday.js`). The root-layout redirect is removed; opening Plan still goes to the review. Planning review now has a back button. The server still reports `mainAppLocked` unchanged; `src/lib/mainAppLock.js` is kept but no longer used by the layout. This departs from the SRS wording of FR-054 ("locked"), so the status doc should note it.

**2026-12-22:** the root-layout redirect was briefly restored and then reverted at the owner's request. The 2026-12-08 decision above stands, and FR-052 / FR-054 remain **P** against the SRS wording.

### FR-055: the new plan is shown immediately

- Bug fix: generating the next plan now clears cached plan/home/grocery data, so "Open my plan" no longer shows the previous plan for up to 45 s.
- The "Next plan ready" screen shows the plan length, dates, and day 1's meals before opening the plan.
- The lock cache is cleared on success, so the app unlocks immediately.

## Tests

- `SmartNutrition.Tests/NextPlanFr051To053Tests.cs`: skipped meal demoted, completed beats selected-only, requested meal offered, desired-text matching, history summary, Premium-only protein emphasis, desired-meals question.
- JS: `src/lib/mainAppLock.test.js`, `src/lib/planPeriodReminder.test.js`, FR-055 summary in `adaptivePlanUi.test.js`.

## Manual checks still needed

Device notification delivery (FR-052) and the lock redirect on every tab (FR-054) need a run on a phone with an expired plan.
