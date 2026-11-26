// FR-032 Home Cooking UI helpers. Pure functions for testable screen logic.

function toNumber(value) {
  const number = Number(value);
  return value == null || !Number.isFinite(number) ? null : number;
}

function pickIngredient(raw) {
  if (!raw) return null;
  return {
    foodId: raw.foodId ?? null,
    name: raw.name ?? '',
    quantity: toNumber(raw.quantity),
    unit: raw.unit ?? 'g',
    preparationNote: raw.preparationNote ?? null,
    isOptional: raw.isOptional === true,
  };
}

function pickStep(raw) {
  if (!raw) return null;
  return {
    stepNumber: Number(raw.stepNumber) || 0,
    instruction: raw.instruction ?? '',
  };
}

function pickNutrition(raw) {
  return {
    calories: toNumber(raw?.calories),
    proteinG: toNumber(raw?.proteinG),
    carbsG: toNumber(raw?.carbsG),
    fatG: toNumber(raw?.fatG),
    isEstimate: raw?.isEstimate !== false,
  };
}

function pickRecipe(raw) {
  if (!raw) return null;
  const steps = (raw.steps ?? []).map(pickStep).filter(Boolean)
    .sort((a, b) => a.stepNumber - b.stepNumber);
  return {
    mealId: raw.mealId ?? null,
    recipeId: raw.recipeId ?? null,
    title: raw.title ?? '',
    description: raw.description ?? null,
    mealType: raw.mealType ?? '',
    servingSize: raw.servingSize ?? '',
    servings: Number(raw.servings) || 1,
    preparationTimeMinutes: toNumber(raw.preparationTimeMinutes),
    cookingTimeMinutes: toNumber(raw.cookingTimeMinutes),
    nutritionBasis: raw.nutritionBasis ?? 'one_serving',
    nutrition: pickNutrition(raw.nutrition),
    ingredients: (raw.ingredients ?? []).map(pickIngredient).filter(Boolean),
    steps,
    cuisines: Array.isArray(raw.cuisines) ? raw.cuisines : [],
    isEligible: raw.isEligible !== false,
    completeness: raw.completeness ?? 'Partial',
    nutritionSourceNote: raw.nutritionSourceNote ?? null,
  };
}

function pickEligibility(raw) {
  return {
    mealId: raw?.mealId ?? null,
    hasRecipe: Boolean(raw?.hasRecipe),
    reason: raw?.reason ?? null,
  };
}

function describeRecipeState({ loading, error, unavailable, recipe }) {
  if (loading) return 'loading';
  if (error) return 'error';
  if (unavailable) return 'unavailable';
  if (!recipe) return 'empty';
  return 'ready';
}

function formatIngredientLine(item) {
  if (!item) return '';
  const qty = item.quantity == null ? '' : `${item.quantity} ${item.unit || 'g'}`.trim();
  const note = item.preparationNote ? ` (${item.preparationNote})` : '';
  const optional = item.isOptional ? ' — optional' : '';
  return [qty, item.name].filter(Boolean).join(' ') + note + optional;
}

function nutritionBasisLabel(basis) {
  if (basis === 'entire_recipe') return 'Entire recipe';
  return 'One serving';
}

function isArabicText(value) {
  return typeof value === 'string' && /[\u0600-\u06FF]/.test(value);
}

module.exports = {
  pickRecipe,
  pickEligibility,
  pickIngredient,
  pickStep,
  describeRecipeState,
  formatIngredientLine,
  nutritionBasisLabel,
  isArabicText,
};
