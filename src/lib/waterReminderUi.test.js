const test = require('node:test');
const assert = require('node:assert/strict');
const {
  endBounds,
  intervalLabel,
  intervalOptions,
  nextReminderLine,
  reminderDots,
  shiftTime,
  startBounds,
} = require('./waterReminderUi');

const at = (hours, minutes = 0) => new Date(2026, 11, 9, hours, minutes);
const prefs = { enabled: true, startTime: '08:00', endTime: '22:00', intervalMinutes: 90 };

test('water reminders UI: times move by 30 minutes and stay inside their bounds', () => {
  assert.equal(shiftTime('08:00', 30), '08:30');
  assert.equal(shiftTime('08:00', -30), '07:30');
  assert.equal(shiftTime('00:00', -30), '00:00');
  assert.equal(shiftTime('23:30', 30), '23:30');
  assert.equal(shiftTime('08:10', 30), '08:30');
  // Start stays 30 minutes before the end, and the end 30 minutes after the start.
  assert.equal(shiftTime('21:30', 30, startBounds('22:00')), '21:30');
  assert.equal(shiftTime('08:30', -30, endBounds('08:00')), '08:30');
  assert.equal(shiftTime('09:00', -30, endBounds('08:00')), '08:30');
});

test('water reminders UI: intervals read as hours and keep a saved custom interval', () => {
  assert.equal(intervalLabel(60), '1 h');
  assert.equal(intervalLabel(90), '1 h 30');
  assert.equal(intervalLabel(45), '45 min');
  assert.deepEqual(intervalOptions(90).map((o) => o.label), ['1 h', '1 h 30', '2 h', '3 h']);
  assert.deepEqual(intervalOptions(45).map((o) => o.value), ['45', '60', '90', '120', '180']);
});

test('water reminders UI: one dot per reminder time, marked once it has passed', () => {
  const dots = reminderDots(prefs, at(12, 0));
  assert.equal(dots.length, 10);
  assert.deepEqual(dots.slice(0, 4).map((d) => d.past), [true, true, true, false]);
  // Shown even while reminders are off.
  assert.equal(reminderDots({ ...prefs, enabled: false }, at(12, 0)).length, 10);
});

test('water reminders UI: the next reminder line', () => {
  assert.equal(nextReminderLine(prefs, at(12, 0)), 'Next reminder at 12:30');
  assert.equal(nextReminderLine(prefs, at(21, 45)), 'Next reminder tomorrow at 08:00');
  assert.equal(nextReminderLine(prefs, at(12, 0), { skipToday: true }), "Today's water is done · next at 08:00 tomorrow");
  assert.equal(nextReminderLine({ ...prefs, enabled: false }, at(12, 0)), 'Reminders are off');
});
