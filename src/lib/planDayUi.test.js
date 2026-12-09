const test = require('node:test');
const assert = require('node:assert/strict');
const { describeMealRow, needsChoice, macroLine, dayMark, orderedGlasses } = require('./planDayUi');

const options = [
  { mealId: 'a', name: 'Salmon and greens', calories: 560.4, proteinG: 38, carbsG: 22, fatG: 30 },
  { mealId: 'b', name: 'Tofu stir-fry', calories: 500, proteinG: 26, carbsG: 48, fatG: 18 },
];

test('meal rows describe eaten, skipped, chosen and still-to-choose meals', () => {
  assert.deepEqual(describeMealRow({ status: 'Completed', selectedMealId: 'a', options }), { state: 'eaten', subtitle: 'Salmon and greens · 560 kcal' });
  assert.deepEqual(describeMealRow({ status: 'Skipped', options }), { state: 'skipped', subtitle: 'Skipped' });
  assert.deepEqual(describeMealRow({ status: 'Planned', selectedMealId: 'b', options }), { state: 'chosen', subtitle: 'Tofu stir-fry · 500 kcal' });
  assert.deepEqual(describeMealRow({ status: 'Planned', options }), { state: 'choose', subtitle: 'Choose 1 of 2 options' });
  assert.equal(describeMealRow({ status: 'Planned', options: [] }).subtitle, 'No options yet');
});

test('ordered meals show the restaurant dish, or ask for one', () => {
  const slot = { status: 'Planned', preparationMode: 'Restaurant', options };
  assert.deepEqual(describeMealRow(slot, null), { state: 'chooseDish', subtitle: 'Ordering out · choose a dish' });
  assert.deepEqual(describeMealRow(slot, { name: 'Berry smoothie', restaurantName: 'Green Corner', calories: 219.6 }), {
    state: 'ordered',
    subtitle: 'Green Corner · Berry smoothie · ≈ 220 kcal',
  });
});

test('only meals that need a choice start open', () => {
  assert.equal(needsChoice({ state: 'choose' }), true);
  assert.equal(needsChoice({ state: 'chooseDish' }), true);
  for (const state of ['eaten', 'skipped', 'ordered', 'chosen']) assert.equal(needsChoice({ state }), false, state);
});

test('macro line and day marks', () => {
  assert.equal(macroLine(options[0]), 'P 38 · C 22 · F 30');
  assert.equal(dayMark({ isFlexibleDay: true, slots: [] }), 'free');
  assert.equal(dayMark({ slots: [{ status: 'Completed' }, { status: 'Completed' }] }), 'done');
  assert.equal(dayMark({ slots: [{ status: 'Completed' }, { status: 'Planned' }] }), null);
  assert.equal(dayMark({ slots: [] }), null);
});

test('water glasses come back in order', () => {
  const glasses = orderedGlasses({ intakes: [{ scheduledWaterId: 'b', sortOrder: 2 }, { scheduledWaterId: 'a', sortOrder: 1 }, { sortOrder: 3 }] });
  assert.deepEqual(glasses.map((glass) => glass.scheduledWaterId), ['a', 'b']);
  assert.deepEqual(orderedGlasses(null), []);
});

const { tabMark, defaultActiveSlot } = require('./planDayUi');

test('meal tab marks: done, ready, or needs a choice', () => {
  assert.equal(tabMark({ state: 'eaten' }), 'done');
  assert.equal(tabMark({ state: 'skipped' }), 'done');
  assert.equal(tabMark({ state: 'chosen' }), 'ready');
  assert.equal(tabMark({ state: 'ordered' }), 'ready');
  assert.equal(tabMark({ state: 'choose' }), 'needs');
  assert.equal(tabMark({ state: 'chooseDish' }), 'needs');
});

test('the first tab shown is the meal that needs you', () => {
  const slots = [
    { slotId: 'b', status: 'Completed', selectedMealId: 'a', options },
    { slotId: 'l', status: 'Planned', selectedMealId: 'b', options },
    { slotId: 'd', status: 'Planned', options },
  ];
  const rowFor = (slot) => describeMealRow(slot);
  assert.equal(defaultActiveSlot(slots, rowFor), 'd');
  assert.equal(defaultActiveSlot(slots.slice(0, 2), rowFor), 'l');
  assert.equal(defaultActiveSlot(slots.slice(0, 1), rowFor), 'b');
  assert.equal(defaultActiveSlot([], rowFor), null);
});
