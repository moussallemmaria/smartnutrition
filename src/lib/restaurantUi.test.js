const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickRecommend,
  pickDish,
  describeEmpty,
  describeMenuStatus,
  buildGoogleMapsUrl,
  isArabicText,
  dishPrimaryTitle,
  formatPrice,
  dedupeAllergenWarnings,
  confidenceRank,
} = require('./restaurantUi');

test('pickAccess defaults to Limited Free', () => {
  const access = pickAccess(null);
  assert.equal(access.accessMode, 'Limited');
  assert.equal(access.isAdvanced, false);
});

test('pickRecommend maps dishes and restaurants with menu status', () => {
  const result = pickRecommend({
    access: { planCode: 'Free', isPremium: false, accessMode: 'Limited', isAdvanced: false },
    mode: 'Limited',
    catalogRestaurantCount: 2,
    catalogDishCount: 1,
    osmAttribution: '© OpenStreetMap contributors',
    osmAttributionUrl: 'https://www.openstreetmap.org/copyright',
    restaurants: [
      {
        restaurantId: 'r1',
        name: 'Harbor',
        hasMenu: true,
        menuStatus: 'available',
        compatibleDishCount: 2,
        sampleDishNames: ['A'],
        latitude: 33.89,
        longitude: 35.48,
      },
    ],
    dishes: [
      {
        dishId: 'd1',
        restaurantId: 'r1',
        restaurantName: 'Harbor',
        dishName: 'Mante',
        displayName: 'Armenian Mante',
        caloriesRange: '500-700 kcal',
        allergenWarnings: ['Milk (AI estimate, confidence medium)'],
      },
    ],
    notes: [],
  });
  assert.equal(result.restaurants.length, 1);
  assert.equal(result.restaurants[0].hasMenu, true);
  assert.equal(result.dishes[0].displayName, 'Armenian Mante');
  assert.equal(result.osmAttribution.includes('OpenStreetMap'), true);
});

test('describeEmpty distinguishes missing menu from empty catalog', () => {
  assert.match(
    describeEmpty({ catalogRestaurantCount: 0, restaurants: [], dishes: [] }),
    /catalog is empty/i,
  );
  assert.match(
    describeEmpty({ catalogRestaurantCount: 2, catalogDishCount: 0, restaurants: [], dishes: [] }),
    /no menus have been imported/i,
  );
  assert.match(
    describeEmpty({
      catalogRestaurantCount: 2,
      catalogDishCount: 5,
      restaurants: [],
      dishes: [],
    }),
    /no dishes remain/i,
  );
});

test('describeMenuStatus avoids calling missing menu zero compatible', () => {
  assert.match(describeMenuStatus({ hasMenu: false, compatibleDishCount: 0 }), /not imported/i);
  assert.match(
    describeMenuStatus({ hasMenu: true, compatibleDishCount: 0 }),
    /no compatible dishes/i,
  );
});

test('buildGoogleMapsUrl uses coordinates then address fallback', () => {
  assert.equal(
    buildGoogleMapsUrl({ latitude: 33.8, longitude: 35.5, name: 'X' }),
    'https://www.google.com/maps/search/?api=1&query=33.8,35.5',
  );
  assert.match(
    buildGoogleMapsUrl({ name: 'Barbar', location: 'Hamra, Beirut' }),
    /maps\/search/,
  );
});

test('Arabic detection and dish title fallback', () => {
  assert.equal(isArabicText('منتي أرمني'), true);
  assert.equal(isArabicText('Mante'), false);
  assert.equal(dishPrimaryTitle({ displayName: 'منتي', dishName: 'Mante' }), 'منتي');
  assert.equal(formatPrice(18, 'USD'), '18 USD');
});

test('formatPrice prefers priceRaw and keeps LBP/USD without inventing FX', () => {
  assert.equal(formatPrice(450, 'LBP', '450,000 LBP'), '450,000 LBP');
  assert.equal(formatPrice(18, 'USD', '$18'), '$18');
  assert.equal(formatPrice(18, 'USD'), '18 USD');
  assert.equal(formatPrice(450000, 'LBP'), '450000 LBP');
  assert.equal(formatPrice(null, null), 'Price unavailable');
  assert.equal(formatPrice(12, null), 'Price unavailable');
  assert.equal(formatPrice(null, 'USD'), 'Price unavailable');
});

