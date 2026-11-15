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
    { featureCode: 'GroceryList', accessMode: 'Basic' },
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
  // GroceryList is Basic on Free but not built yet, so it is not advertised.
  assert.deepEqual(premiumExtras(free), [
    'New meal options without the daily limit',
    'Change meals on any upcoming day of your plan',
    'AI nutrition assistant without the Free allowance',
    'Food photo analysis without the Free allowance',
  ]);
  assert.deepEqual(premiumExtras({ ...free, isPremium: true }), []);
});
