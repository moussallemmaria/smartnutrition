const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickRecipe,
  pickEligibility,
  describeRecipeState,
  formatIngredientLine,
  nutritionBasisLabel,
  isArabicText,
} = require('./homeCookingUi');

// FR-032 fixtures — synthetic only.
const FIXTURE = Object.freeze({
  mealId: 'e3000001-0000-4000-8000-000000000000',
  recipeId: 'e3000001-0000-4000-8000-000000000000',
  title: 'Labneh and cucumber pita',
  description: 'Home-cooked breakfast from the SmartNutrition meal catalog.',
  mealType: 'Breakfast',
  servingSize: '1 serving (about 238 g)',
  servings: 1,
  nutritionBasis: 'one_serving',
  nutrition: { calories: 320, proteinG: 12, carbsG: 30, fatG: 14, isEstimate: true },
  ingredients: [
    { foodId: 'f1', name: 'Labneh', quantity: 50, unit: 'g', isOptional: false },
    { foodId: 'f2', name: 'Cucumber', quantity: 60.5, unit: 'g', preparationNote: 'sliced', isOptional: false },
  ],
  steps: [
    { stepNumber: 2, instruction: 'Measure Labneh: 50 g.' },
    { stepNumber: 1, instruction: 'Gather the ingredients.' },
  ],
  cuisines: ['Lebanese'],
  isEligible: true,
  completeness: 'Complete',
  nutritionSourceNote: 'Nutrition values are catalog estimates for one serving.',
});

test('pickRecipe maps complete recipe and sorts steps', () => {
  const recipe = pickRecipe(FIXTURE);
  assert.equal(recipe.mealId, FIXTURE.mealId);
  assert.equal(recipe.title, 'Labneh and cucumber pita');
  assert.equal(recipe.ingredients.length, 2);
  assert.equal(recipe.steps[0].stepNumber, 1);
  assert.equal(recipe.steps[1].stepNumber, 2);
  assert.equal(recipe.nutrition.calories, 320);
  assert.equal(recipe.nutrition.isEstimate, true);
  assert.equal(pickRecipe(null), null);
});

test('describeRecipeState covers loading error unavailable empty ready', () => {
  assert.equal(describeRecipeState({ loading: true }), 'loading');
  assert.equal(describeRecipeState({ error: { title: 'x' } }), 'error');
  assert.equal(describeRecipeState({ unavailable: true }), 'unavailable');
  assert.equal(describeRecipeState({ recipe: null }), 'empty');
  assert.equal(describeRecipeState({ recipe: pickRecipe(FIXTURE) }), 'ready');
});

test('ingredient formatting and nutrition basis', () => {
  const recipe = pickRecipe(FIXTURE);
  assert.equal(formatIngredientLine(recipe.ingredients[0]), '50 g Labneh');
  assert.match(formatIngredientLine(recipe.ingredients[1]), /60\.5 g Cucumber \(sliced\)/);
  assert.equal(nutritionBasisLabel('one_serving'), 'One serving');
  assert.equal(nutritionBasisLabel('entire_recipe'), 'Entire recipe');
});

test('eligibility and Arabic detection', () => {
  assert.equal(pickEligibility({ mealId: 'm1', hasRecipe: true }).hasRecipe, true);
  assert.equal(pickEligibility(null).hasRecipe, false);
  assert.equal(isArabicText('وصفة منزلية'), true);
  assert.equal(isArabicText('Home recipe'), false);
});

test('preparation steps stay ordered cooking actions, not measure placeholders', () => {
  const recipe = pickRecipe({
    ...FIXTURE,
    steps: [
      { stepNumber: 2, instruction: 'Arrange cucumber and tomato over the labneh.' },
      { stepNumber: 1, instruction: 'Spread the labneh over the warmed pita.' },
    ],
  });
  assert.equal(recipe.steps[0].instruction, 'Spread the labneh over the warmed pita.');
  assert.equal(recipe.steps[1].instruction, 'Arrange cucumber and tomato over the labneh.');
  assert.equal(recipe.steps.some((step) => /^Measure /i.test(step.instruction)), false);
});
