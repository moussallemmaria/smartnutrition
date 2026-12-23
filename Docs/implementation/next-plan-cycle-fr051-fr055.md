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

**Owner-accepted limitation (2026-12-23):** water intake, steps/workout counts and logged weight remain **advisory-only** inputs to the next plan: they produce reason lines and suggestions (use water reminders, update the profile activity level or weight) and do **not** directly modify nutritional targets, which stay with the nutrition assessment (FR-009 gate, BR-004). Completed and skipped meals and drinks, and the Premium workout-based protein emphasis, do change generation. The SRS system-level wording, which lists water intake, activity, workouts and progress among the inputs, is unchanged; the project owner accepts this limitation.

### FR-053: desired meals

*2026-12-23 (owner-confirmed, phone, isolated project):* the next-plan questionnaire displayed one question at a time and was submitted successfully (same run as the FR-052 check 6 and FR-054 check 5, which generated the next plan).

New optional core question `desired_meals`: "Which meals or foods would you like more of?" Entries (comma, semicolon, or new line separated) are matched to catalog meals by name and ingredient with the same whole-word matcher as dislikes, and matching meals are favored (`DesiredBonus`). Unmatched text is reported, never invented. Restrictions (allergens, diet, dislikes) still filter first.

### FR-052: period-end notification

`schedulePlanPeriodReminder` schedules one local notification for 09:00 the morning after the plan's last day ("Your planning period is complete"). It is refreshed whenever Home or the Plan opens, replaces the previous one, and is only scheduled when notifications are already allowed (no new permission prompt). Since 2026-12-08 the review screen is **not** presented automatically on the next app open; Home shows the renewal reminder instead (see the deviation below).

**Owner-accepted deviation (2026-12-23):** The project owner explicitly approves the implemented FR-052 behaviour, although it differs from the SRS acceptance criterion. The SRS is **not** rewritten; the original wording stays the reference and the difference is recorded here.
- **Original SRS requirement (unchanged):** user-level "The user shall be notified when their current planning period is complete and it is time to prepare the next plan." System-level "After the final day of the selected planning period, the system shall activate the next-planning process when the user next opens the application." Acceptance criterion: "After the planning period ends, the planning-review screen is presented when the user next accesses the main application."
- **Approved behaviour:** when the planning period ends the user receives a notification ("Your planning period is complete", 09:00 local the morning after the last day, when notifications are allowed). Home shows the renewal reminder "Time to renew your meal plan"; selecting **Renew** opens the planning review. Opening the Plan screen also opens the planning review. The app does **not** force the user into the planning-review screen on the next launch; the forced planning lock and redirect stay removed.
- **Difference:** the review is offered and reached in one tap (Renew, or Plan) instead of being presented automatically on the next app open.
- **Rationale:** the owner's product decision of 2026-12-08, reaffirmed when the restored lock was reverted on 2026-12-22: on period end the user is reminded and guided to the review rather than taken out of the main app automatically.
- **Verification still outstanding (FR-052 stays P until done):** a phone test on the isolated project with a plan whose period has ended: (1) the period-end notification appears; (2) tapping it opens the app, and Home shows "Time to renew your meal plan"; (3) Renew opens the planning review; (4) opening Plan opens the planning review; (5) the app does not force the review on launch; (6) the questionnaire leads to the next plan. Automated evidence so far: frontend 41/41 (`planPeriodReminder`, `adaptivePlanUi`, `homeToday`, `mainAppLock`) and backend 24/24 (adaptive plan, plan expiry, assessment review, next-plan tests), re-run 2026-12-23.
- **Scope:** FR-052 only. FR-054 is not changed or decided by this deviation.

**2026-12-23 — FR-052 verified, P → CV (under the deviation above):** all six phone checks passed on the isolated project: notification received; Home showed "Time to renew your meal plan"; Renew opened the planning review; Plan opened the planning review; closing and reopening the app returned to Home with no forced lock; the questionnaire generated the next plan. Automated: frontend 41/41, backend 24/24. FR-052 is CV for the owner-approved behaviour; the SRS automatic-review criterion is not claimed as implemented.

### FR-054: every main screen is locked

Before, only Home and Plan redirected. Now the root layout checks the review status on every navigation (cached 30 s) and sends any main screen to `/planning-review` while `mainAppLocked`. Open while locked: `/profile/*`, `/water-reminders` (settings), `/nutrition-assessment` (the next plan needs a current assessment), `/planning-review`, and the sign-in screens. Errors fail open; Home and Plan still check on load.

**Changed 2026-12-08 (product decision):** the app no longer redirects when the period ends. The app opens on Home, which shows a "Time to renew your meal plan" reminder tile (or "Your next plan is ready to create" once the questionnaire is done) with a button to `/planning-review` (`describeRenewReminder` in `src/lib/homeToday.js`). The root-layout redirect is removed; opening Plan still goes to the review. Planning review now has a back button. The server still reports `mainAppLocked` unchanged; `src/lib/mainAppLock.js` is kept but no longer used by the layout. This departs from the SRS wording of FR-054 ("locked"), so the status doc should note it.

