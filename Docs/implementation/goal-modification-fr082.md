# FR-082 — Goal Modification

**Status: CV (complete and verified, isolated prototype scope).** Closed 2026-12-22 (IT → CV).
- **Done:** goal modification already existed and has automated tests. On 2026-12-22 the owner-approved **plan expiry after a goal change** was added (backend, migration, frontend, automated in-memory tests).
- **Migration applied (2026-12-22):** `Scripts/ApplyMealPlanExpiry.sql` (the EF migration `AddMealPlanExpiry`) applied to the isolated project `oyfkgluxjnflnppkijyb` and the schema verified.
- **PostgreSQL verified (2026-12-22):** rollback and concurrent exactly-once expiry both passed on the isolated project with two disposable Auth users; their application data was removed.
- **Live phone verified (2026-12-22):** the whole journey passed on the phone (see "Live phone verification"), after a replacement-generation bug found during the live test was fixed (see "Bug found during live testing").
- **Not committed:** commits need owner approval.

**SRS FR-082 (Must, Regular User):** "The user shall be able to update their personal goal." The system lets the user modify their selected goal and updates applicable nutritional planning inputs after the change.
**Acceptance criterion:** "Changing the goal updates the relevant planning information and allows a new assessment/plan to be generated."

**Approved product decision (2026-12-22), plan expiry:**
1. The user saves a new goal. The goal and one `GoalChanges` row are saved; the assessment becomes outdated. **The active plan stays Active.**
2. The user reviews and recalculates. When the new assessment is saved **and** the current goal differs from the goal the active plan was built with, the plan becomes **`Expired`** in the same transaction. A goal changed and then changed back before recalculation keeps the plan Active.
3. The app says: "Your previous meal plan has expired because your nutritional targets changed. Generate a new meal plan to follow your updated goal." and offers **Generate new plan**.
4. The replacement is built by the regular generator from the latest assessment.

## Plan expiry (added 2026-12-22)

