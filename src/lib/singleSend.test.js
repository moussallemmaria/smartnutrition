// request() in src/api/http.js sends a failed call a second time unless it gets retry: false. A POST that creates
// something could then be stored twice, so every POST must send once or be listed here with the reason it is safe.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');

const API = path.join(__dirname, '../api');

// Checked against the server code on 2026-12-26.
const SAFE_TO_REPEAT = {
  syncActivitySteps: 'updates the row of that day',
  completePlanningQuestionnaire: 'a completed one is returned as it is',
  generateNextAdaptivePlan: 'one plan per questionnaire',
  createAppointmentBooking: 'carries a one-time key',
  payAppointmentDeposit: 'only a booking that waits for its deposit can be paid',
  cancelAppointment: 'changes a status',
  rescheduleAppointment: 'a repeat returns the same replacement',
  cancelDietitianAppointment: 'changes a status',
  signUp: 'one account per email',
  signIn: 'creates no record',
  refreshSession: 'creates no record',
  revokeSession: 'creates no record',
  startOAuthLink: 'creates no record',
  exchangeOAuthCode: 'a code works once',
  recommendBudget: 'only calculates',
  recommendRestaurants: 'only calculates',
  requestDeletion: 'one request per account',
  cancelDeletion: 'changes a status',
  createDietitianAvailability: 'overlapping times are refused',
  removeDietitianAvailability: 'changes a status',
  createClientAssignment: 'one assignment per client',
  endClientAssignment: 'changes a status',
  addFavorite: 'one favorite per meal',
  confirmFoodPhotoAnalysis: 'a confirmed photo is returned as it is',
  generateGroceryList: 'replaces the earlier list',
};

function postCalls() {
  const calls = [];
  for (const file of fs.readdirSync(API).filter((name) => name.endsWith('.js') && name !== 'http.js' && !name.includes('.test.'))) {
    const source = fs.readFileSync(path.join(API, file), 'utf8');
    for (const match of source.matchAll(/\brequest\(/g)) {
      let depth = 0;
      let end = match.index + 'request'.length;
      do {
        if (source[end] === '(') depth += 1;
        if (source[end] === ')') depth -= 1;
        end += 1;
      } while (depth > 0 && end < source.length);
      const call = source.slice(match.index, end);
      if (!/method:[^,}]*'POST'/.test(call)) continue;
      const name = [...source.slice(0, match.index).matchAll(/function (\w+)/g)].pop()?.[1];
      calls.push({ file, name, once: /retry: false/.test(call) });
    }
  }
  return calls;
}

test('every POST is sent once, or is known to be safe to repeat', () => {
  const calls = postCalls();
  assert.ok(calls.length > 40, 'the calls were found');
  assert.deepEqual(calls.filter((call) => !call.once && !SAFE_TO_REPEAT[call.name]), []);
  const names = new Set(calls.map((call) => call.name));
  assert.deepEqual(Object.keys(SAFE_TO_REPEAT).filter((name) => !names.has(name)), [], 'no outdated entries');
});

test('the calls that could store or use something twice are sent once', () => {
  const once = new Set(postCalls().filter((call) => call.once).map((call) => call.name));
  for (const name of [
    'createWorkout',
    'calculateNutritionAssessment',
    'createBodyAssessment',
    'createAssistantConversation',
    'requestNewOptions',
    'askAssistant',
  ]) {
    assert.ok(once.has(name), name);
  }
});

test('an unanswered workout save asks the user to check the list, and reloads it', () => {
  assert.match(fs.readFileSync(path.join(API, 'workouts.js'), 'utf8'), /may already be saved/);
  const screen = fs.readFileSync(path.join(__dirname, '../app/workout-tracking/index.js'), 'utf8');
  assert.match(screen, /if \(result\.connection\) \{\s+const latest = await getWorkoutHistory/);
});
