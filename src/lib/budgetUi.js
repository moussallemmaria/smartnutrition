// FR-028 (revised). Budget-based restaurant meal recommendation UI helpers.

function pickAccess(raw) {
  if (!raw) {
    return {
      planCode: 'Free',
      isPremium: false,
      accessMode: 'Basic',
      isAdvanced: false,
    };
  }
  return {
    planCode: raw.planCode ?? 'Free',
    isPremium: raw.isPremium === true,
    accessMode: raw.accessMode ?? 'Basic',
    isAdvanced: raw.isAdvanced === true,
  };
}

function pickDish(raw) {
  if (!raw) return null;
  return {
    dishId: raw.dishId ?? '',
    restaurantId: raw.restaurantId ?? '',
    restaurantName: raw.restaurantName ?? '',
    restaurantLocation: raw.restaurantLocation ?? null,
    googleMapsUrl: raw.googleMapsUrl ?? null,
    dishName: raw.dishName ?? '',
    displayName: raw.displayName ?? null,
    description: raw.description ?? null,
    mealCategory: raw.mealCategory ?? null,
    price: Number(raw.price ?? 0),
    currency: raw.currency ?? null,
    priceRaw: raw.priceRaw ?? null,
    estimatedCalories: raw.estimatedCalories == null ? null : Number(raw.estimatedCalories),
    caloriesRange: raw.caloriesRange ?? null,
    proteinG: raw.proteinG == null ? null : Number(raw.proteinG),
    carbsG: raw.carbsG == null ? null : Number(raw.carbsG),
    fatG: raw.fatG == null ? null : Number(raw.fatG),
    dietaryType: raw.dietaryType ?? null,
    provenance: raw.provenance ?? null,
    language: raw.language ?? null,
    ingredientNames: Array.isArray(raw.ingredientNames) ? raw.ingredientNames.filter(Boolean) : [],
    ingredientDisplayNames: Array.isArray(raw.ingredientDisplayNames)
      ? raw.ingredientDisplayNames.filter(Boolean)
      : [],
    allergenWarnings: Array.isArray(raw.allergenWarnings) ? raw.allergenWarnings.filter(Boolean) : [],
    // Kept for API compatibility; FR-028 UI never renders menu photos.
    menuPhotoUrls: Array.isArray(raw.menuPhotoUrls) ? raw.menuPhotoUrls.filter(Boolean) : [],
    reasons: Array.isArray(raw.reasons) ? raw.reasons.filter(Boolean) : [],
    missingDataNotes: Array.isArray(raw.missingDataNotes) ? raw.missingDataNotes.filter(Boolean) : [],
  };
}

function pickCombination(raw) {
  if (!raw) return null;
  return {
    slots: (raw.slots ?? [])
      .map((slot) => ({
        mealCategory: slot.mealCategory ?? '',
        dish: pickDish(
          slot.dish
            ? { ...slot.dish, mealCategory: slot.dish.mealCategory ?? slot.mealCategory ?? null }
            : null,
        ),
      }))
      .filter((slot) => slot.dish),
    totalPrice: Number(raw.totalPrice ?? 0),
    remainingBudget: Number(raw.remainingBudget ?? 0),
    currency: raw.currency ?? null,
    reasons: Array.isArray(raw.reasons) ? raw.reasons.filter(Boolean) : [],
    missingDataNotes: Array.isArray(raw.missingDataNotes) ? raw.missingDataNotes.filter(Boolean) : [],
  };
}

