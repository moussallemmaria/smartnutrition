const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickRecommend,
  formatMoney,
  dishPrimaryTitle,
  isArabicText,
  formatMealCategory,
  formatNutritionLine,
  describeBudgetState,
  describeEmpty,
  premiumAdvancedPrompt,
  modeButtonLoading,
  isRecommendBusy,
  nextLoadingModeAfterSettle,
  shouldRenderMenuPhoto,
} = require('./budgetUi');

test('pickAccess defaults to Free Basic', () => {
  const access = pickAccess(null);
  assert.equal(access.accessMode, 'Basic');
  assert.equal(access.isAdvanced, false);
});

test('pickRecommend maps One Meal dishes with prices and Arabic titles', () => {
  const result = pickRecommend({
    access: { planCode: 'Free', isPremium: false, accessMode: 'Basic', isAdvanced: false },
    mode: 'OneMeal',
    dailyBudget: 20,
    budgetCurrency: 'USD',
    dishes: [
      {
        dishId: 'd1',
        restaurantName: 'Liza',
        dishName: 'Mante',
        displayName: 'مانتي',
        price: 18,
        currency: 'USD',
        priceRaw: '$18',
        estimatedCalories: 520,
        proteinG: 28,
        carbsG: 40,
        fatG: 18,
        reasons: ['Within budget'],
        missingDataNotes: [],
        allergenWarnings: ['Gluten (AI estimate)'],
        ingredientNames: [],
        ingredientDisplayNames: [],
        menuPhotoUrls: ['https://example.com/photo.jpg'],
      },
    ],
    combinations: [],
    notes: [],
  });

  assert.equal(result.mode, 'OneMeal');
  assert.equal(result.dishes[0].price, 18);
  assert.equal(formatMoney(result.dishes[0].price, result.dishes[0].currency, result.dishes[0].priceRaw), '$18');
  assert.equal(dishPrimaryTitle(result.dishes[0]), 'مانتي');
  assert.equal(isArabicText(dishPrimaryTitle(result.dishes[0])), true);
  assert.equal(shouldRenderMenuPhoto(result.dishes[0]), false);
  assert.match(formatNutritionLine(result.dishes[0]), /520 kcal/);
  assert.match(formatNutritionLine(result.dishes[0]), /P 28g/);
  assert.equal(formatMealCategory(result.dishes[0].mealCategory), 'Unspecified meal');
  assert.ok(result.dishes[0].allergenWarnings.length > 0);
});

test('pickRecommend maps Multiple Meals totals and remaining budget', () => {
  const result = pickRecommend({
    access: { planCode: 'Premium', isPremium: true, accessMode: 'Advanced', isAdvanced: true },
    mode: 'MultipleMeals',
    dailyBudget: 40,
    budgetCurrency: 'USD',
    dishes: [],
    combinations: [
      {
        totalPrice: 34,
        remainingBudget: 6,
        currency: 'USD',
        reasons: ['Within budget'],
        missingDataNotes: [],
        slots: [
          {
            mealCategory: 'Lunch',
            dish: {
              dishId: 'a',
              dishName: 'A',
              restaurantName: 'Harbor',
              price: 16,
              currency: 'USD',
              menuPhotoUrls: ['https://example.com/a.jpg'],
              reasons: [],
              missingDataNotes: [],
              allergenWarnings: [],
              ingredientNames: [],
              ingredientDisplayNames: [],
            },
          },
          {
            mealCategory: 'Dinner',
            dish: {
              dishId: 'b',
              dishName: 'B',
              restaurantName: 'Liza',
              price: 18,
              currency: 'USD',
              menuPhotoUrls: ['https://example.com/b.jpg'],
              reasons: [],
              missingDataNotes: [],
              allergenWarnings: [],
              ingredientNames: [],
              ingredientDisplayNames: [],
            },
          },
        ],
      },
    ],
    notes: [],
  });

  assert.equal(result.mode, 'MultipleMeals');
  assert.equal(result.combinations[0].totalPrice, 34);
  assert.equal(result.combinations[0].remainingBudget, 6);
  assert.equal(result.combinations[0].slots.length, 2);
  assert.equal(formatMealCategory(result.combinations[0].slots[0].mealCategory), 'Lunch');
  assert.equal(result.combinations[0].slots[0].dish.mealCategory, 'Lunch');
  assert.equal(shouldRenderMenuPhoto(result.combinations[0].slots[0].dish), false);
  assert.equal(describeBudgetState({ result }), 'combinations');
});

test('empty loading error and Free Premium prompts', () => {
  assert.equal(describeBudgetState({ loading: true }), 'loading');
  assert.equal(describeBudgetState({ missingBudget: true }), 'missing-budget');
  assert.equal(describeBudgetState({ result: { mode: 'OneMeal', dishes: [], combinations: [] } }), 'empty-dishes');
  assert.match(describeEmpty({ mode: 'OneMeal' }), /No single restaurant dish/);
  assert.match(describeEmpty({ mode: 'MultipleMeals' }), /combination/);
  assert.equal(premiumAdvancedPrompt({ isAdvanced: true }), null);
  assert.match(premiumAdvancedPrompt({ isAdvanced: false }).body, /Premium/);
  assert.equal(formatMoney(null, 'USD'), null);
  assert.equal(formatMoney(12, 'LBP'), 'LBP 12.00');
  assert.equal(formatNutritionLine({}), 'Nutrition not recorded');
});

test('One Meal and Multiple Meals show only their own loading spinner', () => {
  assert.equal(modeButtonLoading('OneMeal', 'OneMeal'), true);
  assert.equal(modeButtonLoading('OneMeal', 'MultipleMeals'), false);
  assert.equal(modeButtonLoading('MultipleMeals', 'MultipleMeals'), true);
  assert.equal(modeButtonLoading('MultipleMeals', 'OneMeal'), false);
  assert.equal(modeButtonLoading(null, 'OneMeal'), false);
  assert.equal(modeButtonLoading(null, 'MultipleMeals'), false);
});

test('duplicate recommendation requests are blocked while busy', () => {
  assert.equal(isRecommendBusy('OneMeal'), true);
  assert.equal(isRecommendBusy('MultipleMeals'), true);
  assert.equal(isRecommendBusy(null), false);
  assert.equal(nextLoadingModeAfterSettle(), null);
});

test('failed or empty responses clear loading so the user can retry', () => {
  assert.equal(nextLoadingModeAfterSettle(), null);
  assert.equal(describeBudgetState({
    loading: false,
    result: { mode: 'OneMeal', dishes: [], combinations: [] },
  }), 'empty-dishes');
  assert.equal(describeBudgetState({
    loading: false,
    result: { mode: 'MultipleMeals', dishes: [], combinations: [] },
  }), 'empty-combinations');
});
