const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickList,
  formatGrams,
  formatCost,
  describeListState,
  premiumOptimizedPrompt,
  withItemChecked,
  countConfirmedHomeMeals,
} = require('./groceryUi.js');

test('access defaults safely for Free basic', () => {
  const access = pickAccess(null);
  assert.equal(access.listType, 'Basic');
  assert.equal(access.isOptimized, false);
  assert.equal(premiumOptimizedPrompt(access)?.includes('Premium'), true);
  assert.equal(premiumOptimizedPrompt({ ...access, isOptimized: true }), null);
});

test('list pick maps items quantities and notes without inventing food', () => {
  const list = pickList({
    groceryListId: 'g1',
    planId: 'p1',
    listType: 'Basic',
    items: [{ itemId: 'i1', name: 'Oats', quantityGrams: 250, isChecked: false, mealCount: 2 }],
    selectedMealCount: 2,
    notes: ['Built from 2 confirmed home-cooking meals.'],
    access: { planCode: 'Free', isPremium: false, accessMode: 'Basic', isOptimized: false, listType: 'Basic' },
  });
  assert.equal(list.items[0].name, 'Oats');
  assert.equal(list.items[0].quantityGrams, 250);
  assert.equal(list.selectedMealCount, 2);
  assert.equal(formatGrams(250), '250 g');
  assert.equal(formatGrams(1500), '1.5 kg');
  assert.equal(formatCost(3.5, 'USD'), 'USD 3.50');
});

test('loading empty and error states are distinct', () => {
  assert.equal(describeListState({ loading: true }), 'loading');
  assert.equal(describeListState({ loading: false, error: { title: 'x' } }), 'error');
  assert.equal(describeListState({ loading: false, noPlan: true }), 'no-plan');
  assert.equal(describeListState({ loading: false, list: null }), 'empty');
  assert.equal(
    describeListState({
      loading: false,
      list: { items: [] },
    }),
    'empty-items',
  );
  assert.equal(
    describeListState({
      loading: false,
      list: { items: [{ itemId: '1' }] },
    }),
    'ready',
  );
});

test('checking an item updates only that line for refresh UX', () => {
  const list = pickList({
    groceryListId: 'g1',
    items: [
      { itemId: 'a', name: 'Rice', quantityGrams: 100, isChecked: false },
      { itemId: 'b', name: 'Milk', quantityGrams: 200, isChecked: false },
    ],
    access: {},
  });
  const next = withItemChecked(list, 'a', true);
  assert.equal(next.items[0].isChecked, true);
  assert.equal(next.items[1].isChecked, false);
});

test('confirmed home meals ignore empty selections', () => {
  assert.equal(
    countConfirmedHomeMeals({
      days: [
        {
          slots: [
            { selectedMealId: 'm1' },
            { selectedMealId: null },
            { selectedMealId: 'm2' },
          ],
        },
      ],
    }),
    2,
  );
  assert.equal(countConfirmedHomeMeals(null), 0);
});
