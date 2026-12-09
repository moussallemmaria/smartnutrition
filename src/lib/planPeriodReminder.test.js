const { test } = require('node:test');
const assert = require('node:assert/strict');
const { REMINDER_CONTENT, periodEndReminderDate } = require('./planPeriodReminder');

test('reminder fires at 09:00 local the morning after the last plan day', () => {
  const fire = periodEndReminderDate('2026-12-10', new Date(2026, 11, 5, 12, 0));
  assert.equal(fire.getFullYear(), 2026);
  assert.equal(fire.getMonth(), 11);
  assert.equal(fire.getDate(), 11);
  assert.equal(fire.getHours(), 9);
  assert.equal(fire.getMinutes(), 0);
});

test('month and year boundaries roll over', () => {
  const fire = periodEndReminderDate('2026-12-31', new Date(2026, 11, 5));
  assert.equal(fire.getFullYear(), 2027);
  assert.equal(fire.getMonth(), 0);
  assert.equal(fire.getDate(), 1);
});

test('past or invalid end dates schedule nothing', () => {
  assert.equal(periodEndReminderDate('2026-12-01', new Date(2026, 11, 5)), null);
  assert.equal(periodEndReminderDate('2026-12-04', new Date(2026, 11, 5, 9, 0, 1)), null);
  assert.equal(periodEndReminderDate('12/10/2026', new Date(2026, 11, 5)), null);
  assert.equal(periodEndReminderDate(null), null);
});

test('reminder text tells the user what to do next', () => {
  assert.match(REMINDER_CONTENT.title, /complete/);
  assert.match(REMINDER_CONTENT.body, /next plan/);
});
