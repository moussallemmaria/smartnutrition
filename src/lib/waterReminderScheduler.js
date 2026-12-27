import * as Notifications from 'expo-notifications';
import { Linking, Platform } from 'react-native';
import {
  WATER_REMINDER_CHANNEL_ID,
  WATER_REMINDER_CATEGORY,
  canClaimRemindersActive,
  upcomingFireDates,
} from './waterReminders';

const SCHEDULED_ID_PREFIX = 'sn-water-';

Notifications.setNotificationHandler({
  handleNotification: async () => ({
    shouldShowBanner: true,
    shouldShowList: true,
    shouldPlaySound: true,
    shouldSetBadge: false,
  }),
});

async function ensureAndroidChannel() {
  if (Platform.OS !== 'android') return;
  try {
    await Notifications.setNotificationChannelAsync(WATER_REMINDER_CHANNEL_ID, {
      name: 'Water reminders',
      importance: Notifications.AndroidImportance.DEFAULT,
      vibrationPattern: [0, 180, 100, 180],
      lightColor: '#A8D5E5',
    });
  } catch {
    // NFR-001: Expo Go on Android refuses to make a channel. The reminders still arrive on the phone's standard one.
  }
}

export async function getWaterReminderPermissionStatus() {
  if (Platform.OS === 'web') return 'unavailable';
  try {
    const current = await Notifications.getPermissionsAsync();
    if (current.granted) return 'granted';
    // Only treat as permanently denied when the OS will not show the prompt again.
    if (current.canAskAgain === false) return 'denied';
    if (current.status === 'undetermined' || current.canAskAgain === true) return 'undetermined';
    return 'denied';
  } catch {
    return 'unavailable';
  }
}

export async function requestWaterReminderPermission() {
  if (Platform.OS === 'web') return 'unavailable';
  try {
    const existing = await Notifications.getPermissionsAsync();
    if (existing.granted) return 'granted';
    if (existing.canAskAgain === false) return 'denied';
    const result = await Notifications.requestPermissionsAsync();
    return result.granted ? 'granted' : (result.canAskAgain === false ? 'denied' : 'denied');
  } catch {
    return 'unavailable';
  }
}

export async function openSystemNotificationSettings() {
  try {
    if (Platform.OS === 'ios') {
      await Linking.openURL('app-settings:');
      return;
    }
    await Linking.openSettings();
  } catch {
    // Device may not expose settings deep links.
  }
}

export async function cancelScheduledWaterReminders() {
  if (Platform.OS === 'web') return 0;
  try {
    const scheduled = await Notifications.getAllScheduledNotificationsAsync();
    const water = scheduled.filter((item) =>
      String(item.identifier || '').startsWith(SCHEDULED_ID_PREFIX)
      || item.content?.data?.category === WATER_REMINDER_CATEGORY);
    await Promise.all(
      water.map((item) => Notifications.cancelScheduledNotificationAsync(item.identifier)),
    );
    return water.length;
  } catch {
    return 0;
  }
}

/**
 * Cancel existing water reminders, then schedule upcoming fires.
 * skipTodayBecauseComplete: FR-044 remaining is 0 — skip the rest of today only.
 * Never creates WaterLogs.
 */
export async function syncWaterReminderSchedule(prefs, {
  now = new Date(),
  skipTodayBecauseComplete = false,
  daysAhead = 1,
} = {}) {
  await cancelScheduledWaterReminders();

  if (!prefs?.enabled) {
    return { scheduled: 0, permissionStatus: await getWaterReminderPermissionStatus(), active: false };
  }

  const permissionStatus = await getWaterReminderPermissionStatus();
  if (permissionStatus !== 'granted') {
    return { scheduled: 0, permissionStatus, active: false };
  }

  if (Platform.OS === 'web') {
    return { scheduled: 0, permissionStatus: 'unavailable', active: false };
  }

  await ensureAndroidChannel();
  const fires = upcomingFireDates(prefs, now, { daysAhead, skipTodayBecauseComplete });
  let scheduled = 0;
  for (let index = 0; index < fires.length; index += 1) {
    const fire = fires[index];
    const identifier = `${SCHEDULED_ID_PREFIX}${fire.getFullYear()}${String(fire.getMonth() + 1).padStart(2, '0')}${String(fire.getDate()).padStart(2, '0')}-${String(fire.getHours()).padStart(2, '0')}${String(fire.getMinutes()).padStart(2, '0')}`;
    try {
      await Notifications.scheduleNotificationAsync({
        identifier,
        content: {
          title: 'Water reminder',
          body: 'Time for a glass of water — open SmartNutrition to track today\'s intake.',
          data: { category: WATER_REMINDER_CATEGORY, kind: 'water-reminder' },
          sound: true,
          ...(Platform.OS === 'android' ? { channelId: WATER_REMINDER_CHANNEL_ID } : {}),
        },
        trigger: {
          type: Notifications.SchedulableTriggerInputTypes.DATE,
          date: fire,
        },
      });
      scheduled += 1;
    } catch {
      // Continue scheduling remaining fires.
    }
  }

  return {
    scheduled,
    permissionStatus,
    active: canClaimRemindersActive(prefs, permissionStatus) && prefs.enabled,
  };
}
