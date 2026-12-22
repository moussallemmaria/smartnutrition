// FR-082 Goal Modification: the goal can be edited from Profile, saving refreshes cached data,
// and an outdated assessment sends the user to recalculate before a new plan.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { pickNextStep } = require('./homeToday');

const edit = fs.readFileSync(path.join(__dirname, '..', 'app', 'profile', 'edit.js'), 'utf8');

test('the profile editor has a goal step that saves through the profile API', () => {
  assert.match(edit, /key: 'goal'/);
  assert.match(edit, /What's your goal\?/);
  assert.match(edit, /options=\{options\.goals\} value=\{form\.goal\} onChange=\{set\('goal'\)\}/);
  assert.match(edit, /<FieldError message=\{fieldErrors\.goal\} \/>/);
  // Save, then drop cached user data so Home, Plan and Progress reload with the new goal.
  assert.match(edit, /await saveProfile\(tokenRef\.current, requestFromForm\(form\)\)[\s\S]*?invalidateUserData\(\)/);
});

test('after a goal change the next step is to recalculate, even with a current plan', () => {
  const readiness = { canGeneratePlan: false, planBlockers: [{ code: 'AssessmentOutdated', message: 'x' }] };
  for (const hasPlan of [false, true]) {
    const step = pickNextStep({ hasProfile: true, readiness, hasPlan });
    assert.equal(step.key, 'recalculate');
    assert.equal(step.href, '/nutrition-assessment');
  }
});
