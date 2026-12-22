import * as Notifications from 'expo-notifications';
import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import { getCurrentMealPlan } from '../api/mealPlan';
import { getNotificationPreferences } from '../api/notificationPreferences';
import { getWeeklyReportAccess, getWeeklyReportLatest } from '../api/weeklyReport';
import {
  applyMealDrinkSchedule,
  buildMealDrinkReminders,
  cancelOwnNotifications,
  newPlanNotice,
  presentNotice,
  progressNotice,
  rememberKey,
} from './planNotifications';
// Shares the foreground notification handler and Android channel set up for water reminders (FR-046).
import { WATER_REMINDER_CHANNEL_ID } from './waterReminders';
import './waterReminderScheduler';

// FR-079. Device-local scheduling. Never asks for permission: it schedules only when the user already allowed
// notifications (the FR-046 / FR-066 flows ask). Failures are silent and never block navigation.

const KEY_PREFIX = 'smartnutrition.planNotifications.notified.v1.';
const webStore = {
  getItemAsync: async (key) => {
    try {
      return globalThis.localStorage?.getItem(key) ?? null;
    } catch {
      return null;
    }
  },
  setItemAsync: async (key, value) => {
    globalThis.localStorage?.setItem(key, value);
  },
};
const store = Platform.OS === 'web' ? webStore : SecureStore;
const channel = () => (Platform.OS === 'android' ? { channelId: WATER_REMINDER_CHANNEL_ID } : {});

function userIdOf(session) {
  return session?.user?.id || session?.user?.userId || null;
}

async function loadNotified(userId) {
  try {
    const raw = await store.getItemAsync(`${KEY_PREFIX}${userId}`);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
}

async function remember(userId, key) {
  const next = rememberKey(await loadNotified(userId), key);
  try {
    await store.setItemAsync(`${KEY_PREFIX}${userId}`, JSON.stringify(next));
  } catch {
    // Worst case a notice could repeat once on this device.
  }
}

async function permitted() {
  if (Platform.OS === 'web') return false;
  try {
    return (await Notifications.getPermissionsAsync()).granted === true;
  } catch {
    return false;
  }
}

async function preferencesFor(token) {
  const result = await getNotificationPreferences(token);
  return result.ok ? result.preferences : null;
}

/** Signed out: remove this device's meal and drink reminders (one-time notices already shown stay). */
export async function cancelPlanNotifications() {
  if (Platform.OS === 'web') return 0;
  return cancelOwnNotifications(Notifications, ['meal', 'drink']);
}

/**
 * Launch, resume, sign-in and plan changes: reschedule meal and drink reminders from the current plan (stale ones are
 * cancelled first) and show a one-time weekly progress notice when a completed week's report is available.
 * `plan` may be passed when the caller already has it.
 */
export async function syncPlanNotificationsForSession(session, { plan: knownPlan } = {}) {
  const token = session?.accessToken;
  const userId = userIdOf(session);
  if (!token || !userId || Platform.OS === 'web') return { scheduled: 0 };
  const prefs = await preferencesFor(token);
  if (!prefs) return { scheduled: 0 };
  if (!(await permitted())) {
    await cancelOwnNotifications(Notifications, ['meal', 'drink']);
    return { scheduled: 0, permission: false };
  }

  let plan = knownPlan || null;
  if (!plan && (prefs.mealReminders || prefs.drinkReminders)) {
    const current = await getCurrentMealPlan(token);
    plan = current.ok ? current.plan : null;
  }
  const result = await applyMealDrinkSchedule(Notifications, buildMealDrinkReminders(plan, prefs), channel());

  if (prefs.progressNotices) {
    try {
      const access = await getWeeklyReportAccess(token);
      if (access.ok && access.access?.isAvailable) {
        const latest = await getWeeklyReportLatest(token);
        const notice = latest.ok ? progressNotice(latest.report, prefs, await loadNotified(userId)) : null;
        if (notice && (await presentNotice(Notifications, notice, channel()))) await remember(userId, notice.identifier);
      }
    } catch {
      // Progress notices are best effort.
    }
  }
  return result;
}

/** Right after a successful plan generation (never on failure or cancel): one notice per plan, then a resync. */
export async function notifyNewPlan(session, plan) {
  const token = session?.accessToken;
  const userId = userIdOf(session);
  if (!token || !userId || !plan?.planId || Platform.OS === 'web') return false;
  const prefs = await preferencesFor(token);
  let shown = false;
  if (prefs && (await permitted())) {
    const notice = newPlanNotice(plan, prefs, await loadNotified(userId));
    shown = Boolean(notice) && (await presentNotice(Notifications, notice, channel()));
    if (shown) await remember(userId, notice.identifier);
  }
  await syncPlanNotificationsForSession(session, { plan });
  return shown;
}
