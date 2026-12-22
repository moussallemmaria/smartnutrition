const test = require('node:test');
const assert = require('node:assert/strict');
const { EXPIRED_PLAN_MESSAGE, pickExpiredPlan } = require('./planExpiryUi');
const { pickReadiness, pickAssessmentFields } = require('./nutritionAssessmentUi');
const { pickNextStep } = require('./homeToday');

test('FR-082 expiry notice is read only when the server reports an expired plan', () => {
  assert.equal(pickExpiredPlan({}), null);
  assert.equal(pickAssessmentFields({ assessmentId: 'a' }).expiredPlan, null);
  const picked = pickAssessmentFields({ assessmentId: 'a', expiredPlan: { planId: 'p', expiredOn: '2026-12-22' } }).expiredPlan;
  assert.equal(picked.planId, 'p');
  assert.equal(picked.message, EXPIRED_PLAN_MESSAGE);
  assert.match(EXPIRED_PLAN_MESSAGE, /expired because your nutritional targets changed/);
});

test('FR-082 Home offers a replacement plan after expiry, and the normal step otherwise', () => {
  const base = { canGeneratePlan: true, planBlockers: [] };
  const expired = pickReadiness({ ...base, expiredPlan: { planId: 'p' } });
  const step = pickNextStep({ hasProfile: true, readiness: expired, hasPlan: false });
  assert.equal(step.key, 'planExpired');
  assert.equal(step.href, '/plan');
  assert.equal(step.actionLabel, 'Generate new plan');
  assert.equal(pickNextStep({ hasProfile: true, readiness: pickReadiness(base), hasPlan: false }).key, 'readyForPlan');
  assert.equal(pickNextStep({ hasProfile: true, readiness: expired, hasPlan: true }), null);
});

test('FR-082 plan screen explains the expired plan and offers a replacement in its empty state', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const screen = fs.readFileSync(path.join(__dirname, '../app/plan.js'), 'utf8');
  assert.match(screen, /getNutritionAssessmentReadiness\(session\.accessToken, \{ force: true \}\)/);
  assert.match(screen, /result\.readiness\?\.expiredPlan/);
  assert.match(screen, /\{expiredPlan \? \(\s*<MessageBox kind="warning" title=\{expiredPlan\.message\} \/>/);
  assert.match(screen, /title=\{expiredPlan \? 'Generate new plan' : 'Create my plan'\} onPress=\{create\}/);
});

test('FR-082 assessment screen shows the notice only from a successful recalculation and refreshes reminders', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const screen = fs.readFileSync(path.join(__dirname, '../app/nutrition-assessment/index.js'), 'utf8');
  const api = fs.readFileSync(path.join(__dirname, '../api/nutritionAssessment.js'), 'utf8');
  const run = screen.slice(screen.indexOf('const runCalculation'));
  assert.ok(run.indexOf('setExpiredPlan(null)') < run.indexOf('if (!result.ok)'));
  assert.ok(run.indexOf('if (!result.ok)') < run.indexOf('setExpiredPlan(result.expiredPlan'));
  assert.match(run, /if \(result\.expiredPlan\) \{\s*\/\/[^\n]*\n\s*syncPlanNotificationsForSession\(session\)/);
  assert.match(api, /status === 201 \|\| status === 200\) \{\s*const assessment = pickAssessmentFields\(body\);[\s\S]*?invalidateUserData\(\);/);
});

test('FR-082 live fix: plan creation is never retried automatically and a lost or refused answer reloads the plan', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const api = fs.readFileSync(path.join(__dirname, '../api/mealPlan.js'), 'utf8');
  const http = fs.readFileSync(path.join(__dirname, '../api/http.js'), 'utf8');
  const screen = fs.readFileSync(path.join(__dirname, '../app/plan.js'), 'utf8');
  const generate = api.slice(api.indexOf('export async function generateMealPlan'), api.indexOf('export async function selectMeal'));
  assert.match(generate, /retry: false,/);
  assert.match(generate, /timeoutMs: GENERATE_PLAN_TIMEOUT_MS,/);
  assert.match(api, /export const GENERATE_PLAN_TIMEOUT_MS = 90000;/);
  assert.match(generate, /if \(networkError\) \{\s*invalidateUserData\(\);\s*return \{ \.\.\.networkFailure\(networkError\), mayHaveCreated: true \};/);
  assert.match(generate, /if \(status === 409\) \{\s*invalidateUserData\(\);\s*return \{ ok: false, conflict: true,/);
  assert.match(http, /async function requestOnce\(path, \{ method = 'GET', body, token, timeoutMs = REQUEST_TIMEOUT_MS \} = \{\}\)/);
  assert.match(http, /setTimeout\(\(\) => controller\.abort\(\), timeoutMs\)/);
  assert.match(http, /if \(options\.retry === false \|\| !shouldRetry\(first\)\) return reported\(path, first\);/);
  const create = screen.slice(screen.indexOf('const create = async'));
  assert.match(create, /if \(!result\.ok && \(result\.conflict \|\| result\.mayHaveCreated\)\) \{\s*const current = await getCurrentMealPlan\(session\.accessToken, \{ force: true \}\);\s*if \(current\.ok && usablePlan\(current\.plan\)\) \{\s*await load\(\);\s*return;/);
});
