# FR-081 — Goal Progress

**Status: CV (complete and verified, isolated prototype scope).** Closed 2026-12-22.
- **Done:** the backend, the frontend and targeted automated tests pass.
- **Live checks:** all five planned phone checks passed on 2026-12-22 against the isolated API, using two Free accounts and one Premium Regular User account (see "Live verification").
- **No verification exception was needed.**
- **Not committed:** commits need owner approval.

**SRS FR-081 (Must, Regular User):** "The user shall be able to monitor progress toward their selected goal." The system displays progress information in relation to the selected nutrition goal.
**Acceptance criterion:** "The user can view current and historical progress toward their goal."
**Tier:** the SRS states no tier restriction, so goal progress is shown on Free and Premium alike.

## What already existed (unchanged)

- **FR-029/FR-049 Progress analytics** (`ProgressAnalyticsService`, `api/account/progress-analytics`): weight history, measurements, nutrition, water, activity and adherence. Free gets Basic, Premium gets Detailed.
- **Goal interpretation:** only in **Premium** Detailed (`Detailed.GoalProgress`), comparing the earliest and latest weights. It ignored goal changes.
- **Goal changes:** `GoalChanges` rows (PreviousGoal, NewGoal, ChangedAt) are written by `ProfileService` whenever the profile goal changes. Until now nothing read them.

## What FR-081 adds

- **Backend:**
  - `ProgressAnalyticsResponse.GoalProgress`, for **all entitled tiers**, with:
    - **Current:** the current goal period. Since the last goal change, or "since you started" when the goal never changed. It has the start weight (the last recorded weight on or before the period began, otherwise the first one inside it), the latest weight, the change, the record count and the existing goal interpretation text.
    - **History:** earlier goal periods built from `GoalChanges`, newest first (up to 20), each with its dates, weights, change and interpretation.
  - **Rules:**
    - Periods use the user's local calendar date. A weight recorded on the day of a change belongs to the new goal.
    - Two changes on the same local day collapse.
    - Only recorded progress weights are used, and nothing is estimated. With fewer than two weights, the period says so.
  - **Isolation:** the existing user-scoped database plus an explicit `UserID` filter on `GoalChanges`.
  - **No new endpoint, table or migration.** Premium `Detailed` is unchanged.
- **Frontend:**
  - The Progress screen has a third tab, **Goal**, beside Overview and Compare.
  - It shows the current goal with its date range, "start → latest (change)" and the interpretation.
  - Below that come **Earlier goals**, or "No earlier goals. Goals you change on your profile appear here."

## Files

| Area | File | Change |
|---|---|---|
| Backend | `Models/Planning/ProgressAnalyticsModels.cs` | `GoalProgress` on the response; new `ProgressGoalProgress`, `ProgressGoalPeriod` |
| Backend | `Planning/ProgressAnalyticsService.cs` | Reads the user's `GoalChanges`; `BuildGoalProgress` / `BuildPeriod` |
| Tests | `SmartNutrition.Tests/ProgressAnalyticsServiceTests.cs` | Class made `partial` (no test changed) |
| Tests | `SmartNutrition.Tests/ProgressAnalyticsServiceTests.GoalProgress.cs` | New, 5 tests |
| Frontend | `src/lib/goalProgressUi.js` | New: parse and describe goal periods |
| Frontend | `src/lib/progressUi.js` | `pickAnalytics` adds `goalProgress` |
| Frontend | `src/app/progress/index.js` | **Goal** tab |
| Tests | `src/lib/goalProgressUi.test.js` | New, 3 tests; registered in `package.json` |

## Verification (2026-12-22, automated)