function pickRecommend(raw) {
  if (!raw) return null;
  return {
    access: pickAccess(raw.access),
    mode: raw.mode === 'MultipleMeals' ? 'MultipleMeals' : 'OneMeal',
    dailyBudget: raw.dailyBudget == null ? null : Number(raw.dailyBudget),
    budgetCurrency: raw.budgetCurrency ?? null,
    hasMealPlan: raw.hasMealPlan === true,
    mealCategories: Array.isArray(raw.mealCategories) ? raw.mealCategories.filter(Boolean) : [],
    calorieTarget: raw.calorieTarget == null ? null : Number(raw.calorieTarget),
    catalogRestaurantCount: Number(raw.catalogRestaurantCount ?? 0),
    catalogDishCount: Number(raw.catalogDishCount ?? 0),
    pricedEligibleDishCount: Number(raw.pricedEligibleDishCount ?? 0),
    excludedAllergenDishCount: Number(raw.excludedAllergenDishCount ?? 0),
    excludedDislikeDishCount: Number(raw.excludedDislikeDishCount ?? 0),
    excludedOverBudgetDishCount: Number(raw.excludedOverBudgetDishCount ?? 0),
    excludedCurrencyMismatchDishCount: Number(raw.excludedCurrencyMismatchDishCount ?? 0),
    excludedMissingPriceDishCount: Number(raw.excludedMissingPriceDishCount ?? 0),
    dishes: (raw.dishes ?? []).map(pickDish).filter(Boolean),
    combinations: (raw.combinations ?? []).map(pickCombination).filter(Boolean),
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
    osmAttribution: raw.osmAttribution ?? '© OpenStreetMap contributors',
    osmAttributionUrl: raw.osmAttributionUrl ?? 'https://www.openstreetmap.org/copyright',
    upgradePrompt: raw.upgradePrompt ?? null,
  };
}

function formatMoney(amount, currency, priceRaw) {
  if (typeof priceRaw === 'string' && priceRaw.trim()) {
    return priceRaw.trim();
  }
  if (amount == null || !Number.isFinite(Number(amount))) return null;
  const code = currency || '';
  return `${code ? `${code} ` : ''}${Number(amount).toFixed(2)}`.trim();
}

function dishPrimaryTitle(dish) {
  if (!dish) return '';
  return dish.displayName || dish.dishName || '';
}

function isArabicText(value) {
  return typeof value === 'string' && /[\u0600-\u06FF]/.test(value);
}

function formatMealCategory(category) {
  if (typeof category === 'string' && category.trim()) {
    return category.trim();
  }
  return 'Unspecified meal';
}

function formatNutritionLine(dish) {
  if (!dish) return 'Nutrition not recorded';
  const parts = [];
  if (dish.caloriesRange) {
    parts.push(dish.caloriesRange);
  } else if (dish.estimatedCalories != null) {
    parts.push(`${dish.estimatedCalories} kcal`);
  }
  if (dish.proteinG != null) parts.push(`P ${dish.proteinG}g`);
  if (dish.carbsG != null) parts.push(`C ${dish.carbsG}g`);
  if (dish.fatG != null) parts.push(`F ${dish.fatG}g`);
  return parts.length ? parts.join(' · ') : 'Nutrition not recorded';
}

function describeBudgetState({ loading, error, missingBudget, result }) {
  if (loading) return 'loading';
  if (error) return 'error';
  if (missingBudget) return 'missing-budget';
  if (!result) return 'idle';
  if (result.mode === 'MultipleMeals') {
    return result.combinations.length ? 'combinations' : 'empty-combinations';
  }
  return result.dishes.length ? 'dishes' : 'empty-dishes';
}

function describeEmpty(result) {
  if (!result) return 'Choose One Meal or Multiple Meals to match restaurant dishes to your daily budget.';
  if (result.mode === 'MultipleMeals') {
    return 'No complete restaurant meal combination stayed within your daily budget after filters.';
  }
  return 'No single restaurant dish matched your budget, currency, allergens, and dislikes with a recorded price.';
}

function premiumAdvancedPrompt(access) {
  if (!access || access.isAdvanced) return null;
  return {
    title: 'Premium Advanced',
    body: 'Upgrade to Premium for advanced nutritional ranking of affordable restaurant dishes and combinations. Free still returns budget-valid options.',
  };
}

/** Which mode button should show a spinner. Never both at once. */
function modeButtonLoading(loadingMode, mode) {
  return loadingMode === mode;
}

/** True when a recommendation request is already running. */
function isRecommendBusy(loadingMode) {
  return loadingMode === 'OneMeal' || loadingMode === 'MultipleMeals';
}

/** After success/error/empty, clear loading so both buttons are tappable again. */
function nextLoadingModeAfterSettle() {
  return null;
}

function shouldRenderMenuPhoto(_dish) {
  // FR-028 recommendation cards intentionally never show menu photos.
  return false;
}

module.exports = {
  pickAccess,
  pickDish,
  pickCombination,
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
};
