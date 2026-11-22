const test = require('node:test');
const assert = require('node:assert/strict');
const { featureLabel, pickSubscription, describeAccess, premiumExtras } = require('./subscriptionUi');

const free = pickSubscription({
  planCode: 'Free',
  isPremium: false,
  features: [
    { featureCode: 'NutritionAssessment', accessMode: 'Included' },
    { featureCode: 'DailyMealSwap', accessMode: 'Limited', usageLimit: 1 },
    { featureCode: 'MultiDayPlanEditing', accessMode: 'Unavailable' },
    { featureCode: 'AiAssistant', accessMode: 'Limited', usageLimit: null },
    { featureCode: 'FoodPhotoAnalysis', accessMode: 'Limited', usageLimit: null },
    { featureCode: 'AdaptiveMealPlan', accessMode: 'Basic' },
    { featureCode: 'GroceryList', accessMode: 'Basic' },
    { featureCode: 'RestaurantRecommendations', accessMode: 'Limited' },
    { featureCode: 'BudgetOptimization', accessMode: 'Basic' },
    { featureCode: 'ProgressAnalytics', accessMode: 'Basic' },
    { featureCode: 'WeeklyNutritionReport', accessMode: 'Unavailable' },
  ],
});

test('subscription is shaped with defaults', () => {
  assert.equal(free.planCode, 'Free');
  assert.equal(free.features[2].usageLimit, null);
  assert.equal(pickSubscription(null), null);
  assert.equal(pickSubscription({}).planCode, 'Free');
});

test('access reads naturally', () => {
  assert.equal(describeAccess(free.features[0]), 'Included');
  assert.equal(describeAccess(free.features[1]), '1 a day');
  assert.equal(describeAccess(free.features[2]), 'Premium only');
  assert.equal(featureLabel('MultiDayPlanEditing'), 'Change meals on any day of your plan');
  assert.equal(featureLabel('Unknown'), 'Unknown');
});

test('premium extras list only built features a Free user is missing, and nothing for Premium', () => {
  assert.deepEqual(premiumExtras(free), [
    'New meal options without the daily limit',
    'Change meals on any upcoming day of your plan',
    'AI nutrition assistant without the Free allowance',
    'Food photo analysis without the Free allowance',
    'Advanced adaptive meal plans after each planning period',
    'Optimized grocery lists ordered by how often ingredients are used',
    'Advanced restaurant dish rankings with nutrition and budget scoring when menu data exists',
    'Advanced nutritional ranking of affordable restaurant dishes and meal combinations within your budget',
    'Detailed progress analytics for nutrition intake, activity, meal adherence, and goal progress',
    'Weekly nutrition report for the completed week covering intake, adherence, water, activity, and progress',
  ]);
  assert.deepEqual(premiumExtras({ ...free, isPremium: true }), []);
});
