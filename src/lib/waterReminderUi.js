// Display helpers for the water reminders screen (FR-046 UI). Pure: no I/O.
const {
  SUGGESTED_INTERVALS,
  minutesToTime,
  parseTimeToMinutes,
  reminderClockTimes,
} = require('./waterReminders');

const TIME_STEP_MINUTES = 30;
const LAST_START_OF_DAY = 24 * 60 - TIME_STEP_MINUTES;

// Moves an "HH:mm" time by delta minutes in 30-minute steps, kept between min and max.
function shiftTime(time, delta, { min = 0, max = LAST_START_OF_DAY } = {}) {
  const current = parseTimeToMinutes(time);
  const base = current == null ? min : Math.round(current / TIME_STEP_MINUTES) * TIME_STEP_MINUTES;
  return minutesToTime(Math.min(max, Math.max(min, base + delta)));
}

// The start can move up to 30 minutes before the end, and the end down to 30 minutes after the start.
function startBounds(endTime) {
  const end = parseTimeToMinutes(endTime);
  return { min: 0, max: end == null ? LAST_START_OF_DAY : Math.max(0, end - TIME_STEP_MINUTES) };
}

function endBounds(startTime) {
  const start = parseTimeToMinutes(startTime);
  return { min: start == null ? TIME_STEP_MINUTES : start + TIME_STEP_MINUTES, max: LAST_START_OF_DAY };
}

// "1 h", "1 h 30", "45 min".
function intervalLabel(minutes) {
  const value = Number(minutes);
  if (!Number.isFinite(value) || value <= 0) return '';
  if (value < 60) return `${value} min`;
  const hours = Math.floor(value / 60);
  const rest = value % 60;
  return rest ? `${hours} h ${rest}` : `${hours} h`;
}

// The suggested intervals, plus the saved one when it is a custom value.
function intervalOptions(current) {
  const values = new Set(SUGGESTED_INTERVALS);
  const value = Number(current);
  if (Number.isFinite(value) && value > 0) values.add(value);
  return [...values].sort((a, b) => a - b).map((minutes) => ({ value: String(minutes), label: intervalLabel(minutes) }));
}

function minutesNow(now) {
  return now.getHours() * 60 + now.getMinutes();
}

// Each reminder time of the window, marked past or not (shown even while reminders are off).
function reminderDots(prefs, now = new Date()) {
  const nowMinutes = minutesNow(now);
  return reminderClockTimes({ ...prefs, enabled: true }).map((time) => ({
    time,
    past: parseTimeToMinutes(time) <= nowMinutes,
  }));
}

// One short line about the next reminder.
function nextReminderLine(prefs, now = new Date(), { skipToday = false } = {}) {
  if (!prefs?.enabled) return 'Reminders are off';
  const times = reminderClockTimes(prefs);
  if (!times.length) return 'Check the reminder times';
  const nowMinutes = minutesNow(now);
  const next = skipToday ? null : times.find((time) => parseTimeToMinutes(time) > nowMinutes);
  if (next) return `Next reminder at ${next}`;
  return skipToday ? `Today's water is done · next at ${times[0]} tomorrow` : `Next reminder tomorrow at ${times[0]}`;
}

module.exports = {
  TIME_STEP_MINUTES,
  shiftTime,
  startBounds,
  endBounds,
  intervalLabel,
  intervalOptions,
  reminderDots,
  nextReminderLine,
};
