# FR-009 Review

The user reviews their nutrition assessment, can return to the profile to edit it, and can request a recalculated assessment before a personal plan (FR-010) is generated. Builds on FR-005 (`nutrition-assessment-fr005.md`). No migration and no new table.

## Outdated detection

`NutritionAssessments` stores results only, not the profile values they came from. The calculator is deterministic and rounds to the same scale the columns store, so the service recalculates from the current profile on every read and compares:

- `Nutrition/NutritionAssessmentReview.Compare` lists each changed metric (BMI, BMR, TDEE, calories, protein, carbohydrates, fat, water) with its stored and current value, plus `nutritionalDirection` when only the text changed (workout type).
- `IsOutdated` is true when anything differs, or when the current profile can no longer be calculated (for example a required field was cleared).
- Age is part of the input, so a birthday after the assessment also marks it outdated.
- Reads never write. A new row is stored only by `POST /api/account/nutrition-assessments` (Recalculate); the old row keeps its values.

## API additions

| Response | Field | Meaning |
|----------|-------|---------|
| Assessment (`/latest`, `/{id}`, `POST`, readiness `latestAssessment`) | `isOutdated` | Current profile produces different results |
| | `changes[]` | `{ metric, label, unit, previous, current }`; values are null for text-only changes |
| `GET /readiness` | `canGeneratePlan` | True only when no blocker applies |
| | `planBlockers[]` | `{ code, message }` |

Blocker codes, in order: `ProfileIncomplete`, `NoAssessment`, `AssessmentOutdated` (only when an assessment exists), `DietitianReviewRequired` (BR-004 / FR-039). FR-010 should use this gate rather than repeat the rules.

## Mobile

- `/nutrition-assessment` shows a banner listing `before → after` values when the assessment is outdated, with Recalculate as the main action.
- The allergies, preferences, dislikes, and conditions panel is labelled as the current profile, because those values are read live.
- A "Before your personal plan" checklist shows the four steps and why each is blocked. The "Continue to plan" action is added by FR-010.
- Edit profile opens `/profile/edit?returnTo=nutrition-assessment`; after saving, the editor goes back to the review, which refreshes on focus. `src/lib/profileReturn.js` accepts only known return targets.

## Tests

- `SmartNutrition.Tests/NutritionAssessmentReviewTests.cs` and the FR-009 section of `NutritionAssessmentServiceTests.cs`: unchanged, weight, goal, workout type, birthday, incomplete profile, each blocker, and reads that never insert rows.
- `src/lib/nutritionAssessmentUi.test.js` and `src/lib/profileReturn.test.js`.
