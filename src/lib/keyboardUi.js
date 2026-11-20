// Shared keyboard helpers for form screens (profile budget step and similar).

const BUDGET_KEYBOARD_ACCESSORY_ID = 'smartnutrition.profile.dailyBudget';

/** Dismiss the keyboard without submitting or saving a form. */
function dismissKeyboardOnly(KeyboardApi) {
  if (KeyboardApi && typeof KeyboardApi.dismiss === 'function') {
    KeyboardApi.dismiss();
  }
  return { submitted: false, saved: false };
}

/**
 * Selecting currency while the numeric keyboard is open should dismiss the
 * keyboard and keep the typed daily budget unchanged.
 */
function selectBudgetCurrency(form, currency, KeyboardApi) {
  dismissKeyboardOnly(KeyboardApi);
  return {
    ...form,
    dailyBudget: form?.dailyBudget ?? '',
    budgetCurrency: currency,
  };
}

/** True when the budget field should attach an iOS Done accessory (no return key on decimal-pad). */
function needsNumericDoneAccessory(keyboardType) {
  return keyboardType === 'decimal-pad' || keyboardType === 'number-pad' || keyboardType === 'numeric';
}

module.exports = {
  BUDGET_KEYBOARD_ACCESSORY_ID,
  dismissKeyboardOnly,
  selectBudgetCurrency,
  needsNumericDoneAccessory,
};
