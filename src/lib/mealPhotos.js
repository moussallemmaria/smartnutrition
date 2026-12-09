// Meal-type photos (2026-12-09). Meals have no photo of their own yet, so each
// meal type shows one bundled photo. Free Pexels photos, stored in
// assets/images/meals/ (see the README there for sources).
// This file only decides WHICH photo; components/mealPhotos.js holds the images.

const MEAL_PHOTO_KEYS = Object.freeze(['breakfast', 'lunch', 'dinner', 'snack', 'drink']);

// 'Breakfast' -> 'breakfast', 'MorningSnack' -> 'snack'. Anything else -> null,
// so the screen falls back to its icon.
function mealPhotoKey(slotType) {
  const name = String(slotType ?? '').trim().toLowerCase();
  if (!name) return null;
  if (name.includes('snack')) return 'snack';
  return MEAL_PHOTO_KEYS.includes(name) ? name : null;
}

// A photo for a second spot on the same screen (Home's plan card) that is never the
// same as the one shown for `slotType` (Home's next-meal card).
function otherMealPhotoKey(slotType) {
  const taken = mealPhotoKey(slotType);
  return MEAL_PHOTO_KEYS.find((key) => key !== taken);
}

// One photo per catalog meal, stored as assets/images/meals/dishes/<slug>.jpg.
// The slug is the meal name in lower case, apostrophes dropped, other non-letters turned into dashes.
function dishPhotoSlug(mealName) {
  return String(mealName ?? '')
    .toLowerCase()
    .replace(/[’']/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '');
}

module.exports = { MEAL_PHOTO_KEYS, mealPhotoKey, otherMealPhotoKey, dishPhotoSlug };
