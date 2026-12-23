# FR-077 catalog business rules (approved 2026-12-21)

Scope: FR-077 System Administration, food/recipe data (Part 9C meal and recipe catalog).

**Numbering.** The last documented rule is BR-106 (`Docs/implementation/`, FR-076). BR-107 to BR-114 are already cited by
the FR-077 code (account suspension BR-108 to BR-110, audit log BR-114) but are not yet written down in a requirements
document. These two rules therefore take the next free numbers, **BR-115** and **BR-116**.

| Rule | Approved wording | Related | Enforced by |
|---|---|---|---|
| BR-115 | **Meals used in history are fixed.** A meal that an existing meal plan (a plan option or a selected meal) or a food log references cannot be edited; the edit is refused (409). It may still be retired or reactivated. Favorites do not lock a meal. To change such a meal, a System Administrator retires it and creates a new meal. | FR-077, BR-116 | `AdminMealCatalogService.UpdateAsync` (`Messages.UsedInHistory`); `AdminMealCatalogTests` |
| BR-116 | **New meals have ingredients.** A newly created meal must contain at least one ingredient, because a meal's allergens come only from its ingredients' foods. Existing meals are not changed retroactively. | FR-077, BR-115 | `AdminMealCatalogService.Validate` (create); `AdminMealCatalogTests` |

## Context (not new rules)

- Plans and food logs reference meals directly and keep no copy of them, so BR-115 is what keeps existing plans and logs unchanged.
- New or changed ingredients must name active foods (the approved FR-077 Part 9B rule; also enforced by the `meal_ingredients_food_active` trigger in `Scripts/ApplyCatalogRetirement.sql`, not yet applied).
- FR-077 sets no nutrient ceilings and no unique names for foods or meals (Part 9C review of the SRS and the business-rule addendum).
