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

// FR-033: source recipes and outdated lists.
const { describeOutdatedList, formatUsedIn } = require('./groceryUi.js');
const { pickList: pickListFr033 } = require('./groceryUi.js');

test('maps servings, usedIn and freshness from the API', () => {
  const list = pickListFr033({
    items: [{
      itemId: 'i1',
      name: 'Oats',
      quantityGrams: 120,
      servings: 3,
      usedIn: [{ mealId: 'm1', mealName: ' Porridge ', servings: 3 }, { mealId: 'm2', mealName: '', servings: 1 }],
    }],
    isOutdated: true,
    addedItemCount: 1,
    changedItemCount: 2,
  });
  assert.equal(list.items[0].servings, 3);
  assert.deepEqual(list.items[0].usedIn, [{ mealId: 'm1', mealName: 'Porridge', servings: 3 }]);
  assert.equal(list.isOutdated, true);
  assert.equal(list.addedItemCount, 1);
  assert.equal(list.removedItemCount, 0);
  assert.equal(list.changedItemCount, 2);
});

test('older responses without FR-033 fields stay current with no sources', () => {
  const list = pickListFr033({ items: [{ itemId: 'i1', name: 'Rice', quantityGrams: 100 }] });
  assert.equal(list.isOutdated, false);
  assert.deepEqual(list.items[0].usedIn, []);
  assert.equal(formatUsedIn(list.items[0]), null);
  assert.equal(describeOutdatedList(list), null);
});

test('formats the recipes an item is used in', () => {
  assert.equal(
    formatUsedIn({ usedIn: [{ mealName: 'Porridge', servings: 3 }, { mealName: 'Oat cookies', servings: 1 }] }),
    'Used in: Porridge × 3, Oat cookies',
  );
  assert.equal(formatUsedIn(null), null);
});

test('outdated banner explains what changed', () => {
  assert.deepEqual(
    describeOutdatedList({ isOutdated: true, changedItemCount: 2, addedItemCount: 1, removedItemCount: 1 }),
    {
      title: 'Your meal choices changed',
      body: 'Regenerate to match your plan: 2 items changed amount, 1 new item, 1 item no longer needed.',
    },
  );
  assert.equal(
    describeOutdatedList({ isOutdated: true, changedItemCount: 0, addedItemCount: 0, removedItemCount: 0 }).body,
    'Regenerate to match your plan.',
  );
  assert.equal(describeOutdatedList({ isOutdated: false }), null);
});

test('aisleFor sorts catalog foods into aisles and defaults to pantry', () => {
  const { aisleFor } = require('./groceryUi.js');
  assert.equal(aisleFor('Chicken breast, grilled'), 'protein');
  assert.equal(aisleFor('Eggs, boiled'), 'protein');
  assert.equal(aisleFor('Eggplant, roasted'), 'produce');
  assert.equal(aisleFor('Feta cheese'), 'dairy');
  assert.equal(aisleFor('Labneh'), 'dairy');
  assert.equal(aisleFor('Lettuce, mixed greens'), 'produce');
  assert.equal(aisleFor('Lemon juice'), 'produce');
  assert.equal(aisleFor('Peanut butter'), 'pantry');
  assert.equal(aisleFor('Chickpeas, cooked'), 'pantry');
  assert.equal(aisleFor('Whole wheat pita bread'), 'pantry');
  assert.equal(aisleFor('Firm tofu'), 'protein');
  assert.equal(aisleFor(''), 'pantry');
});

test('groupByAisle keeps aisle order and drops empty aisles', () => {
  const { groupByAisle } = require('./groceryUi.js');
  const groups = groupByAisle([{ name: 'Quinoa, cooked' }, { name: 'Spinach' }, { name: 'Salmon, baked' }]);
  assert.deepEqual(groups.map((g) => g.key), ['produce', 'protein', 'pantry']);
  assert.equal(groups[0].items[0].name, 'Spinach');
  assert.deepEqual(groupByAisle(null), []);
});
