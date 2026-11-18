const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickRecommend,
  formatPrice,
  describeEmpty,
} = require('./restaurantUi.js');

test('pickAccess defaults to Limited Free', () => {
  const access = pickAccess(null);
  assert.equal(access.accessMode, 'Limited');
  assert.equal(access.isAdvanced, false);
});

test('pickRecommend maps dishes and restaurants', () => {
  const result = pickRecommend({
    access: { planCode: 'Premium', isPremium: true, accessMode: 'Advanced', isAdvanced: true },
    mode: 'Advanced',
    catalogRestaurantCount: 1,
    catalogDishCount: 2,
    restaurants: [{ restaurantId: 'r1', name: 'Harbor', compatibleDishCount: 2, sampleDishNames: ['A'] }],
    dishes: [{ dishId: 'd1', restaurantId: 'r1', restaurantName: 'Harbor', dishName: 'Chicken', price: 12, currency: 'USD' }],
    notes: ['note'],
  });
  assert.equal(result.mode, 'Advanced');
  assert.equal(result.restaurants.length, 1);
  assert.equal(result.dishes[0].dishName, 'Chicken');
  assert.equal(formatPrice(12, 'USD'), '12 USD');
  assert.equal(formatPrice(null, 'USD'), 'Price not recorded');
});

test('describeEmpty explains empty catalog', () => {
  assert.match(
    describeEmpty({ catalogRestaurantCount: 0, restaurants: [], dishes: [] }),
    /catalog is empty/i,
  );
});
