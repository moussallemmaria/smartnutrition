# FR-025 Adaptive Meal Plans (with FR-053–FR-056)

Adaptive meal planning for the next planning period after a plan ends. Free users receive **basic** adaptation; Premium users receive **advanced** personalization. Entitlement comes from `PlanEntitlements.AdaptiveMealPlan` (`Basic` / `Advanced`) via `PlanAccess` for the JWT subject only.

## SRS mapping

| Requirement | Behavior |
|---|---|
| FR-025 | Next-plan generation sets `MealPlans.AdaptationLevel` from Free Basic / Premium Advanced |
| FR-052 | Subsequent plans use current profile, assessment, previous selections, and (Advanced) adherence, activity, water, and progress when present |
| FR-053 | When an Active plan’s `EndDate` is before today (profile TZ), it becomes `Completed` and a pending questionnaire is opened |
| FR-054 | Questionnaire: core questions always; dynamic questions only for Advanced when matching history exists |
| FR-055 | `mainAppLocked` until questionnaire is completed and the next plan is generated; Profile remains available |
| FR-056 | `POST .../generate` builds the next plan from questionnaire answers + available history |

Question text is not fixed by the SRS. Codes live in `Planning/AdaptiveMealPlanQuestions.cs`.

## Endpoints

All require JWT. Identity is the token subject.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/planning-review` | Review/lock status + adaptation access |
| GET | `/api/account/planning-review/questionnaire` | Current questionnaire (one pending previous plan) |
| PUT | `/api/account/planning-review/answers/{questionCode}` | Answer one question |
| POST | `/api/account/planning-review/complete` | Mark questionnaire completed |
| POST | `/api/account/planning-review/generate` | Generate next adaptive plan (201) |

Failed generate does not set `ResultingPlanID` and does not leave a partial Active plan.

## Adaptation inputs

**Basic (Free)**  
Profile allergies / dietary preferences / dislikes / cuisines, current nutrition assessment targets, previous selected meals for variety, questionnaire answers (`period_days`, meal pattern, optional preferences text).

**Advanced (Premium)**  
Everything in Basic, plus previous slot Completed/Skipped counts, activity logs and water logs in the previous period when present, progress weights when present, stronger variety / cuisine ranking, and dynamic questionnaire items selected only when that history exists (BR-016).

No invented food prices. No fake AI. Nutrition targets still come from the existing assessment service (FR-009 gate / BR-004 still apply).

## Mobile

- `/planning-review` — one question at a time, finish, generate, show adaptation reasons
- Home and Plan redirect here when `mainAppLocked`
- Profile stays reachable (FR-055)
- Profile Premium extras list advanced adaptive meal plans once shipped

## Data

Uses existing `MealPlans`, `PlanQuestionnaires`, and `PlanQuestionnaireAnswers`. **No new EF migration.**

## Not in this slice

- FR-057 review/modify after generate (beyond existing plan selection/swap)
- FR-058 flexible free days
- Tracking UIs that mark slots Completed/Skipped (Advanced uses them when rows exist)
- In-app Premium purchase
