// FR-027. Shapes restaurant recommendation API payloads for the mobile screen.

function pickAccess(raw) {
  if (!raw) {
    return {
      planCode: 'Free',
      isPremium: false,
      accessMode: 'Limited',
      isAdvanced: false,
      usageLimit: null,
      limitNote: '',
    };
  }
  return {
    planCode: raw.planCode ?? 'Free',
    isPremium: raw.isPremium === true,
    accessMode: raw.accessMode ?? 'Limited',
    isAdvanced: raw.isAdvanced === true,
    usageLimit: raw.usageLimit ?? null,
    limitNote: raw.limitNote ?? '',
  };
}

function pickDish(raw) {
  if (!raw) return null;
  return {
    dishId: raw.dishId ?? '',
    restaurantId: raw.restaurantId ?? '',
    restaurantName: raw.restaurantName ?? '',
    restaurantLocation: raw.restaurantLocation ?? null,
    dishName: raw.dishName ?? '',
    estimatedCalories: raw.estimatedCalories == null ? null : Number(raw.estimatedCalories),
    proteinG: raw.proteinG == null ? null : Number(raw.proteinG),
    carbsG: raw.carbsG == null ? null : Number(raw.carbsG),
    fatG: raw.fatG == null ? null : Number(raw.fatG),
    price: raw.price == null ? null : Number(raw.price),
    currency: raw.currency ?? null,
    budgetCompatible: raw.budgetCompatible == null ? null : raw.budgetCompatible === true,
    reasons: Array.isArray(raw.reasons) ? raw.reasons.filter(Boolean) : [],
    missingDataNotes: Array.isArray(raw.missingDataNotes) ? raw.missingDataNotes.filter(Boolean) : [],
  };
}

function pickRestaurant(raw) {
  if (!raw) return null;
  return {
    restaurantId: raw.restaurantId ?? '',
    name: raw.name ?? '',
    location: raw.location ?? null,
    compatibleDishCount: Number(raw.compatibleDishCount ?? 0),
    sampleDishNames: Array.isArray(raw.sampleDishNames) ? raw.sampleDishNames.filter(Boolean) : [],
    reasons: Array.isArray(raw.reasons) ? raw.reasons.filter(Boolean) : [],
    missingDataNotes: Array.isArray(raw.missingDataNotes) ? raw.missingDataNotes.filter(Boolean) : [],
  };
}

function pickRecommend(raw) {
  if (!raw) return null;
  return {
    access: pickAccess(raw.access),
    mode: raw.mode ?? 'Limited',
    locationQuery: raw.locationQuery ?? null,
    hasNutritionTargets: raw.hasNutritionTargets === true,
    calorieTarget: raw.calorieTarget == null ? null : Number(raw.calorieTarget),
    dailyBudget: raw.dailyBudget == null ? null : Number(raw.dailyBudget),
    budgetCurrency: raw.budgetCurrency ?? null,
    catalogRestaurantCount: Number(raw.catalogRestaurantCount ?? 0),
    catalogDishCount: Number(raw.catalogDishCount ?? 0),
    excludedAllergenDishCount: Number(raw.excludedAllergenDishCount ?? 0),
    excludedDislikeDishCount: Number(raw.excludedDislikeDishCount ?? 0),
    restaurants: (raw.restaurants ?? []).map(pickRestaurant).filter(Boolean),
    dishes: (raw.dishes ?? []).map(pickDish).filter(Boolean),
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
    upgradePrompt: raw.upgradePrompt ?? null,
  };
}

function formatPrice(price, currency) {
  if (price == null) return 'Price not recorded';
  if (!currency) return String(price);
  return `${price} ${currency}`;
}

function describeEmpty(result) {
  if (!result) return 'No recommendations yet.';
  if (result.catalogRestaurantCount === 0) {
    return 'The restaurant catalog is empty. Ask an administrator to load restaurants and dishes, or configure an external restaurant provider.';
  }
  if (result.locationQuery && result.restaurants.length === 0) {
    return `No restaurants matched “${result.locationQuery}”. Try another area name from the catalog.`;
  }
  if (result.restaurants.length === 0 && result.dishes.length === 0) {
    return 'No catalog dishes remain after applying your allergens and food dislikes.';
  }
  return 'No recommendations matched your filters.';
}

module.exports = {
  pickAccess,
  pickDish,
  pickRestaurant,
  pickRecommend,
  formatPrice,
  describeEmpty,
};
