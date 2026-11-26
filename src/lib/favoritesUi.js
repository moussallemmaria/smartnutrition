// FR-031 Favorite Meals UI helpers. Pure functions for testable screen logic.

const MEAL_TYPE_ICONS = Object.freeze({
  Breakfast: '🍳',
  Lunch: '🥗',
  Dinner: '🍽️',
  Snack: '🍎',
  Drink: '🥤',
});

function toNumber(value) {
  const number = Number(value);
  return value == null || !Number.isFinite(number) ? null : number;
}

function pickFavorite(raw) {
  if (!raw) return null;
  return {
    mealId: raw.mealId ?? null,
    name: raw.name ?? '',
    mealType: raw.mealType ?? '',
    calories: toNumber(raw.calories),
    proteinG: toNumber(raw.proteinG),
    carbsG: toNumber(raw.carbsG),
    fatG: toNumber(raw.fatG),
    servingSize: raw.servingSize ?? null,
    cuisines: Array.isArray(raw.cuisines) ? raw.cuisines : [],
    savedAt: raw.savedAt ?? null,
    isAvailable: raw.isAvailable !== false,
  };
}

function pickFavoritesList(raw) {
  return {
    items: (raw?.items ?? []).map(pickFavorite).filter(Boolean),
  };
}

function pickFavoriteStatus(raw) {
  return {
    mealId: raw?.mealId ?? null,
    isFavorite: Boolean(raw?.isFavorite),
  };
}

function describeFavoritesState({ loading, error, items }) {
  if (loading) return 'loading';
  if (error) return 'error';
  if (!items || items.length === 0) return 'empty';
  return 'ready';
}

function mealTypeIcon(mealType) {
  return MEAL_TYPE_ICONS[mealType] || '💚';
}

function favoriteHeartLabel(isFavorite, mealName) {
  const name = mealName || 'meal';
  return isFavorite ? `Remove ${name} from favorites` : `Save ${name} to favorites`;
}

function favoriteHeartGlyph(isFavorite) {
  return isFavorite ? '♥' : '♡';
}

function isArabicText(value) {
  return typeof value === 'string' && /[\u0600-\u06FF]/.test(value);
}

function nutritionLine(item) {
  if (!item) return '';
  const parts = [];
  if (item.calories != null) parts.push(`${Math.round(item.calories)} kcal`);
  if (item.proteinG != null) parts.push(`P ${Math.round(item.proteinG)} g`);
  if (item.carbsG != null) parts.push(`C ${Math.round(item.carbsG)} g`);
  if (item.fatG != null) parts.push(`F ${Math.round(item.fatG)} g`);
  return parts.join(' · ');
}

module.exports = {
  pickFavorite,
  pickFavoritesList,
  pickFavoriteStatus,
  describeFavoritesState,
  mealTypeIcon,
  favoriteHeartLabel,
  favoriteHeartGlyph,
  isArabicText,
  nutritionLine,
};
