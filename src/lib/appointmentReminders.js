/**
 * FR-066 Appointments Notifications — pure logic (no Expo imports, testable in Node).
 *
 * Local reminders 24 hours and 1 hour before a Booked appointment (BR-040), each switchable,
 * both on by default. Reminders are computed from the appointment list the device already
 * loads, so a cancelled or rescheduled appointment drops out on the next sync.
 *
 * Identifiers use their own prefix so FR-046 water ('sn-water-', category 'water-reminder')
 * and FR-052 plan ('sn-plan-period-end') notifications are never touched.
 */

const APPOINTMENT_REMINDER_ID_PREFIX = 'sn-appointment-reminder-';
const APPOINTMENT_REMINDER_CHANNEL_ID = 'appointment-reminders';
const APPOINTMENT_REMINDER_KIND = 'appointment-reminder';
const MAX_SCHEDULED_REMINDERS = 60;

const LEAD_OPTIONS = [
  { key: 'remind24Hours', minutes: 24 * 60, label: '24 hours before', shortLabel: 'in 24 hours' },
  { key: 'remind1Hour', minutes: 60, label: '1 hour before', shortLabel: 'in 1 hour' },
];

const DEFAULT_PREFERENCES = Object.freeze({ remind24Hours: true, remind1Hour: true });

const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function flag(raw, camel, pascal) {
  const value = raw?.[camel] ?? raw?.[pascal];
  return typeof value === 'boolean' ? value : null;
}

/** Server or cached preferences → { remind24Hours, remind1Hour, isDefault, note }. Unknown → defaults. */
function normalizeReminderPreferences(raw) {
  if (!raw || typeof raw !== 'object') {
    return { ...DEFAULT_PREFERENCES, isDefault: true, note: null };
  }
  const remind24 = flag(raw, 'remind24Hours', 'Remind24Hours');
  const remind1 = flag(raw, 'remind1Hour', 'Remind1Hour');
  return {
    remind24Hours: remind24 ?? DEFAULT_PREFERENCES.remind24Hours,
    remind1Hour: remind1 ?? DEFAULT_PREFERENCES.remind1Hour,
    isDefault: (raw.isDefault ?? raw.IsDefault) === true || (remind24 === null && remind1 === null),
    note: typeof (raw.note ?? raw.Note) === 'string' ? raw.note ?? raw.Note : null,
  };
}

function enabledLeadMinutes(prefs) {
  const normalized = normalizeReminderPreferences(prefs);
  return LEAD_OPTIONS.filter((option) => normalized[option.key] === true).map((option) => option.minutes);
}

function reminderIdentifier(appointmentId, minutes) {
  return `${APPOINTMENT_REMINDER_ID_PREFIX}${appointmentId}-${minutes}`;
}

function isAppointmentReminderIdentifier(identifier) {
  return String(identifier || '').startsWith(APPOINTMENT_REMINDER_ID_PREFIX);
}

function isAppointmentReminderNotification(item) {
  return (
    isAppointmentReminderIdentifier(item?.identifier) ||
    item?.content?.data?.kind === APPOINTMENT_REMINDER_KIND
  );
}

function toDate(value) {
  if (!value) return null;
  const date = value instanceof Date ? new Date(value.getTime()) : new Date(value);
  return Number.isNaN(date.getTime()) ? null : date;
}

