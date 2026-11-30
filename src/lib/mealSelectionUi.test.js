const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  selectionPresentation,
  withPendingSelection,
  clearPendingSlot,
  confirmLabel,
  statusTag,
  dayTotalsWithPending,
} = require('./mealSelectionUi.js');

const breakfast = {
  slotId: 'slot-b',
  slotType: 'Breakfast',
  selectedMealId: null,
  options: [
    { mealId: 'm1', name: 'Foul', calories: 400, proteinG: 20, carbsG: 50, fatG: 10 },
    { mealId: 'm2', name: 'Oats', calories: 350, proteinG: 15, carbsG: 55, fatG: 8 },
  ],
};

test('checkmark / presentation updates immediately for a pending pick', () => {
  const pending = withPendingSelection({}, 'slot-b', 'm1', null);
  assert.deepEqual(pending, { 'slot-b': 'm1' });
  const view = selectionPresentation(breakfast, pending['slot-b']);
  assert.equal(view.displaySelectedId, 'm1');
  assert.equal(view.isPending, true);
  assert.equal(view.canConfirm, true);
  assert.equal(statusTag(view), 'Selected');
});

test('changing a pending selection updates UI state without API side effects', () => {
  let pending = withPendingSelection({}, 'slot-b', 'm1', null);
  pending = withPendingSelection(pending, 'slot-b', 'm2', null);
  assert.deepEqual(pending, { 'slot-b': 'm2' });
  assert.equal(selectionPresentation(breakfast, pending['slot-b']).displaySelectedId, 'm2');
});

test('selecting the already-saved option clears pending and does not need confirm', () => {
  const saved = { ...breakfast, selectedMealId: 'm1' };
  const pending = withPendingSelection({ 'slot-b': 'm2' }, 'slot-b', 'm1', 'm1');
  assert.equal('slot-b' in pending, false);
  const view = selectionPresentation(saved, pending['slot-b']);
  assert.equal(view.canConfirm, false);
  assert.equal(view.isConfirmed, true);
  assert.equal(statusTag(view), 'Confirmed');
});

test('confirm Breakfast does not change Lunch pending state', () => {
  let pending = withPendingSelection({}, 'slot-b', 'm1', null);
  pending = withPendingSelection(pending, 'slot-l', 'm9', null);
  pending = clearPendingSlot(pending, 'slot-b');
  assert.deepEqual(pending, { 'slot-l': 'm9' });
});

test('failed confirmation keeps pending selection for retry', () => {
  const pending = withPendingSelection({}, 'slot-b', 'm2', null);
  // Simulate failed save: pending map unchanged.
  assert.equal(selectionPresentation(breakfast, pending['slot-b']).canConfirm, true);
  assert.equal(confirmLabel('Breakfast', selectionPresentation(breakfast, pending['slot-b']), false), 'Confirm Breakfast');
  assert.equal(confirmLabel('Breakfast', selectionPresentation(breakfast, pending['slot-b']), true), 'Saving Breakfast…');
});

test('day totals include pending picks immediately', () => {
  const day = {
    slots: [
      breakfast,
      {
        slotId: 'slot-l',
        slotType: 'Lunch',
        selectedMealId: 'm3',
        options: [{ mealId: 'm3', calories: 500, proteinG: 30, carbsG: 40, fatG: 20 }],
      },
    ],
  };
  const pending = { 'slot-b': 'm1' };
  const totals = dayTotalsWithPending(day, pending);
  assert.equal(totals.chosen, 2);
  assert.equal(totals.calories, 900);
});

test('switching conceptual dates keeps pending keyed by slot id', () => {
  const pending = withPendingSelection(
    withPendingSelection({}, 'day1-breakfast', 'm1', null),
    'day2-breakfast',
    'm2',
    null,
  );
  assert.equal(pending['day1-breakfast'], 'm1');
  assert.equal(pending['day2-breakfast'], 'm2');
  assert.equal(
    selectionPresentation({ slotId: 'day1-breakfast', selectedMealId: null }, pending['day1-breakfast'])
      .displaySelectedId,
    'm1',
  );
});

test('confirm labels are category-specific', () => {
  const pendingView = selectionPresentation(breakfast, 'm1');
  assert.equal(confirmLabel('Breakfast', pendingView, false), 'Confirm Breakfast');
  assert.equal(confirmLabel('Lunch', pendingView, false), 'Confirm Lunch');
  assert.equal(confirmLabel('Dinner', pendingView, false), 'Confirm Dinner');
  assert.equal(confirmLabel('Drink', pendingView, false), 'Confirm Drink');
  const saved = selectionPresentation({ ...breakfast, selectedMealId: 'm1' }, undefined);
  assert.equal(confirmLabel('Breakfast', saved, false), 'Breakfast confirmed');
});

test('only the confirmed slot clears; other categories stay pending', () => {
  let pending = {};
  pending = withPendingSelection(pending, 'slot-b', 'm1', null);
  pending = withPendingSelection(pending, 'slot-l', 'm3', null);
  pending = withPendingSelection(pending, 'slot-d', 'm4', null);
  pending = withPendingSelection(pending, 'slot-drink', 'm5', null);
  // Confirm Breakfast only.
  pending = clearPendingSlot(pending, 'slot-b');
  assert.equal('slot-b' in pending, false);
  assert.deepEqual(pending, {
    'slot-l': 'm3',
    'slot-d': 'm4',
    'slot-drink': 'm5',
  });
});

test('unconfirmed pending pick never equals a persisted selection needing swap quota', () => {
  // Tap path only mutates local pending; canConfirm gates the single selectMeal call.
  const pending = withPendingSelection({}, 'slot-b', 'm1', null);
  const view = selectionPresentation(breakfast, pending['slot-b']);
  assert.equal(view.isPending, true);
  assert.equal(view.canConfirm, true);
  // Re-tapping the same option keeps a single pending entry (no duplicate work).
  const again = withPendingSelection(pending, 'slot-b', 'm1', null);
  assert.deepEqual(again, { 'slot-b': 'm1' });
});

// FR-034: ordered meals are counted separately, not as unchosen home meals.
const { dayTotalsWithPending: totalsFr034 } = require('./mealSelectionUi');

test('day totals count ordered meals separately', () => {
  const totals = totalsFr034({
    slots: [
      { slotId: 'a', preparationMode: 'Home', selectedMealId: 'm1', options: [{ mealId: 'm1', calories: 400, proteinG: 20, carbsG: 40, fatG: 10 }] },
      { slotId: 'b', preparationMode: 'Restaurant', selectedMealId: null, options: [{ mealId: 'm2', calories: 600 }] },
      { slotId: 'c', preparationMode: 'Home', selectedMealId: null, options: [] },
    ],
  }, {});
  assert.equal(totals.slots, 3);
  assert.equal(totals.chosen, 1);
  assert.equal(totals.ordering, 1);
  assert.equal(totals.calories, 400);
});

test('a chosen restaurant dish counts as chosen with its calories', () => {
  const day = {
    slots: [
      { slotId: 'a', preparationMode: 'Home', selectedMealId: 'm1', options: [{ mealId: 'm1', calories: 400, proteinG: 20 }] },
      { slotId: 'b', preparationMode: 'Restaurant', selectedMealId: null, options: [] },
    ],
  };
  const totals = totalsFr034(day, {}, { b: { dishId: 'd1', calories: 550, proteinG: 30, carbsG: null, fatG: 12 } });
  assert.equal(totals.chosen, 2);
  assert.equal(totals.calories, 950);
  assert.equal(totals.proteinG, 50);
  assert.equal(totals.fatG, 12);
  assert.equal(totals.ordering, 1);
});
