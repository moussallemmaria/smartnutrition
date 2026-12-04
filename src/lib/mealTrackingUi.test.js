const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  canMarkCompleted,
  canUndoCompletion,
  completionLabel,
  completionTag,
  dayCompletedTotals,
  isSlotCompleted,
} = require('./mealTrackingUi');

test('FR-043 completion requires a saved home selection and is separate from Planned', () => {
  assert.equal(canMarkCompleted({ selectedMealId: 'm1', status: 'Planned', preparationMode: 'Home' }), true);
  assert.equal(canMarkCompleted({ selectedMealId: null, status: 'Planned' }), false);
  assert.equal(canMarkCompleted({ selectedMealId: 'm1', status: 'Completed' }), false);
  assert.equal(canMarkCompleted({ selectedMealId: 'm1', status: 'Planned', preparationMode: 'Restaurant' }), false);
  assert.equal(isSlotCompleted({ status: 'Completed' }), true);
  assert.equal(canUndoCompletion({ status: 'Completed' }), true);
  assert.equal(completionTag({ status: 'Completed' }), 'Completed');
  assert.equal(completionLabel({ status: 'Planned', selectedMealId: 'm1' }, false), 'Mark as completed');
  assert.equal(completionLabel({ status: 'Completed' }, true), 'Updating…');
});

test('FR-043 completed totals only include Completed slots', () => {
  const day = {
    slots: [
      {
        slotId: 'a',
        status: 'Completed',
        selectedMealId: 'm1',
        preparationMode: 'Home',
        options: [{ mealId: 'm1', calories: 400, proteinG: 20, carbsG: 40, fatG: 10 }],
      },
      {
        slotId: 'b',
        status: 'Planned',
        selectedMealId: 'm2',
        preparationMode: 'Home',
        options: [{ mealId: 'm2', calories: 500, proteinG: 25, carbsG: 50, fatG: 15 }],
      },
    ],
  };
  const totals = dayCompletedTotals(day);
  assert.equal(totals.completed, 1);
  assert.equal(totals.calories, 400);
  assert.equal(totals.proteinG, 20);
});

test('plan screen and API wire FR-043 completion', () => {
  const screen = fs.readFileSync(path.join(__dirname, '../app/plan.js'), 'utf8');
  assert.match(screen, /setMealSlotStatus/);
  assert.match(screen, /Mark as completed|canMarkCompleted/);
  assert.match(screen, /dayCompletedTotals/);
  const api = fs.readFileSync(path.join(__dirname, '../api/mealPlan.js'), 'utf8');
  assert.match(api, /\/status/);
  assert.match(api, /setMealSlotStatus/);
});
