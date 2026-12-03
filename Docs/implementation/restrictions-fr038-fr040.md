# FR-037 Allergies, FR-038 Preferences and Filtering, FR-039 Medical Consideration

> Filename `restrictions-fr038-fr040.md` is historical (old SRS IDs). Current IDs are **FR-037–FR-039**.

No migration. Builds on FR-010 to FR-036.

## SRS

| FR | Acceptance |
|---|---|
| FR-037 | A recorded allergen does not appear in generated meal recommendations, recipes, or restaurant recommendations |
| FR-038 | Generated recommendations comply with recorded dietary preferences and do not intentionally include recorded disliked foods |
| FR-039 | A user who records a medical condition receives the required consultation prompt/restriction, and the system does not generate unrestricted automatic plans before the required consultation (BR-004) |

## Where each rule is enforced

| Surface | Allergens | Dietary preferences | Dislikes | Cuisines |
|---|---|---|---|---|
| Plan generation, next plan, new options (`MealPlanGenerator.IsAllowed`) | Excluded via ingredient → `FoodAllergens` | All selected must be on the meal | Excluded (name + ingredients) | Ranking bonus |
| Recipes (`HomeCookingService`) | Same `IsAllowed` | Same | Same | — |
| Restaurant list, detail, per-meal dishes | Excluded incl. AI and ingredient-only estimates | Vegetarian / Vegan / Pescatarian (menu dietary type) | Excluded | Ranking bonus on per-meal dishes |
| AI assistant | Listed in the system prompt: never suggest | Listed | Listed | — |

## Gap closed: an existing plan now follows a profile change

Before, a plan made before the user recorded a new allergy, dietary preference, or dislike kept offering meals that no longer passed. Now `PUT /api/profile` calls `MealPlanService.ApplyProfileRestrictionsAsync` after a successful save:

- Today's and upcoming **home** meals only; past days and restaurant meals are untouched.
- Options that fail `IsAllowed` are removed and the slot is topped up to the usual number of options with allowed meals (same-day meals avoided).
- A confirmed choice that is no longer allowed is cleared, so it drops out of the grocery list too.
- It is a correction, not a meal change: no `MealChanges` row and no swap quota.
- A failure is logged and never undoes the profile save; the next save tries again.

## FR-039: medical conditions

- Plan generation (first and next plans) was already blocked by the FR-009 `DietitianReviewRequired` blocker while any condition has `AutomaticPlanningAllowed = false`.
- **New:** "Show new options" (`POST .../slots/{id}/new-options`) is refused with a dietitian message while a review is pending. Choosing among the options already shown still works.
- **New:** `MealPlanResponse.requiresDietitianConsultation`; the plan screen shows a warning banner and the new-options link reads "New options after dietitian review".
- The AI assistant is told only that a review is pending (not the condition name) and is asked to recommend consulting the dietitian.

Condition-specific nutrition rules (for example, for diabetes) are not invented: the SRS and database define none, and clearance is the dietitian's decision (`AutomaticPlanningAllowed`).

## Privacy note

The assistant prompt now includes the user's allergy, dietary preference, and dislike names so answers can respect them. Medical condition names are not sent to the AI provider.

## Tests

`SmartNutrition.Tests/PlanRestrictionsFr038To040Tests.cs` (allergy, diet, dislike updates; past days and restaurant meals untouched; no plan; pending and cleared medical conditions), assistant tests in `AiAssistantServiceTests.cs`, and the boundary test in `OwnerConnectionBoundaryTests.cs`. JS: `mealPlanUi.test.js`.
