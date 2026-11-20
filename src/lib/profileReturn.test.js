const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  DEFAULT_ROUTE,
  PLANNING_STEP_INDEX,
  PLANNING_STEP_NUMBER,
  resolveReturnRoute,
  resolveProfileStep,
  budgetEditPath,
} = require('./profileReturn');

test('known return target goes back to the nutrition review', () => {
  assert.equal(resolveReturnRoute('nutrition-assessment'), '/nutrition-assessment');
  assert.equal(resolveReturnRoute(['nutrition-assessment']), '/nutrition-assessment');
});

test('budget return target goes back to Budget Optimization', () => {
  assert.equal(resolveReturnRoute('budget'), '/budget');
  assert.equal(resolveReturnRoute(['budget']), '/budget');
});

test('missing or unknown targets fall back to the profile screen', () => {
  for (const value of [undefined, null, '', 'https://example.com', '/nutrition-assessment', 'constructor', '__proto__', 42]) {
    assert.equal(resolveReturnRoute(value), DEFAULT_ROUTE);
  }
});

test('Edit Budget deep-links to questionnaire step 9/11 Meals and budget', () => {
  assert.equal(PLANNING_STEP_NUMBER, 9);
  assert.equal(PLANNING_STEP_INDEX, 8);
  assert.equal(resolveProfileStep('planning', { hasExistingProfile: true }), 8);
  assert.equal(resolveProfileStep('budget', { hasExistingProfile: true }), 8);
  assert.equal(resolveProfileStep('9', { hasExistingProfile: true }), 8);
  assert.equal(resolveProfileStep(9, { hasExistingProfile: true }), 8);
  assert.match(budgetEditPath(), /step=planning/);
  assert.match(budgetEditPath(), /returnTo=budget/);
});

test('Edit Budget does not restart onboarding for users without a profile', () => {
  assert.equal(resolveProfileStep('planning', { hasExistingProfile: false }), null);
  assert.equal(resolveProfileStep('9', { hasExistingProfile: false }), null);
  assert.equal(resolveProfileStep(undefined, { hasExistingProfile: true }), null);
});

test('unrelated profile steps remain addressable without overwriting defaults', () => {
  assert.equal(resolveProfileStep('you', { hasExistingProfile: true }), 0);
  assert.equal(resolveProfileStep('1', { hasExistingProfile: true }), 0);
  assert.equal(resolveProfileStep('health', { hasExistingProfile: true }), 10);
});
