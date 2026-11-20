const test = require('node:test');
const assert = require('node:assert/strict');
const {
  BUDGET_KEYBOARD_ACCESSORY_ID,
  dismissKeyboardOnly,
  selectBudgetCurrency,
  needsNumericDoneAccessory,
} = require('./keyboardUi');

test('Done accessory id is stable for the daily budget field', () => {
  assert.equal(typeof BUDGET_KEYBOARD_ACCESSORY_ID, 'string');
  assert.match(BUDGET_KEYBOARD_ACCESSORY_ID, /dailyBudget/);
  assert.equal(needsNumericDoneAccessory('decimal-pad'), true);
  assert.equal(needsNumericDoneAccessory('number-pad'), true);
  assert.equal(needsNumericDoneAccessory('default'), false);
});

test('dismissKeyboardOnly dismisses without submitting or saving', () => {
  let dismissed = 0;
  const result = dismissKeyboardOnly({ dismiss: () => { dismissed += 1; } });
  assert.equal(dismissed, 1);
  assert.equal(result.submitted, false);
  assert.equal(result.saved, false);
});

test('selecting currency while the keyboard is open keeps the typed budget', () => {
  let dismissed = 0;
  const form = {
    dailyBudget: '25.50',
    budgetCurrency: null,
    preferredMealsPerDay: 3,
  };
  const next = selectBudgetCurrency(form, 'USD', { dismiss: () => { dismissed += 1; } });
  assert.equal(dismissed, 1);
  assert.equal(next.dailyBudget, '25.50');
  assert.equal(next.budgetCurrency, 'USD');
  assert.equal(next.preferredMealsPerDay, 3);
  assert.equal(form.dailyBudget, '25.50');
});

test('changing currency preserves budget for the subsequent save payload', () => {
  const form = {
    dailyBudget: '40',
    budgetCurrency: 'LBP',
    preferredMealsPerDay: 3,
  };
  const afterCurrency = selectBudgetCurrency(form, 'USD', { dismiss() {} });
  assert.equal(afterCurrency.dailyBudget, '40');
  assert.equal(afterCurrency.budgetCurrency, 'USD');

  // Mirrors profileForm.requestFromForm budget fields used on Save.
  const budget = Number(String(afterCurrency.dailyBudget).trim().replace(',', '.'));
  const savePayload = {
    dailyBudget: Number.isFinite(budget) ? budget : null,
    budgetCurrency: afterCurrency.budgetCurrency,
  };
  assert.equal(savePayload.dailyBudget, 40);
  assert.equal(savePayload.budgetCurrency, 'USD');
});

test('budget without currency remains incomplete until a currency is chosen', () => {
  const form = {
    dailyBudget: '15',
    budgetCurrency: null,
  };
  assert.equal(Boolean(form.dailyBudget.trim()) && !form.budgetCurrency, true);
  const fixed = selectBudgetCurrency(form, 'LBP', { dismiss() {} });
  assert.equal(fixed.dailyBudget, '15');
  assert.equal(fixed.budgetCurrency, 'LBP');
  assert.equal(Boolean(fixed.dailyBudget.trim()) && !fixed.budgetCurrency, false);
});
