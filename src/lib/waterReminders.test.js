const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  validatePreferences,
  reminderClockTimes,
  upcomingFireDates,
  describeSchedule,
  canClaimRemindersActive,
  permissionStatusLabel,
  normalizePreferences,
} = require('./waterReminders');

test('FR-046 validates schedule window and interval', () => {
  assert.equal(validatePreferences({
    enabled: true,
    startTime: '09:00',
    endTime: '21:00',
    intervalMinutes: 120,
  }).ok, true);
  assert.equal(validatePreferences({
    enabled: true,
    startTime: '21:00',
    endTime: '09:00',
    intervalMinutes: 60,
  }).ok, false);
  assert.equal(validatePreferences({
    enabled: true,
    startTime: '09:00',
    endTime: '21:00',
    intervalMinutes: 15,
  }).ok, false);
});

test('FR-046 reminder times are deterministic and skip past fires', () => {
  const prefs = normalizePreferences({
    enabled: true,
    startTime: '08:00',
    endTime: '10:00',
    intervalMinutes: 60,
  });
  assert.deepEqual(reminderClockTimes(prefs), ['08:00', '09:00', '10:00']);
  const now = new Date(2026, 11, 4, 9, 30, 0);
  const fires = upcomingFireDates(prefs, now, { daysAhead: 1 });
  assert.equal(fires.length, 4);
  assert.equal(fires[0].getHours(), 10);
  assert.equal(fires[1].getDate(), 5);
});

test('FR-046 skips remaining today when water target already met', () => {
  const prefs = normalizePreferences({
    enabled: true,
    startTime: '08:00',
    endTime: '20:00',
    intervalMinutes: 120,
  });
  const now = new Date(2026, 11, 4, 10, 0, 0);
  const fires = upcomingFireDates(prefs, now, { daysAhead: 1, skipTodayBecauseComplete: true });
  assert.ok(fires.every((fire) => fire.getDate() === 5));
});

test('FR-046 permission helpers never claim active when denied', () => {
  const prefs = normalizePreferences({ enabled: true, startTime: '09:00', endTime: '21:00', intervalMinutes: 120 });
  assert.equal(canClaimRemindersActive(prefs, 'denied'), false);
  assert.equal(canClaimRemindersActive(prefs, 'granted'), true);
  assert.match(permissionStatusLabel('denied'), /blocked/i);
  assert.match(describeSchedule({ ...prefs, enabled: false }), /off/i);
});

test('FR-046 screen API and profile wiring exist', () => {
  const screen = fs.readFileSync(path.join(__dirname, '../app/water-reminders/index.js'), 'utf8');
  assert.match(screen, /saveWaterReminders/);
  assert.match(screen, /syncWaterReminderSchedule/);
  assert.match(screen, /requestWaterReminderPermission/);
  assert.doesNotMatch(screen, /WaterLog/);
  const api = fs.readFileSync(path.join(__dirname, '../api/waterReminders.js'), 'utf8');
  assert.match(api, /\/api\/account\/water-reminders/);
  // 2026-12-08: the entry point moved from Profile to the Home side menu.
  const profile = fs.readFileSync(path.join(__dirname, 'homeToday.js'), 'utf8');
  assert.match(profile, /water-reminders/);
  const layout = fs.readFileSync(path.join(__dirname, '../app/_layout.js'), 'utf8');
  assert.match(layout, /refreshWaterReminderScheduleForSession/);
  const appJson = fs.readFileSync(path.join(__dirname, '../../app.json'), 'utf8');
  assert.match(appJson, /expo-notifications/);
});
