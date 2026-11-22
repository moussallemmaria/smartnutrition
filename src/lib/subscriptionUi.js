// FR-018 to FR-026. Shapes GET /api/account/subscription for the Profile plan card.

const FEATURE_LABELS = Object.freeze({
  NutritionAssessment: 'Nutrition assessment',
  BasicMealPlan: 'Personal meal plan',
  DailyMealSwap: 'New meal options',
  MultipleMealSwaps: 'New options for several meals a day',
  MultiDayPlanEditing: 'Change meals on any day of your plan',
  AiAssistant: 'AI nutrition assistant',
  FoodPhotoAnalysis: 'Food photo analysis',
  AdaptiveMealPlan: 'Adaptive meal plans',
  GroceryList: 'Grocery lists',
  RestaurantRecommendations: 'Restaurant recommendations',
  BudgetOptimization: 'Budget optimization',
  ProgressAnalytics: 'Progress analytics',
  WeeklyNutritionReport: 'Weekly nutrition report',
});

function featureLabel(code) {
  return FEATURE_LABELS[code] ?? code;
}

function pickSubscription(raw) {
  if (!raw) return null;
  return {
    planCode: raw.planCode ?? 'Free',
    isPremium: raw.isPremium === true,
    features: (raw.features ?? []).map((item) => ({
      featureCode: item.featureCode ?? '',
      accessMode: item.accessMode ?? 'Unavailable',
      usageLimit: item.usageLimit ?? null,
    })),
  };
}

// How one feature reads on the current plan.
function describeAccess(feature) {
  switch (feature.accessMode) {
    case 'Included':
      return 'Included';
    case 'Limited':
      return feature.usageLimit != null ? `${feature.usageLimit} a day` : 'Limited';
    case 'Basic':
      return 'Basic';
    case 'Advanced':
      return 'Advanced';
    case 'Optimized':
      return 'Optimized';
    case 'Detailed':
      return 'Detailed';
    default:
      return 'Premium only';
  }
}

// How each Premium difference reads to a Free user. Only features that exist in the
// app are listed, so the card never advertises something that isn't built yet.
// Add a feature here when it ships.
const PREMIUM_EXTRA_LABELS = Object.freeze({
  DailyMealSwap: 'New meal options without the daily limit',
  MultipleMealSwaps: 'New options for several meals on the same day',
  MultiDayPlanEditing: 'Change meals on any upcoming day of your plan',
  AiAssistant: 'AI nutrition assistant without the Free allowance',
  FoodPhotoAnalysis: 'Food photo analysis without the Free allowance',
  AdaptiveMealPlan: 'Advanced adaptive meal plans after each planning period',
  GroceryList: 'Optimized grocery lists ordered by how often ingredients are used',
  RestaurantRecommendations: 'Advanced restaurant dish rankings with nutrition and budget scoring when menu data exists',
  BudgetOptimization: 'Advanced nutritional ranking of affordable restaurant dishes and meal combinations within your budget',
  ProgressAnalytics: 'Detailed progress analytics for nutrition intake, activity, meal adherence, and goal progress',
  WeeklyNutritionReport: 'Weekly nutrition report for the completed week covering intake, adherence, water, activity, and progress',
});

// What a Free user would gain from Premium: built features that are unavailable,
// limited, or basic on their current plan.
function premiumExtras(subscription) {
  if (!subscription || subscription.isPremium) return [];
  return subscription.features
    .filter((feature) => ['Unavailable', 'Limited', 'Basic'].includes(feature.accessMode))
    .filter((feature) => PREMIUM_EXTRA_LABELS[feature.featureCode])
    .map((feature) => PREMIUM_EXTRA_LABELS[feature.featureCode]);
}

module.exports = { featureLabel, pickSubscription, describeAccess, premiumExtras };
