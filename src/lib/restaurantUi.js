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

function confidenceRank(confidence) {
  const value = String(confidence || '')
    .trim()
    .toLowerCase();
  if (value === 'high') return 3;
  if (value === 'medium') return 2;
  if (value === 'low') return 1;
  return 0; // unknown / missing stays weakest
}

/**
 * One display label per allergen name. Keeps strongest confidence
 * (high > medium > low > unknown). Does not invent "safe" status.
 */
function dedupeAllergenWarnings(warnings) {
  if (!Array.isArray(warnings)) return [];
  const byKey = new Map();
  for (const raw of warnings) {
    if (!raw) continue;
    const text = String(raw).trim();
    if (!text) continue;
    const match = text.match(/^(.*?)\s*\(\s*AI estimate(?:\s*,\s*confidence\s+(\w+))?\s*\)\s*$/i);
    const name = (match ? match[1] : text).trim();
    if (!name) continue;
    const confidence = match?.[2] ? match[2].toLowerCase() : null;
    const key = name.toLowerCase();
    const previous = byKey.get(key);
    if (!previous || confidenceRank(confidence) > confidenceRank(previous.confidence)) {
      const warning = match
        ? `${name} (AI estimate${confidence ? `, confidence ${confidence}` : ''})`
        : text;
      byKey.set(key, { confidence, warning });
    }
  }
  return [...byKey.values()].map((item) => item.warning);
}

function pickDish(raw) {
  if (!raw) return null;
  return {
    dishId: raw.dishId ?? '',
    restaurantId: raw.restaurantId ?? '',
    restaurantName: raw.restaurantName ?? '',
    restaurantLocation: raw.restaurantLocation ?? null,
    dishName: raw.dishName ?? '',
    displayName: raw.displayName ?? null,
    description: raw.description ?? null,
    estimatedCalories: raw.estimatedCalories == null ? null : Number(raw.estimatedCalories),
    caloriesRange: raw.caloriesRange ?? null,
    proteinG: raw.proteinG == null ? null : Number(raw.proteinG),
    proteinRange: raw.proteinRange ?? null,
    carbsG: raw.carbsG == null ? null : Number(raw.carbsG),
    carbsRange: raw.carbsRange ?? null,
    fatG: raw.fatG == null ? null : Number(raw.fatG),
    fatRange: raw.fatRange ?? null,
    servingSizeRange: raw.servingSizeRange ?? null,
    price: raw.price == null || raw.price === '' ? null : Number(raw.price),
    currency: raw.currency ?? null,
    priceRaw: raw.priceRaw ?? null,
    dietaryType: raw.dietaryType ?? null,
    budgetCompatible: raw.budgetCompatible == null ? null : raw.budgetCompatible === true,
    provenance: raw.provenance ?? null,
    language: raw.language ?? null,
    ingredientNames: Array.isArray(raw.ingredientNames) ? raw.ingredientNames.filter(Boolean) : [],
    ingredientDisplayNames: Array.isArray(raw.ingredientDisplayNames)
      ? raw.ingredientDisplayNames.filter(Boolean)
      : [],
    allergenWarnings: dedupeAllergenWarnings(
      Array.isArray(raw.allergenWarnings) ? raw.allergenWarnings.filter(Boolean) : [],
    ),
    menuPhotoUrls: Array.isArray(raw.menuPhotoUrls) ? raw.menuPhotoUrls.filter(Boolean) : [],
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
    latitude: raw.latitude == null ? null : Number(raw.latitude),
    longitude: raw.longitude == null ? null : Number(raw.longitude),
    googleMapsUrl: raw.googleMapsUrl ?? null,
    sourceUrl: raw.sourceUrl ?? null,
    hasMenu: raw.hasMenu === true,
    menuStatus: raw.menuStatus ?? (raw.hasMenu === true ? 'available' : 'unavailable'),
    compatibleDishCount: Number(raw.compatibleDishCount ?? 0),
    catalogDishCount: Number(raw.catalogDishCount ?? 0),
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
    nameQuery: raw.nameQuery ?? null,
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
    osmAttribution: raw.osmAttribution ?? '© OpenStreetMap contributors',
    osmAttributionUrl: raw.osmAttributionUrl ?? 'https://www.openstreetmap.org/copyright',
    upgradePrompt: raw.upgradePrompt ?? null,
  };
}

/**
 * Display menu price. Prefer the original printed text when present.
 * Never invents FX conversions. Missing price → "Price unavailable".
 */
function formatPrice(price, currency, priceRaw) {
  if (typeof priceRaw === 'string' && priceRaw.trim()) {
    return priceRaw.trim();
  }
  if (price == null || price === '' || Number.isNaN(Number(price))) {
    return 'Price unavailable';
  }
  if (!currency) {
    return 'Price unavailable';
  }
  const amount = Number(price);
  const formatted = Number.isInteger(amount) ? String(amount) : String(amount);
  return `${formatted} ${currency}`;
}

function describeEmpty(result) {
  if (!result) return 'No recommendations yet.';
  if (result.catalogRestaurantCount === 0) {
    return 'The restaurant catalog is empty. Ask an administrator to load restaurants and dishes, or configure an external restaurant provider.';
  }
  if ((result.locationQuery || result.nameQuery) && result.restaurants.length === 0) {
    return 'No restaurants matched that search. Try another name or area from the catalog.';
  }
  if (result.catalogDishCount === 0) {
    return 'Restaurants were found, but no menus have been imported yet.';
  }
  if (result.restaurants.length === 0 && result.dishes.length === 0) {
    return 'Menu data is available, but no dishes remain after applying your allergens and food dislikes.';
  }
  return 'No recommendations matched your filters.';
}

function describeMenuStatus(restaurant) {
  if (!restaurant) return 'Menu status unknown.';
  if (restaurant.hasMenu) {
    if (restaurant.compatibleDishCount > 0) {
      return `${restaurant.compatibleDishCount} compatible dish${restaurant.compatibleDishCount === 1 ? '' : 'es'}`;
    }
    return 'Menu imported; no compatible dishes for your profile filters.';
  }
  return 'Menu not imported';
}

function buildGoogleMapsUrl(restaurant) {
  if (!restaurant) return null;
  if (restaurant.googleMapsUrl) return restaurant.googleMapsUrl;
  if (restaurant.latitude != null && restaurant.longitude != null) {
    return `https://www.google.com/maps/search/?api=1&query=${restaurant.latitude},${restaurant.longitude}`;
  }
  if (restaurant.location) {
    return `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(`${restaurant.name}, ${restaurant.location}`)}`;
  }
  return null;
}

function isArabicText(value) {
  return typeof value === 'string' && /[\u0600-\u06FF]/.test(value);
}

function dishPrimaryTitle(dish) {
  if (!dish) return '';
  return dish.displayName || dish.dishName || '';
}

module.exports = {
  pickAccess,
  pickDish,
  pickRestaurant,
  pickRecommend,
  formatPrice,
  describeEmpty,
  describeMenuStatus,
  buildGoogleMapsUrl,
  isArabicText,
  dishPrimaryTitle,
  dedupeAllergenWarnings,
  confidenceRank,
};