| Check | Result |
|---|---|
| `ProgressAnalyticsServiceTests`, including the new FR-081 tests: Free current progress without goal changes; no progress records means no invented values and a clear message; goal changes split history newest first with the correct start, latest and change (another user's goal change never appears); local-calendar change dates and same-day collapse; Premium keeps Detailed and also gets goal progress | 18/18 |
| Related classes: `AuthJourneyFr001Tests`, `DevelopmentPremiumPlanAccessTests`, `DietitianApplicationTests`, `OwnerConnectionBoundaryTests`, `ProgressAnalyticsServiceTests`, `SyncServiceTests` | 92/92 |
| Frontend: `goalProgressUi`, `progressUi`, `progressVisualization`, `progressPhotosUi`, `mainAppLock` and the tests that read the Progress helpers | 47/47 |
| Babel syntax check of the 3 changed JS files | Pass |
| Backend build (temporary `--artifacts-path`, deleted afterwards) | 0 errors |

No full suites were run. The excluded User-Secrets and Postgres classes were not run, and no database was contacted.

## Limitations

- **Weight only:** progress toward a goal is measured by recorded progress weights. Body-composition goals still show only the weight change, with the existing note that measurements and training logs also matter. No target weight exists in the data model, so there is no "percent complete".
- **History starts at the first change:** goal changes are recorded only when the goal changes (FR-082 territory), not when it is first set. So the first period has no start date ("since you started").
- **Fixed wording:** the interpretation text is the existing FR-029 wording ("relative to the earliest progress weight"). For a period, that means the period's start weight.
- **History limit:** up to 20 earlier periods are returned.
- **Goal modification is FR-082** and is not part of this work.

## Live verification (owner-confirmed, phone, isolated API, 2026-12-22)

| Account | Results |
|---|---|
| **Free Account A** (with goal-change history) | The Goal tab appeared. The current goal (Lose weight) displayed correctly, with the correct start date of 12 Dec 2026. The previous goal (Maintain) appeared under Earlier goals with the correct end date of 11 Dec 2026. Its historical weight, 62.3 kg, matched the user's manually recorded progress weight. The current period correctly showed no recorded progress weights. No estimated or invented values appeared. |
| **Free Account B** (no goal-change history) | The Goal tab was available and the current goal appeared correctly. "Since you started" appeared, because there was no earlier goal change. No progress weights were recorded and no invented values appeared. Earlier goals showed the correct empty state. |
| **Premium account** (`fr081.premium@example.test`, synthetic; isolated project; active Premium subscription read by the real `PlanAccess` entitlement logic, with no development override) | Sign-in and onboarding succeeded. The Goal tab appeared, and the selected goal (Improve body composition) appeared correctly. The empty progress state was correct, with no progress weights or invented values. The existing Premium Progress Overview loaded correctly, and the existing Premium Detailed Analytics (Progress Details) loaded without errors. |

**Mapping to the planned checks:**

| # | Planned check | Evidence | Result |
|---|---|---|---|
| 1 | Free account: current goal, date range, weights, interpretation | Free Accounts A and B | Passed |
| 2 | No progress weights: nothing invented | Free Account B; the Premium account; Account A's current period | Passed |
| 3 | After a goal change: current goal with its start date, earlier goal with its dates and weight | Free Account A (Lose weight since 12 Dec 2026; Maintain until 11 Dec 2026 with 62.3 kg). The current period had no weight yet, so no start → latest change could be shown there, as designed. | Passed |
| 4 | Premium: the same Goal tab, Overview and Detailed unchanged | Premium account | Passed |
| 5 | Other user: sees only their own goal history | The owner confirmed that all planned checks passed. Free Account B showed no earlier goals, while Account A had a goal-change history. Isolation is also covered by the automated tests (another user's goal change never appears). | Passed |

## Closure review (2026-12-22)

- **SRS FR-081 (Must):** "The user can view current and historical progress toward their goal."
  - **Current progress:** shown live for Free and Premium.
  - **Historical progress:** the earlier goal period, with its dates and recorded weight, shown live on Free Account A.
- **Tier:** the SRS sets none. Live checks covered both Free and Premium.
- **Automated tests:** backend 18/18 and 92/92, frontend 47/47, build 0 errors (see "Verification").
- **Outcome:** every planned live check passed, with no exception. **FR-081 moved IT → CV** for the isolated prototype scope.

## Live phone checks planned (original list, isolated API)

The running API must be restarted on the FR-081 build first.

1. **Free account:** Progress → Goal shows the current goal, the date range ("Since you started" if never changed), start → latest weight and the interpretation.
2. **No progress weights:** the Goal tab says no weights are recorded, and no number is invented.
3. **After changing the goal:** change the goal on Profile, then record a weight. The current goal shows the new goal "Since <today>", and Earlier goals lists the previous goal with its dates and change.
4. **Premium account:** the same Goal tab, with the Overview/Detailed sections unchanged.
5. **Other user:** another user sees only their own goal history.
