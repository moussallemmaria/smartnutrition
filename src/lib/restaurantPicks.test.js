const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  activePicks,
  parsePickRecord,
  pickKey,
  rangeMidpoint,
  restaurantSlotIds,
  toPickRecord,
} = require('./restaurantPicks');

test('pick keys are safe for SecureStore', () => {
  assert.equal(pickKey('7571c0b5-1915-4376-b842-e047dbc093da'), 'smartnutrition.restaurantPick.7571c0b5-1915-4376-b842-e047dbc093da');
  assert.equal(pickKey('a/b c'), 'smartnutrition.restaurantPick.abc');
  assert.equal(pickKey(''), null);
  assert.equal(pickKey(null), null);
});

test('range midpoint reads AI ranges and single values only', () => {
  assert.equal(rangeMidpoint('450-550'), 500);
  assert.equal(rangeMidpoint('520'), 520);
  assert.equal(rangeMidpoint('12.5 - 17.5 g'), 15);
  assert.equal(rangeMidpoint('about 1, 2 or 3'), null);
  assert.equal(rangeMidpoint(null), null);
});

test('pick record keeps exact values and falls back to range midpoints', () => {
  assert.deepEqual(
    toPickRecord({
      dishId: 'd1',
      dishName: 'beef burger',
      displayName: 'Beef Burger',
      restaurantName: 'Barbar',
      estimatedCalories: null,
      caloriesRange: '600-700',
      proteinG: 30,
      carbsRange: '40-50',
      fatG: null,
      fatRange: null,
    }),
    {
      dishId: 'd1',
      name: 'Beef Burger',
      restaurantName: 'Barbar',
      calories: 650,
      caloriesEstimated: true,
      proteinG: 30,
      carbsG: 45,
      fatG: null,
    },
  );
  assert.equal(toPickRecord({ dishName: 'no id' }), null);
});

test('stored picks round-trip and bad values are ignored', () => {
  const record = toPickRecord({ dishId: 'd2', dishName: 'Salad', restaurantName: 'Liza', estimatedCalories: 300 });
  assert.deepEqual(parsePickRecord(JSON.stringify(record)), record);
  assert.equal(parsePickRecord('not json'), null);
  assert.equal(parsePickRecord(JSON.stringify({ name: 'no dish id' })), null);
  assert.equal(parsePickRecord(null), null);
});

test('only meals still set to ordering keep their picks', () => {
  const plan = {
    days: [
      { slots: [{ slotId: 'a', preparationMode: 'Restaurant' }, { slotId: 'b', preparationMode: 'Home' }] },
      { slots: [{ slotId: 'c', preparationMode: 'Restaurant' }] },
    ],
  };
  assert.deepEqual(restaurantSlotIds(plan), ['a', 'c']);
  const picks = { a: { dishId: 'd1' }, b: { dishId: 'd2' } };
  assert.deepEqual(activePicks(plan, picks), { a: { dishId: 'd1' } });
  assert.deepEqual(restaurantSlotIds(null), []);
});