test('pickDish preserves price currency and priceRaw for Premium rendering', () => {
  const dish = pickDish({
    dishName: 'Beef Burger',
    price: 450000,
    currency: 'LBP',
    priceRaw: '450,000 LBP',
    reasons: ['Fits calorie target'],
  });
  assert.equal(dish.price, 450000);
  assert.equal(dish.currency, 'LBP');
  assert.equal(dish.priceRaw, '450,000 LBP');
  assert.equal(formatPrice(dish.price, dish.currency, dish.priceRaw), '450,000 LBP');

  const usd = pickDish({ dishName: 'Mante', price: 18, currency: 'USD', priceRaw: '$18' });
  assert.equal(formatPrice(usd.price, usd.currency, usd.priceRaw), '$18');

  const missing = pickDish({ dishName: 'Chef Special', price: null, currency: null });
  assert.equal(missing.price, null);
  assert.equal(formatPrice(missing.price, missing.currency, missing.priceRaw), 'Price unavailable');
});

test('pickRecommend maps Advanced Premium dish prices for UI rendering', () => {
  const result = pickRecommend({
    access: { planCode: 'Premium', isPremium: true, accessMode: 'Advanced', isAdvanced: true },
    mode: 'Advanced',
    dishes: [
      {
        dishId: '1',
        dishName: 'Beef Burger',
        price: 450000,
        currency: 'LBP',
        priceRaw: '450,000 LBP',
        reasons: ['Fits calorie target'],
        allergenWarnings: [],
        missingDataNotes: [],
        ingredientNames: [],
        ingredientDisplayNames: [],
        menuPhotoUrls: [],
      },
      {
        dishId: '2',
        dishName: 'Armenian Mante',
        price: 18,
        currency: 'USD',
        priceRaw: '$18',
        reasons: ['High protein'],
        allergenWarnings: [],
        missingDataNotes: [],
        ingredientNames: [],
        ingredientDisplayNames: [],
        menuPhotoUrls: [],
      },
      {
        dishId: '3',
        dishName: 'Chef Special',
        price: null,
        currency: null,
        priceRaw: null,
        reasons: ['Fits calorie target'],
        allergenWarnings: [],
        missingDataNotes: ['Recorded dish price is missing.'],
        ingredientNames: [],
        ingredientDisplayNames: [],
        menuPhotoUrls: [],
      },
    ],
    restaurants: [],
    notes: [],
  });

  assert.equal(result.mode, 'Advanced');
  assert.equal(result.access.isAdvanced, true);
  assert.equal(formatPrice(result.dishes[0].price, result.dishes[0].currency, result.dishes[0].priceRaw), '450,000 LBP');
  assert.equal(formatPrice(result.dishes[1].price, result.dishes[1].currency, result.dishes[1].priceRaw), '$18');
  assert.equal(formatPrice(result.dishes[2].price, result.dishes[2].currency, result.dishes[2].priceRaw), 'Price unavailable');
  assert.deepEqual(result.dishes[0].reasons, ['Fits calorie target']);
});

test('confidenceRank orders high > medium > low > unknown', () => {
  assert.equal(confidenceRank('high') > confidenceRank('medium'), true);
  assert.equal(confidenceRank('medium') > confidenceRank('low'), true);
  assert.equal(confidenceRank('low') > confidenceRank(null), true);
  assert.equal(confidenceRank(''), 0);
});

test('dedupeAllergenWarnings keeps one label per allergen with strongest confidence', () => {
  const warnings = dedupeAllergenWarnings([
    'Gluten (AI estimate, confidence medium)',
    'gluten (AI estimate, confidence high)',
    'Eggs (AI estimate, confidence low)',
    'Eggs (AI estimate, confidence medium)',
    'Milk (AI estimate)',
    'Fish (AI estimate, confidence high)',
  ]);
  assert.deepEqual(warnings, [
    'gluten (AI estimate, confidence high)',
    'Eggs (AI estimate, confidence medium)',
    'Milk (AI estimate)',
    'Fish (AI estimate, confidence high)',
  ]);
});

test('pickDish dedupes ingredient vs dish-level allergen warning strings', () => {
  const dish = pickDish({
    dishName: 'Beef Burger',
    allergenWarnings: [
      'Gluten (AI estimate, confidence high)',
      'Gluten (AI estimate, confidence medium)',
      'Eggs (AI estimate, confidence medium)',
      'Eggs (AI estimate, confidence medium)',
    ],
  });
  assert.deepEqual(dish.allergenWarnings, [
    'Gluten (AI estimate, confidence high)',
    'Eggs (AI estimate, confidence medium)',
  ]);
});
