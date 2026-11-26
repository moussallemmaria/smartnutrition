const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickFavorite,
  pickFavoritesList,
  pickFavoriteStatus,
  describeFavoritesState,
  mealTypeIcon,
  favoriteHeartLabel,
  favoriteHeartGlyph,
  isArabicText,
  nutritionLine,
} = require('./favoritesUi');

// FR-031 fixtures — synthetic only.
const FIXTURE_MEAL = Object.freeze({
  mealId: '11111111-1111-1111-1111-111111111111',
  name: 'Grilled Chicken Bowl',
  mealType: 'Lunch',
  calories: 420,
  proteinG: 35,
  carbsG: 30,
  fatG: 12,
  servingSize: '1 bowl',
  cuisines: ['Lebanese'],
  savedAt: '2026-11-21T10:00:00Z',
  isAvailable: true,
});

test('pickFavorite maps catalog fields without inventing nutrition', () => {
  const item = pickFavorite(FIXTURE_MEAL);
  assert.equal(item.mealId, FIXTURE_MEAL.mealId);
  assert.equal(item.name, 'Grilled Chicken Bowl');
  assert.equal(item.mealType, 'Lunch');
  assert.equal(item.calories, 420);
  assert.deepEqual(item.cuisines, ['Lebanese']);
  assert.equal(item.isAvailable, true);
  assert.equal(pickFavorite(null), null);
});

test('pickFavoritesList and status', () => {
  const list = pickFavoritesList({ items: [FIXTURE_MEAL] });
  assert.equal(list.items.length, 1);
  assert.equal(pickFavoritesList(null).items.length, 0);
  assert.equal(pickFavoriteStatus({ mealId: FIXTURE_MEAL.mealId, isFavorite: true }).isFavorite, true);
  assert.equal(pickFavoriteStatus(null).isFavorite, false);
});

test('describeFavoritesState covers loading error empty ready', () => {
  assert.equal(describeFavoritesState({ loading: true }), 'loading');
  assert.equal(describeFavoritesState({ error: { title: 'x' } }), 'error');
  assert.equal(describeFavoritesState({ items: [] }), 'empty');
  assert.equal(describeFavoritesState({ items: [pickFavorite(FIXTURE_MEAL)] }), 'ready');
});

test('heart labels glyphs and Arabic detection', () => {
  assert.equal(favoriteHeartGlyph(true), '♥');
  assert.equal(favoriteHeartGlyph(false), '♡');
  assert.match(favoriteHeartLabel(false, 'Soup'), /Save Soup/);
  assert.match(favoriteHeartLabel(true, 'Soup'), /Remove Soup/);
  assert.equal(mealTypeIcon('Breakfast'), '🍳');
  assert.equal(isArabicText('وجبات مفضلة'), true);
  assert.equal(isArabicText('Favorites'), false);
});

test('nutritionLine uses only provided macros', () => {
  assert.equal(nutritionLine(pickFavorite(FIXTURE_MEAL)), '420 kcal · P 35 g · C 30 g · F 12 g');
  assert.equal(nutritionLine(pickFavorite({ name: 'X', isAvailable: false })), '');
});

test('unavailable favorite stays graceful for list cards', () => {
  const unavailable = pickFavorite({
    mealId: '22222222-2222-2222-2222-222222222222',
    name: 'Meal unavailable',
    mealType: '',
    isAvailable: false,
    cuisines: [],
  });
  assert.equal(unavailable.isAvailable, false);
  assert.equal(unavailable.name, 'Meal unavailable');
});

test('RTL-friendly Arabic meal names keep direction helper true', () => {
  const arabic = pickFavorite({
    ...FIXTURE_MEAL,
    name: 'سلطة لبنانية',
  });
  assert.equal(isArabicText(arabic.name), true);
});
