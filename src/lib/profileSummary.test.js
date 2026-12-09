const test = require('node:test');
const assert = require('node:assert/strict');
const {
  displayName,
  summarizeActivity,
  summarizeFood,
  summarizePlanning,
  summarizeHealth,
  summarizeSignIn,
  summarizeTracking,
} = require('./profileSummary');

test('display name capitalizes each word', () => {
  assert.equal(displayName('maria moussallem'), 'Maria Moussallem');
  assert.equal(displayName('  maria '), 'Maria');
  assert.equal(displayName(null), '');
});

test('activity and planning summaries skip missing parts', () => {
  assert.equal(summarizeActivity({ activity: 'Sedentary', workout: null, goal: 'Maintain weight' }), 'Sedentary · Maintain weight');
  assert.equal(summarizeActivity({}), 'Not set yet');
  assert.equal(summarizePlanning({ mealsPerDay: 3, budget: null, timeZone: 'Asia/Beirut' }), '3 meals a day · Asia/Beirut');
  assert.equal(summarizePlanning({ mealsPerDay: 1 }), '1 meal a day');
  assert.equal(summarizePlanning({}), 'Not set yet');
});

test('food summary counts allergies and dislikes and lists preferences', () => {
  assert.equal(summarizeFood({ preferences: ['High-protein'], cuisines: ['Lebanese'] }), 'High-protein · Lebanese');
  assert.equal(summarizeFood({ allergies: ['Peanuts'], dislikes: ['Olives', 'Liver'] }), '1 allergy · 2 dislikes');
  assert.equal(summarizeFood({}), 'No preferences yet');
});

test('health, sign-in and tracking summaries', () => {
  assert.equal(summarizeHealth([]), 'No medical conditions');
  assert.equal(summarizeHealth([{ reviewStatus: 'Pending' }, { reviewStatus: 'Reviewed' }]), '2 conditions · 1 awaiting review');
  assert.equal(summarizeHealth([{ reviewStatus: 'Reviewed' }]), '1 condition · reviewed');
  assert.equal(summarizeSignIn([{ provider: 'email' }]), 'Email · Google not linked');
  assert.equal(summarizeSignIn([{ provider: 'google' }]), 'Email · Google linked');
  assert.equal(summarizeTracking({ foodLogCount: 2, waterLogCount: 5, activityLogCount: 1 }), '2 meals · 5 water · 1 activity');
  assert.equal(summarizeTracking(null), 'Synced with your login');
});
