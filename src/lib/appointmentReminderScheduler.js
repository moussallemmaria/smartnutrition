import * as Notifications from 'expo-notifications';
import { Platform } from 'react-native';
import { listDietitianAppointments, listMyAppointments } from '../api/appointments';
import { getAppointmentReminders } from '../api/appointmentReminders';
import {
  APPOINTMENT_REMINDER_CHANNEL_ID,
  applyAppointmentReminderSchedule,
  buildAppointmentReminders,
  cancelAppointmentReminderNotifications,
} from './appointmentReminders';
// FR-046 permission helpers and foreground notification handler, reused unchanged.
import {
  getWaterReminderPermissionStatus,
  openSystemNotificationSettings,
  requestWaterReminderPermission,
} from './waterReminderScheduler';

// FR-066. Local OS-scheduled appointment reminders (fire while the app is closed).
// Only identifiers with the appointment prefix are cancelled or recreated.

export const getAppointmentReminderPermissionStatus = getWaterReminderPermissionStatus;
export const requestAppointmentReminderPermission = requestWaterReminderPermission;
export const openAppointmentReminderSettings = openSystemNotificationSettings;

async function ensureAndroidChannel() {
  if (Platform.OS !== 'android') return;
  try {
    await Notifications.setNotificationChannelAsync(APPOINTMENT_REMINDER_CHANNEL_ID, {
      name: 'Appointment reminders',
      importance: Notifications.AndroidImportance.HIGH,
      vibrationPattern: [0, 250, 150, 250],
      lightColor: '#7FB77E',
    });
  } catch {
    // NFR-001: Expo Go on Android refuses to make a channel. The reminders still arrive on the phone's standard one.
  }
}

/** Sign-out / no session: remove appointment reminders only. */
export async function cancelAppointmentReminders() {
  if (Platform.OS === 'web') return 0;
  return cancelAppointmentReminderNotifications(Notifications);
}

async function loadBookings(token) {
  const mine = await listMyAppointments(token, { force: true });
  if (mine.ok) return { ok: true, role: 'user', bookings: mine.items };
  if (mine.unauthorized) return { ok: false, unauthorized: true };
  if (mine.forbidden) {
    const dietitian = await listDietitianAppointments(token, { force: true });
    if (dietitian.ok) return { ok: true, role: 'dietitian', bookings: dietitian.items };
    return { ok: false, unauthorized: dietitian.unauthorized === true };
  }
  return { ok: false };
}

async function runSync({ token, bookings = null, role = null, preferences = null, now = new Date() }) {
  if (Platform.OS === 'web') return { status: 'unavailable', scheduled: 0 };
  if (!token) {
    await cancelAppointmentReminders();
    return { status: 'signed-out', scheduled: 0 };
  }

  let prefs = preferences;
  if (!prefs) {
    const loaded = await getAppointmentReminders(token);
    // Unreachable server or ended session: keep the last schedule instead of guessing.
    if (!loaded.ok) return { status: 'preferences-unavailable', scheduled: 0 };
    prefs = loaded.preferences;
  }

  let list = bookings;
  let viewer = role;
  if (!Array.isArray(list)) {
    const loaded = await loadBookings(token);
    if (!loaded.ok) return { status: 'appointments-unavailable', scheduled: 0 };
    list = loaded.bookings;
    viewer = loaded.role;
  }

  const permissionStatus = await getAppointmentReminderPermissionStatus();
  if (permissionStatus !== 'granted') {
    // Nothing can be scheduled; also drop stale ones rather than claim reminders exist.
    await cancelAppointmentReminders();
    return { status: 'permission-' + permissionStatus, permissionStatus, scheduled: 0 };
  }

  await ensureAndroidChannel();
  const reminders = buildAppointmentReminders(list, prefs, { now, role: viewer || 'user' });
  const result = await applyAppointmentReminderSchedule(Notifications, reminders, {
    android: Platform.OS === 'android',
  });
  return { status: 'synced', permissionStatus, ...result };
}

let queue = Promise.resolve();

/**
 * Cancel-and-recreate this device's appointment reminders. Calls are serialized so two
 * triggers (foreground + screen) never interleave cancel/schedule. Never throws.
 * Pass `bookings`/`role` when the caller already loaded the list; otherwise it is fetched.
 */
export function syncAppointmentReminders(options = {}) {
  const next = queue.then(() => runSync(options)).catch(() => ({ status: 'failed', scheduled: 0 }));
  queue = next.then(() => undefined);
  return next;
}

export function syncAppointmentRemindersForSession(session, options = {}) {
  return syncAppointmentReminders({ ...options, token: session?.accessToken || null });
}
