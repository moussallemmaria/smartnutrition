const test = require('node:test');
const assert = require('node:assert/strict');
const { checklistProgress, firstSentence, profileChips } = require('./nutritionPageUi');

test('nutrition page: the short direction line is the first sentence of the server text', () => {
  assert.equal(
    firstSentence('Keep a steady, balanced intake to maintain your weight. Spread protein across meals.'),
    'Keep a steady, balanced intake to maintain your weight.',
  );
  assert.equal(firstSentence('No full stop here'), 'No full stop here');
  assert.equal(firstSentence(''), '');
  const long = firstSentence('Aim for a gentle calorie deficit with plenty of protein, fibre-rich vegetables, whole grains and healthy fats every single day of the week.', 60);
  assert.ok(long.endsWith('…'));
  assert.ok(long.length <= 60);
});

test('nutrition page: profile chips and checklist progress', () => {
  assert.deepEqual(
    profileChips({ allergyNames: ['Peanuts'], dietaryPreferenceNames: ['Mediterranean'], foodDislikes: ['olives'], medicalConditionNames: [] }),
    ['Peanuts allergy', 'Mediterranean', 'Dislikes olives'],
  );
  assert.deepEqual(profileChips(null), []);
  assert.deepEqual(checklistProgress([{ done: true }, { done: false }, { done: true }]), { done: 2, total: 3 });
});