| Topic | Behaviour |
|---|---|
| Status | New `MealPlans.Status` value `Expired` (early expiry), distinct from `Completed` (period finished, FR-052/053). |
| Metadata | Nullable `ExpiredAt` (UTC), `ExpiredOn` (user's local date), `ExpiredByAssessmentID` (FK to `NutritionAssessments`, `ON DELETE RESTRICT`, like every foreign key in the model; account deletion already removes plans before assessments). Check `CK_MealPlans_Expiry`: `ExpiredAt` and `ExpiredOn` are set exactly when the status is `Expired`. |
| Trigger | `NutritionAssessmentService.CalculateAndPersistAsync` → `MealPlanExpiry.ExpireAfterGoalChangeAsync`, after the new assessment is saved and before commit. Only Active plans ending today or later, built from another assessment, whose goal differs from the current profile goal. The plan's goal is the `PreviousGoal` of the first `GoalChanges` row after its assessment's `AssessedAt` (assessments don't store the goal; `ProfileService` is the only writer of the goal and records every change). |
| Not a trigger | Editing the goal alone; a goal changed and changed back before recalculation; a failed or refused calculation (returns before any write); a recalculation with no goal change (FR-045 water sync applies as before). |
| Exactly once | On PostgreSQL, a conditional update `WHERE PlanID = … AND Status = 'Active'`; a second (or racing) recalculation updates 0 rows and returns no notice. The in-memory provider uses the same rule on a tracked row. |
| History | Nothing is deleted. `EndDate`, `AssessmentID`, days, slots, options, water occasions, `FoodLogs` and `WaterLogs` stay. |
| Read-only | Meal and water changes on an expired plan return 409 "This meal plan has expired because your nutritional targets changed. Its history can't be changed." Offline replays use the same endpoints, so they are refused the same way. Day changes already required an Active plan. |
| Replacement | Overlap checks ignore Expired plans. It starts **today**, or **tomorrow** if meals were already marked done or skipped on the expiry day. A replacement starting tomorrow still counts as the current plan today. Generation is refused if its assessment is no longer the latest inside the transaction. |
| Analytics | Progress Analytics and weekly reports skip an expired plan's days from `ExpiredOn` on, except an expiry day that already has logged meals, so there are no phantom missed meals and no doubled day. |
| Premium | The end-of-period review only picks Active plans, so an expired plan never opens the FR-052/053 questionnaire. The replacement uses the regular generator; entitlements are unchanged. |
| App | Recalculation response `expiredPlan` → notice + **Generate new plan** on the assessment screen; readiness `expiredPlan` (until a replacement exists) → Home step "Your previous meal plan has expired" and the plan screen's empty state. Cached data is refreshed and meal/drink reminders re-synced. |

## What already exists (no application code changed for FR-082)

| Step | Where | Behaviour |
|---|---|---|
| Edit the goal | Profile → Edit profile → "What's your goal?" (`src/app/profile/edit.js`) | The goal comes from a choice list. Saving uses `PUT` profile with the user's token, then cached user data is refreshed. |
| Validate | `ProfileRequest` → `ProfileRules` (at the API boundary; `[ApiController]` returns 400) | An unsupported, empty or missing goal is refused: "Choose your goal." |
| Save and record history | `ProfileService.SaveAsync` | The profile goal is updated. When the goal really changes, one `GoalChanges` row is added (PreviousGoal, NewGoal, ChangedAt). Saving the same goal adds nothing. The owner is the token's user, on the user-scoped database. |
| Planning inputs update | `NutritionAssessmentService` | The latest assessment becomes **outdated** (the calorie target and other changed metrics are listed). Plan generation is blocked with `AssessmentOutdated` until the user recalculates. |
| New assessment, then new plan | Home "Your profile changed — Review and recalculate" → `/nutrition-assessment` → recalculate → Plan | The new assessment uses the new goal. A new plan is built from it and linked to the new assessment. |
| History kept | `GoalChanges`, `NutritionAssessments`, progress records | Earlier assessments, goal history and progress weights stay. FR-081 shows the goal periods. |

## Added on 2026-12-22 (tests only)

| File | Tests |
|---|---|
| `SmartNutrition.Tests/MealPlanServiceTests.GoalModification.cs` (new, part of the existing `MealPlanServiceTests` fixture) | 7. **A goal change** saves the goal and records exactly one `GoalChanges` row (previous, new, time). **Saving the same goal** records nothing, and two changes keep both history rows. **An unsupported goal** (null, empty, unknown) is refused by request validation. **Another user's** goal and history are untouched. **The journey:** change goal → assessment outdated (calorie target changed) → plan blocked (`AssessmentOutdated`) → recalculate (higher calorie target for GainWeight) → new plan generated and linked to the new assessment; the earlier assessment and the goal history remain. |
| `src/lib/goalModificationUi.test.js` (new; registered in `package.json`) | 2. The profile editor has the goal step, saves through the profile API and refreshes cached data. After a goal change, Home's next step is "recalculate" (`/nutrition-assessment`), with or without a current plan. |

## Verification (2026-12-22, automated)

| Check | Result |
|---|---|
| FR-082 tests (`MealPlanServiceTests.FR082_*`) | 7/7 |
| Related classes: `MealPlanServiceTests`, `NutritionAssessmentServiceTests`, `SyncServiceTests`, `ProfileRulesTests`, `ProgressAnalyticsServiceTests`, `AdaptiveMealPlanServiceTests` | 122/122 |
| Frontend: `goalModificationUi`, `homeToday`, `nutritionAssessmentUi`, `goalProgressUi` and the tests that read the profile editor | 81/81 |
| Backend build (temporary `--artifacts-path`, deleted afterwards) | 0 errors |

No full suites were run, the excluded User-Secrets and Postgres classes were not run, and no database was contacted.

**Plan expiry verification (2026-12-22, automated, in-memory):**

| Check | Result |
|---|---|
| `MealPlanServiceTests.PlanExpiry.cs` (9 new): goal edit alone keeps the plan; recalculation after a goal change expires it once and keeps history; failed recalculation keeps it; no-goal-change recalculation keeps the plan and the FR-045 water sync; expired plan read-only (meal and water); replacement today from the new assessment, not blocked by the expired plan; replacement tomorrow after a logged meal (and it is today's current plan); no phantom missed meals in analytics; no adaptive review for an expired plan. Added later the same day (4 + 3 theory cases): goal changed and changed back keeps the plan; two changes ending on a new goal expire it; goal comparison never invents a missing previous goal; weekly report skips the expired plan's days (with an Active-plan control) | FR-082 total 22/22 |
| Related classes: the six above plus `WeeklyNutritionReportServiceTests`, `WaterTargetScheduleSyncTests`, `GroceryListServiceTests`, `BudgetOptimizationServiceTests` | 190/190 (before the live-test fix) |
| Frontend `planExpiryUi.test.js` (4) and the full registered frontend suite | 837/837 (838/838 after the live-test fix) |
| Main project build and test-project build | 0 errors |

**Not tested automatically:** refusal of a non-latest assessment inside generation (only reachable in a race); nothing else; rollback and concurrent exactly-once expiry are verified on PostgreSQL (see below).

## Limitations

- **Plan goal from history:** if a recorded change has no `PreviousGoal` (not produced by the app), the goal can't be compared and the recorded change counts, so the plan expires; no value is invented. Two goal changes with an identical `ChangedAt` would make "first change" ambiguous (not expected from the app).
- **Goal outside the app:** a goal written directly in the database without a `GoalChanges` row is not detected.
- **Until recalculation**, the active plan keeps its old targets (approved behaviour).
- **Initial goal not recorded:** `GoalChanges` records changes, not the goal first chosen at onboarding.
- **Recalculation is manual:** the assessment is not recalculated automatically. The user confirms it from Home or the assessment screen, which is the existing design.
- **Test clock:** the journey test runs the recalculation one minute after the goal change. With one fixed clock, two assessments would share a timestamp and "latest" would be ambiguous. On a device, time moves on.

## PostgreSQL verification (isolated project `oyfkgluxjnflnppkijyb` only)

**Migration — applied and verified 2026-12-22 (owner-approved).**
- **Path:** the isolated project's EF history stays at the pinned `20261114105432_AddMealCatalogSeed` (13 rows); later migrations reach it as reviewed SQL scripts, so `dotnet ef database update` was not used. `Scripts/ApplyMealPlanExpiry.sql` reproduces the migration's `Up` exactly (rollback: `Scripts/RollbackMealPlanExpiry.sql`, the `Down`, not run). One transaction, re-runnable, pre- and postcondition checks, no history row.
- **SHA-256:** apply `ffac33fb08db5bc610f8815ceafd7e9ab626422795e85fe3b280fbcb9be03fd6`; rollback `f0bd6d078b872a1b04f979f41e9756028bc359fe78e4af97c0794c0b35011379`.
- **Runner:** the guarded runner refuses the forbidden project, any target other than the isolated pooler login, and any script other than the approved name and hash (checked: it refused the rollback script). `psql` exit 0; the script's own verification passed ("4 MealPlans rows unchanged").
- **Schema:** the three nullable columns (`timestamp with time zone`, `uuid`, `date`); `CK_MealPlans_Status` accepts Draft, Active, Completed, Expired; `CK_MealPlans_Expiry`; `FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID` (RESTRICT); `IX_MealPlans_ExpiredByAssessmentID`; all validated.
- **Nothing else changed:** before and after fingerprints are identical for every other column, constraint, index, RLS policy and trigger, the EF history (13 rows), the 4 MealPlans rows (original columns; 2 Active, 2 Completed; 0 with expiry values) and the counts of users, assessments, plan days, slots, goal changes, food logs and water logs.

**Rollback and concurrency — passed 2026-12-22.** Disposable Auth users (created by the owner, Auto Confirm): `fr082.pgrollback@example.test` `5dc0fe9f-492c-4ef4-988b-4966a372b1bc` and `fr082.pgconcurrency@example.test` `c0f7879c-dc76-4ad4-921e-7fb7619135b9`. Before: both IDs matched their emails and had no Users row. Rollback test passed (3 min 26 s); concurrency test passed (4 min 17 s), both calls reaching the expiry `UPDATE` together at the barrier. After: 0 application rows for either user in every public table with a `UserID`; schema and data fingerprints identical to before the tests. The two Auth users are left for the owner to delete from the dashboard.
- `SmartNutrition.Tests/MealPlanExpiryIsolatedPostgresTests.cs`, opt-in (`FR082_ISOLATED_PG=1`, `FR082_PG_ROLLBACK_USER`, `FR082_PG_CONCURRENCY_USER`). Real services on the restricted login with the user's claims (RLS); set-up and clean-up on the trusted login; refuses a user that already has a Users row; removes every application row of the disposable user and asserts none is left.
- **Rollback:** a test-only EF interceptor fails the first command after the expiry `UPDATE` (1 row updated) inside the assessment transaction; expects the plan still Active, no expiry values, and only the original assessment.
- **Concurrency:** two recalculations on separate connections meet at a barrier just before the expiry `UPDATE` and send it together; expects one notice, one expiry linked to that call's assessment, and a consistent final state.
- Without the opt-in variables both tests return at once and open no connection.

## Bug found during live testing (fixed 2026-12-22)

- **Symptom:** after the plan expired, every replacement attempt (3, 7 and 14 days) showed "You already have a meal plan for these dates."
- **Cause (frontend):** plan creation took longer than the app's 25-second request timeout, and `request()` retried timed-out requests automatically. The first request had already created the replacement plan; the app stopped waiting, and the automatic repeat met that new plan and got the overlap error. The backend overlap check was correct: it already ignored Expired plans. Read-only database evidence: the expired plan plus one Active 7-day replacement built from the latest assessment.
- **Fix:** plan creation is never retried automatically (`retry: false`) and waits up to 90 seconds (`src/api/mealPlan.js`, per-request `timeoutMs` in `src/api/http.js`); after a timeout or an overlap the cached data is cleared and the plan screen reloads and shows the current plan instead of an error (`src/app/plan.js`). No backend code changed; no data was changed.
- **Regression tests:** backend: an Expired plan over the same dates never blocks a 3-, 7- or 14-day replacement (latest assessment, starts today, expired history intact); an Active plan over the same dates still blocks (3, 7, 14 days); a Completed plan does not block (existing rule). Frontend: no automatic retry, 90-second timeout, cache clearing and plan recovery (`planExpiryUi.test.js`).

## Final verification (2026-12-22)

| Layer | Result |
|---|---|
| Backend FR-082 tests (`MealPlanServiceTests.FR082_*`, in-memory) | 29/29 |
| Related backend classes (meal plans, assessments, sync, progress analytics, adaptive planning, weekly report, FR-045 water sync) | 147/147 |
| Full registered frontend suite | 838/838 |
| Backend test-project build | Succeeded, 0 errors |
| Main backend build | 0 errors; the 2 existing warnings (CS8601 in `Admin/AdminClinicCreationService.cs`) |
| Migration `20261222131339_AddMealPlanExpiry` | Applied to `oyfkgluxjnflnppkijyb` and schema verified; existing rows and all other schema unchanged |
| PostgreSQL rollback test (isolated project) | PASSED |
| PostgreSQL concurrency test (isolated project) | PASSED |
| Disposable test data | Removed (0 application rows left for both disposable users) |

## Live phone verification (2026-12-22, isolated API, confirmed by the owner)

| # | Check | Result |
|---|---|---|
| 1 | Change the goal and save | Passed |
| 2 | The assessment becomes outdated after the goal change | Passed |
| 3 | Before recalculation the old plan stays Active, and generating a replacement is blocked | Passed |
| 4 | Recalculation succeeds and updates the assessment and targets | Passed |
| 5 | The previous plan expires after the successful recalculation | Passed |
| 6 | The expiry notice explains why the plan expired | Passed |
| 7 | Replacement generation succeeds and uses the latest assessment (after the fix above) | Passed |
| 8 | The previous goal history is kept | Passed |
| 9 | Personal meal and water history kept | **Not visually verifiable:** the tested Google account had no meal or water entries. Covered by backend automated tests (meal, water and plan history preserved) |
| 10 | Premium account: the expired plan does not open the end-of-period adaptive questionnaire; normal generation is offered | Passed |
| 11 | Goal validation: only the four supported goals are offered | Passed |
| 12 | Home and Plan show the replacement with the latest targets, with no stale expiry or outdated-assessment notice | Passed |

**Verification layers:** automated in-memory tests (backend and frontend); PostgreSQL verification on the isolated project (migration, rollback, concurrency); live phone verification (items above). Item 9 rests on automated tests only.

## Live phone checks (the plan used for the verification above)

1. **Change the goal:** as a Regular User with an assessment, change the goal on Profile and save. Profile shows the new goal.
2. **Recalculate prompt:** Home shows "Your profile changed — Review and recalculate". Plan generation (if no plan is active) is blocked until you recalculate.
3. **New targets:** recalculate. The new targets reflect the new goal (for example, a higher calorie target for Gain weight).
4. **Expiry:** with an active plan, change the goal (plan still shown), then recalculate. The expiry message and "Generate new plan" appear; Home and the plan screen show the same state after navigating away.
5. **Replacement:** generate. It starts today (tomorrow if a meal was already ticked today) and uses the new targets. The old plan's logged meals stay; it can no longer be changed.
6. **History:** Progress → Goal (FR-081) shows the new goal "Since <today>", with the previous goal under Earlier goals.
7. **Refused goal:** an unsupported value can't be saved. The app offers only the listed goals, and this is covered by automated tests.

## Profile changes that expire the plan (2026-12-23)

**Problem (found during the FR-012 phone check):** changing meals per day from 3 to 4 couldn't take effect. The active plan kept blocking a new one until its period ended.

**Behaviour:** saving a profile change to **meals per day**, **daily budget / currency** or **cuisine preferences** expires the active plan (`ProfileService.SaveAsync` → `MealPlanExpiry.ExpireAfterProfileChangeAsync`).
- **Same expiry rules as FR-082:** same transaction as the profile save, only Active plans still running today or later, and nothing deleted. Days, slots, options, FoodLogs and WaterLogs stay as history, and the plan stays viewable as Expired.
- **Marker:** `ExpiredByAssessmentID` is the plan's own assessment, which marks a profile change with no schema change.
- **No automatic plan:** no new plan is generated. The Plan screen shows "Your meal plan needs updating because you changed your meals per day, budget or cuisine preferences…" (`ProfileChanged` reason, through the existing readiness `expiredPlan` notice) with **Generate new plan**. The new plan uses the saved profile.
- **When it does not expire:** a failed or invalid save, a save with no change to those fields, and name-only edits.
- **Handled elsewhere, unchanged:**
  - Allergies, dietary preferences and dislikes are corrected in place on the same plan (FR-037 / FR-038, `ApplyProfileRestrictionsAsync`).
  - Goal-driven target changes expire on recalculation (FR-082 above).
  - Weight, height and activity changes update the water target in place (FR-045). They don't expire the plan unless the goal changed.

**Tests:** `SmartNutrition.Tests/MealPlanServiceTests.ProfileChangeExpiry.cs` (5 tests):
- meals per day expires the plan, keeps its history, shows the notice, and the replacement plan has the Snack;
- budget and cuisine changes expire the plan;
- name-only and unchanged saves keep it Active;
- allergy and preference changes keep it Active, so the in-place refresh applies;
- a failed save changes nothing.

Related backend tests: 227/227.

**Limitations:**
- Home still shows its normal "Create my plan" state, not the reason text (the reason shows on Plan).
- Medical-condition changes follow FR-039, unchanged.
- Calorie-target changes from weight or activity alone don't expire the plan; only the water target is refreshed.
