const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  WORKOUT_TYPES,
  canSubmitWorkout,
  clampWorkoutIsoDate,
  isoDateLocal,
  isSupportedWorkoutType,
  parseIsoDateLocal,
  pickHistory,
  validateWorkoutForm,
  workoutDateBounds,
} = require('./workoutTracking');

test('FR-048 supports the four SRS workout types', () => {
  assert.deepEqual(WORKOUT_TYPES.map((item) => item.value), ['Cardio', 'Legs', 'UpperBody', 'FullBody']);
  assert.equal(isSupportedWorkoutType('Cardio'), true);
  assert.equal(isSupportedWorkoutType('Steps'), false);
});

test('FR-048 form validation and submit guard', () => {
  assert.equal(validateWorkoutForm({
    workoutDate: '2026-12-04',
    workoutType: 'Legs',
    today: '2026-12-04',
  }).ok, true);
  assert.equal(validateWorkoutForm({
    workoutDate: '2026-12-05',
    workoutType: 'Cardio',
    today: '2026-12-04',
  }).ok, false);
  assert.equal(canSubmitWorkout({
    saving: true,
    workoutDate: '2026-12-04',
    workoutType: 'Cardio',
    today: '2026-12-04',
  }), false);
  assert.equal(canSubmitWorkout({
    saving: false,
    workoutDate: '2026-12-04',
    workoutType: 'FullBody',
    today: '2026-12-04',
  }), true);
});

test('FR-048 history mapping keeps workouts without inventing metrics', () => {
  const history = pickHistory({
    timeZoneId: 'Asia/Beirut',
    today: '2026-12-04',
    workouts: [{
      activityId: '11111111-1111-1111-1111-111111111111',
      workoutDate: '2026-12-04',
      workoutType: 'UpperBody',
      workoutTypeLabel: 'Upper Body',
      source: 'Manual',
    }],
  });
  assert.equal(history.workouts.length, 1);
  assert.equal(history.workouts[0].workoutTypeLabel, 'Upper Body');
  assert.equal(history.workouts[0].source, 'Manual');
});

test('FR-048 local date helpers avoid UTC midnight shifts', () => {
  const parsed = parseIsoDateLocal('2026-12-03');
  assert.ok(parsed);
  assert.equal(isoDateLocal(parsed), '2026-12-03');
  assert.equal(clampWorkoutIsoDate(new Date(2026, 11, 5, 18, 30), '2026-12-04'), '2026-12-04');
  assert.equal(clampWorkoutIsoDate(new Date(2026, 11, 3, 9, 0), '2026-12-04'), '2026-12-03');
  const bounds = workoutDateBounds('2026-12-04');
  assert.equal(isoDateLocal(bounds.maximumDate), '2026-12-04');
  assert.equal(isoDateLocal(bounds.minimumDate), '2026-09-05');
});

test('FR-048 screen API profile and progress wiring exist', () => {
  const screen = fs.readFileSync(path.join(__dirname, '../app/workout-tracking/index.js'), 'utf8');
  assert.match(screen, /createWorkout/);
  assert.match(screen, /getWorkoutHistory/);
  assert.match(screen, /deleteWorkout/);
  assert.match(screen, /saving/);
  assert.match(screen, /@react-native-community\/datetimepicker/);
  assert.match(screen, /display=\"spinner\"/);
  assert.doesNotMatch(screen, /placeholder=\"yyyy-mm-dd\"/);
  assert.doesNotMatch(screen, /calories burned|heart rate|fabricat/i);
  assert.doesNotMatch(screen, /ActivityType\s*=\s*['\"]Steps['\"]/);
  const api = fs.readFileSync(path.join(__dirname, '../api/workouts.js'), 'utf8');
  assert.match(api, /\/api\/account\/workouts/);
  // 2026-12-08: the entry point moved from Profile to the Home side menu.
  const profile = fs.readFileSync(path.join(__dirname, 'homeToday.js'), 'utf8');
  assert.match(profile, /workout-tracking/);
  // 2026-12-15: the progress sections and charts moved to their own page (progress/details.js).
  const progress = ['index.js', 'details.js']
    .map((file) => fs.readFileSync(path.join(__dirname, '../app/progress', file), 'utf8'))
    .join('\n');
  assert.match(progress, /workout-tracking/);
});
