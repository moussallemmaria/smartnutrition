// FR-046. Pure water-reminder preference + schedule helpers (no native I/O).

const DEFAULT_START = '09:00';
const DEFAULT_END = '21:00';
const DEFAULT_INTERVAL_MINUTES = 120;
const MIN_INTERVAL_MINUTES = 30;
const MAX_INTERVAL_MINUTES = 240;
const SUGGESTED_INTERVALS = [60, 90, 120, 180];
const WATER_REMINDER_CHANNEL_ID = 'water-reminders';
const WATER_REMINDER_CATEGORY = 'water-reminder';

function parseTimeToMinutes(value) {
  if (typeof value !== 'string') return null;
  const match = /^(\d{1,2}):(\d{2})(?::\d{2})?$/.exec(value.trim());
  if (!match) return null;
  const hours = Number(match[1]);
  const minutes = Number(match[2]);
  if (!Number.isInteger(hours) || !Number.isInteger(minutes)) return null;
  if (hours < 0 || hours > 23 || minutes < 0 || minutes > 59) return null;
  return hours * 60 + minutes;
}

function minutesToTime(totalMinutes) {
  const hours = Math.floor(totalMinutes / 60) % 24;
  const minutes = totalMinutes % 60;
  return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`;
}

function normalizePreferences(raw) {
  const enabled = raw?.enabled === true;
  const startTime = typeof raw?.startTime === 'string' && parseTimeToMinutes(raw.startTime) != null
    ? raw.startTime.slice(0, 5)
    : DEFAULT_START;
  const endTime = typeof raw?.endTime === 'string' && parseTimeToMinutes(raw.endTime) != null
    ? raw.endTime.slice(0, 5)
    : DEFAULT_END;
  const intervalMinutes = Number.isFinite(Number(raw?.intervalMinutes))
    ? Number(raw.intervalMinutes)
    : DEFAULT_INTERVAL_MINUTES;
  return {
    enabled,
    startTime,
    endTime,
    intervalMinutes,
    timeZoneId: raw?.timeZoneId || null,
    disclaimer: raw?.disclaimer || null,
    reminderTimes: Array.isArray(raw?.reminderTimes) ? raw.reminderTimes : [],
  };
}

function validatePreferences(prefs) {
  const normalized = normalizePreferences(prefs);
  const start = parseTimeToMinutes(normalized.startTime);
  const end = parseTimeToMinutes(normalized.endTime);
  if (start == null || end == null) {
    return { ok: false, message: 'Use HH:mm times for the reminder window.', value: null };
  }
  if (end <= start) {
    return { ok: false, message: 'End time must be after start time on the same day.', value: null };
  }
  if (
    normalized.intervalMinutes < MIN_INTERVAL_MINUTES
    || normalized.intervalMinutes > MAX_INTERVAL_MINUTES
  ) {
    return {
      ok: false,
      message: `Choose a reminder interval between ${MIN_INTERVAL_MINUTES} and ${MAX_INTERVAL_MINUTES} minutes.`,
      value: null,
    };
  }
  if (normalized.enabled && end - start < normalized.intervalMinutes) {
    return {
      ok: false,
      message: 'The reminder window must be at least as long as the chosen interval.',
      value: null,
    };
  }
  return { ok: true, message: null, value: normalized };
}

function reminderClockTimes(prefs) {
  const validated = validatePreferences(prefs);
  if (!validated.ok || !validated.value?.enabled) return [];
  const start = parseTimeToMinutes(validated.value.startTime);
  const end = parseTimeToMinutes(validated.value.endTime);
  const interval = validated.value.intervalMinutes;
  const times = [];
  for (let cursor = start; cursor <= end; cursor += interval) {
    times.push(minutesToTime(cursor));
    if (interval <= 0) break;
  }
  return times;
}

/**
 * Build absolute local fire Date objects for today + daysAhead.
 * Skips times <= now. Does not create WaterLogs.
 *
 * Skip rule (documented): when skipTodayBecauseComplete is true, omit remaining
 * fires for the current local calendar day only (FR-044 target already met).
 */
function upcomingFireDates(prefs, now = new Date(), { daysAhead = 1, skipTodayBecauseComplete = false } = {}) {
  const clocks = reminderClockTimes(prefs);
  if (!clocks.length) return [];
  const fires = [];
  const base = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  for (let dayOffset = 0; dayOffset <= daysAhead; dayOffset += 1) {
    if (dayOffset === 0 && skipTodayBecauseComplete) continue;
    for (const clock of clocks) {
      const [hours, minutes] = clock.split(':').map(Number);
      const fire = new Date(base);
      fire.setDate(base.getDate() + dayOffset);
      fire.setHours(hours, minutes, 0, 0);
      if (fire.getTime() <= now.getTime()) continue;
      fires.push(fire);
    }
  }
  return fires;
}

function describeSchedule(prefs) {
  const validated = validatePreferences(prefs);
  if (!validated.ok) return validated.message;
  const value = validated.value;
  if (!value.enabled) return 'Water reminders are off.';
  const times = reminderClockTimes(value);
  return `Reminders every ${value.intervalMinutes} minutes from ${value.startTime} to ${value.endTime} (${times.length} times/day).`;
}

function permissionStatusLabel(status) {
  switch (status) {
    case 'granted':
      return 'Notifications allowed';
    case 'denied':
      return 'Notifications blocked — enable them in system settings to receive reminders.';
    case 'undetermined':
      return 'Notification permission has not been decided yet.';
    default:
      return 'Notification permission unavailable on this device.';
  }
}

function canClaimRemindersActive(prefs, permissionStatus) {
  return Boolean(prefs?.enabled) && permissionStatus === 'granted';
}

module.exports = {
  DEFAULT_START,
  DEFAULT_END,
  DEFAULT_INTERVAL_MINUTES,
  MIN_INTERVAL_MINUTES,
  MAX_INTERVAL_MINUTES,
  SUGGESTED_INTERVALS,
  WATER_REMINDER_CHANNEL_ID,
  WATER_REMINDER_CATEGORY,
  parseTimeToMinutes,
  minutesToTime,
  normalizePreferences,
  validatePreferences,
  reminderClockTimes,
  upcomingFireDates,
  describeSchedule,
  permissionStatusLabel,
  canClaimRemindersActive,
};
