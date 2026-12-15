const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACTIVITY_SOURCE_PHONE,
  buildSyncPayload,
  canSyncSteps,
  describePermissionStatus,
  formatSteps,
  pickSummary,
  isoDateLocal,
} = require('./activityTracking');

test('FR-047 sync helpers never invent success without grant and sensor', () => {
  assert.equal(canSyncSteps({ connected: true, permissionStatus: 'denied', availability: 'available' }), false);
  assert.equal(canSyncSteps({ connected: false, permissionStatus: 'granted', availability: 'available' }), false);
  assert.equal(canSyncSteps({ connected: true, permissionStatus: 'granted', availability: 'unavailable' }), false);
  assert.equal(canSyncSteps({ connected: true, permissionStatus: 'granted', availability: 'available' }), true);
});

test('FR-047 payload and summary mapping stay deterministic', () => {
  const payload = buildSyncPayload({ activityDate: '2026-12-04', steps: 3210 });
  assert.deepEqual(payload, {
    activityDate: '2026-12-04',
    steps: 3210,
    source: ACTIVITY_SOURCE_PHONE,
  });
  const summary = pickSummary({
    timeZoneId: 'Asia/Beirut',
    today: '2026-12-04',
    todaySteps: { activityDate: '2026-12-04', activityType: 'Steps', source: 'Phone', steps: 3210 },
    totalStepsInWindow: 3210,
    dayCountInWindow: 1,
    recentDays: [{ activityDate: '2026-12-04', source: 'Phone', steps: 3210 }],
  });
  assert.equal(summary.todaySteps.steps, 3210);
  assert.equal(formatSteps(3210), '3,210 steps');
  assert.match(isoDateLocal(new Date(2026, 11, 4)), /^2026-12-04$/);
  assert.match(describePermissionStatus('denied').title, /denied/i);
});

test('FR-047 screen API progress and profile wiring exist', () => {
  const screen = fs.readFileSync(path.join(__dirname, '../app/activity-tracking/index.js'), 'utf8');
  assert.match(screen, /requestStepPermission/);
  assert.match(screen, /syncActivitySteps/);
  assert.match(screen, /readTodayPhoneSteps/);
  assert.doesNotMatch(screen, /fabricat|fakeSteps|Math\.random/i);
  const api = fs.readFileSync(path.join(__dirname, '../api/activityTracking.js'), 'utf8');
  assert.match(api, /\/api\/account\/activity-tracking/);
  // 2026-12-08: the entry point moved from Profile to the Home side menu.
  const profile = fs.readFileSync(path.join(__dirname, 'homeToday.js'), 'utf8');
  assert.match(profile, /activity-tracking/);
  // 2026-12-15: the progress sections and charts moved to their own page (progress/details.js).
  const progress = ['index.js', 'details.js']
    .map((file) => fs.readFileSync(path.join(__dirname, '../app/progress', file), 'utf8'))
    .join('\n');
  assert.match(progress, /activity-tracking/);
  const layout = fs.readFileSync(path.join(__dirname, '../app/_layout.js'), 'utf8');
  assert.match(layout, /refreshActivityTrackingForSession/);
  const provider = fs.readFileSync(path.join(__dirname, './activityStepsProvider.js'), 'utf8');
  assert.match(provider, /expo-sensors/);
  assert.match(provider, /getStepCountAsync/);
  const appJson = fs.readFileSync(path.join(__dirname, '../../app.json'), 'utf8');
  assert.match(appJson, /ACTIVITY_RECOGNITION/);
  assert.match(appJson, /NSMotionUsageDescription/);
});