**2026-12-22:** the root-layout redirect was briefly restored and then reverted at the owner's request. The 2026-12-08 decision above stands, and FR-052 / FR-054 remain **P** against the SRS wording.

**Owner-accepted deviation (2026-12-23):** The project owner explicitly approves the current FR-054 behaviour, although it differs from the SRS access-lock requirement: the owner has chosen to keep the main application accessible after period completion. The SRS is **not** rewritten; the original wording stays the reference and the difference is recorded here.
- **Original SRS requirement (unchanged):** user-level "The user shall complete the required planning questionnaire before accessing the main application after a planning period ends." System-level "The system shall restrict access to the main application after a planning period ends until the required next-plan questionnaire has been completed. The user shall retain access to profile and application settings." Acceptance criterion: "A user with an expired planning period cannot access the main application until completing the required questionnaire but can still access profile and application settings." UC-06 restriction: "The user cannot access the main application until the required planning questionnaire is completed, but profile and application settings remain accessible." BR-014: "After a planning period ends, the user must complete the required next-plan questionnaire before accessing the main application." BR-015: "Profile and application settings remain accessible while the main application is locked by the planning review requirement."
- **Approved behaviour:** (1) after the planning period ends, Home remains accessible and displays the renewal reminder; (2) the Plan screen redirects the user to the planning review; (3) other main screens remain accessible, including Food Log, AI Assistant, Appointments and Progress; (4) Profile and Settings remain accessible; (5) generating the next meal plan restores normal planning access; (6) the app does not force a full-screen planning lock and does not redirect the user automatically on launch.
- **Difference:** the SRS locks the whole main application until the questionnaire is completed; the approved behaviour restricts only the Plan screen (until the next plan is generated) and keeps every other main screen open. The SRS lock is **not** implemented and is not claimed as implemented. The server still reports `mainAppLocked`; `src/lib/mainAppLock.js` and its tests remain in the repository, unused by the layout.
- **Rationale:** the owner has chosen to keep the main application accessible after period completion, consistent with the 2026-12-08 product decision, its reaffirmation when the restored lock was reverted on 2026-12-22, and the FR-052 owner-accepted deviation of 2026-12-23.
- **Verification still outstanding (FR-054 stays P until done):** a phone test on the isolated project with a plan whose period has ended: (1) on launch the app opens Home with the renewal reminder, with no forced lock or redirect; (2) opening Plan redirects to the planning review; (3) Food Log, AI Assistant, Appointments and Progress open normally; (4) Profile and Settings open normally; (5) after the questionnaire and generating the next plan, Plan opens the new plan normally. Automated evidence so far (re-run 2026-12-23): frontend 37/37 (`mainAppLock`, `adaptivePlanUi`, `homeToday`) and backend 18/18 (adaptive plan, plan expiry, next-plan tests); these cover the review status and the reminder, not access restriction.
- **Scope:** FR-054 only. FR-052 (CV, with its own owner-accepted deviation) is unchanged.

**2026-12-23 — FR-054 verified, P → CV (under the deviation above):** all five phone checks passed on the isolated project: launch opened Home with the renewal reminder, with no forced lock or redirect; Plan redirected to the planning review; Food Log, AI Assistant, Appointments and Progress stayed accessible; Profile and Settings stayed accessible; after the questionnaire and generating the next plan, Plan opened the new plan normally. Automated: frontend 37/37, backend 18/18. FR-054 is CV for the owner-approved behaviour; the SRS full access lock is not claimed as implemented.

### FR-055: the new plan is shown immediately

- Bug fix: generating the next plan now clears cached plan/home/grocery data, so "Open my plan" no longer shows the previous plan for up to 45 s.
- The "Next plan ready" screen shows the plan length, dates, and day 1's meals before opening the plan.
- The lock cache is cleared on success, so the app unlocks immediately.

## Tests

- `SmartNutrition.Tests/NextPlanFr051To053Tests.cs`: skipped meal demoted, completed beats selected-only, requested meal offered, desired-text matching, history summary, Premium-only protein emphasis, desired-meals question.
- JS: `src/lib/mainAppLock.test.js`, `src/lib/planPeriodReminder.test.js`, FR-055 summary in `adaptivePlanUi.test.js`.

## Manual checks still needed

Device notification delivery (FR-052) and the lock redirect on every tab (FR-054) need a run on a phone with an expired plan.

FR-052 (2026-12-23, owner-accepted deviation): the six phone checks listed in the FR-052 section above **passed** on 2026-12-23; FR-052 is **CV**.

FR-054 (2026-12-23, owner-accepted deviation): the five phone checks listed in the FR-054 section above **passed** on 2026-12-23; FR-054 is **CV**.