function timeLabel(date) {
  try {
    return date.toLocaleString(undefined, {
      weekday: 'short',
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  } catch {
    return date.toISOString();
  }
}

function modeText(mode) {
  if (mode === 'InPerson') return 'in-person';
  if (mode === 'Online') return 'online';
  return null;
}

/** Role-aware wording. Never includes payment information. */
function reminderWording({ role = 'user', minutes, booking, startsAt }) {
  const option = LEAD_OPTIONS.find((item) => item.minutes === minutes);
  const when = option ? option.shortLabel : 'soon';
  const start = startsAt ? timeLabel(startsAt) : null;
  const kind = modeText(booking?.mode);
  const consultation = kind ? `${kind} consultation` : 'consultation';
  if (role === 'dietitian') {
    const client = booking?.clientDisplayName || 'a client';
    return {
      title: `Client appointment ${when}`,
      body: `Your ${consultation} with ${client}${start ? ` starts ${start}` : ' is coming up'}.`,
    };
  }
  const dietitian = booking?.dietitianDisplayName || 'your dietitian';
  return {
    title: `Appointment ${when}`,
    body: `Your ${consultation} with ${dietitian}${start ? ` starts ${start}` : ' is coming up'}.`,
  };
}

/**
 * Booked, not-yet-started appointments × enabled lead times, minus reminder times already
 * past. Sorted by fire time and capped so the OS alarm limit is never exceeded.
 */
function buildAppointmentReminders(bookings, prefs, { now = new Date(), role = 'user' } = {}) {
  const current = toDate(now) || new Date();
  const leads = enabledLeadMinutes(prefs);
  if (leads.length === 0 || !Array.isArray(bookings)) return [];

  const reminders = [];
  for (const booking of bookings) {
    if (!booking || booking.status !== 'Booked' || !booking.appointmentId) continue;
    const startsAt = toDate(booking.startsAt);
    if (!startsAt || startsAt.getTime() <= current.getTime()) continue;
    for (const minutes of leads) {
      const fireAt = new Date(startsAt.getTime() - minutes * 60 * 1000);
      if (fireAt.getTime() <= current.getTime()) continue;
      const wording = reminderWording({ role, minutes, booking, startsAt });
      reminders.push({
        identifier: reminderIdentifier(booking.appointmentId, minutes),
        appointmentId: String(booking.appointmentId),
        minutesBefore: minutes,
        fireAt,
        title: wording.title,
        body: wording.body,
        data: { kind: APPOINTMENT_REMINDER_KIND, appointmentId: String(booking.appointmentId) },
      });
    }
  }
  reminders.sort((a, b) => a.fireAt.getTime() - b.fireAt.getTime());
  return reminders.slice(0, MAX_SCHEDULED_REMINDERS);
}

/** Cancels only appointment reminders. Water and plan notifications are left alone. */
async function cancelAppointmentReminderNotifications(api) {
  let scheduled = [];
  try {
    scheduled = (await api.getAllScheduledNotificationsAsync()) || [];
  } catch {
    return 0;
  }
  const ours = scheduled.filter(isAppointmentReminderNotification);
  let cancelled = 0;
  for (const item of ours) {
    try {
      await api.cancelScheduledNotificationAsync(item.identifier);
      cancelled += 1;
    } catch {
      // Keep going; a stale reminder opens the live appointment screen when tapped.
    }
  }
  return cancelled;
}

/**
 * Cancel-then-schedule with stable identifiers. `api` is expo-notifications (or a test fake).
 * Returns honest counts; a failed schedule is reported, never claimed.
 */
async function applyAppointmentReminderSchedule(api, reminders, { android = false } = {}) {
  const cancelled = await cancelAppointmentReminderNotifications(api);
  let scheduled = 0;
  let failed = 0;
  for (const reminder of reminders || []) {
    try {
      await api.scheduleNotificationAsync({
        identifier: reminder.identifier,
        content: {
          title: reminder.title,
          body: reminder.body,
          data: reminder.data,
          sound: true,
          ...(android ? { channelId: APPOINTMENT_REMINDER_CHANNEL_ID } : {}),
        },
        trigger: {
          type: api.SchedulableTriggerInputTypes.DATE,
          date: reminder.fireAt,
          ...(android ? { channelId: APPOINTMENT_REMINDER_CHANNEL_ID } : {}),
        },
      });
      scheduled += 1;
    } catch {
      failed += 1;
    }
  }
  return { cancelled, scheduled, failed };
}

/** Tapped notification → appointment id, only for our reminders and only a well-formed id. */
function appointmentIdFromNotificationResponse(response) {
  const request = response?.notification?.request;
  const data = request?.content?.data;
  if (!data || data.kind !== APPOINTMENT_REMINDER_KIND) return null;
  const id = typeof data.appointmentId === 'string' ? data.appointmentId.trim() : '';
  return GUID_PATTERN.test(id) ? id : null;
}

function appointmentRouteFromNotificationResponse(response) {
  const id = appointmentIdFromNotificationResponse(response);
  return id ? `/appointments/${encodeURIComponent(id)}` : null;
}

/** Permission → what the settings screen may honestly say. */
function describeReminderPermission(status) {
  switch (status) {
    case 'granted':
      return {
        canSchedule: true,
        title: 'Notifications are allowed.',
        hint: 'Reminders are scheduled on this phone for your confirmed appointments.',
      };
    case 'denied':
      return {
        canSchedule: false,
        title: 'Notifications are turned off for SmartNutrition.',
        hint: 'Appointment reminders cannot be scheduled until you allow notifications in your phone settings.',
      };
    case 'undetermined':
      return {
        canSchedule: false,
        title: 'Notifications have not been allowed yet.',
        hint: 'Allow notifications so this phone can schedule your appointment reminders.',
      };
    default:
      return {
        canSchedule: false,
        title: 'Notifications are not available here.',
        hint: 'Appointment reminders need the SmartNutrition app on a phone.',
      };
  }
}

module.exports = {
  APPOINTMENT_REMINDER_ID_PREFIX,
  APPOINTMENT_REMINDER_CHANNEL_ID,
  APPOINTMENT_REMINDER_KIND,
  MAX_SCHEDULED_REMINDERS,
  LEAD_OPTIONS,
  DEFAULT_PREFERENCES,
  normalizeReminderPreferences,
  enabledLeadMinutes,
  reminderIdentifier,
  isAppointmentReminderIdentifier,
  isAppointmentReminderNotification,
  reminderWording,
  buildAppointmentReminders,
  cancelAppointmentReminderNotifications,
  applyAppointmentReminderSchedule,
  appointmentIdFromNotificationResponse,
  appointmentRouteFromNotificationResponse,
  describeReminderPermission,
};
