import * as Notifications from 'expo-notifications';
import { Platform } from 'react-native';
import { IDENTIFIER, REMINDER_CONTENT, periodEndReminderDate } from './planPeriodReminder';
// Shares the foreground notification handler and Android channel set up for water reminders.
import { WATER_REMINDER_CHANNEL_ID } from './waterReminders';
import './waterReminderScheduler';

// FR-052. One local notification for the current plan's end. Never asks for permission:
// it is scheduled only when the user already allowed notifications (FR-046 flow).
// Failures are silent; the planning-review screen still appears on the next app open.
export async function schedulePlanPeriodReminder(plan) {
  if (Platform.OS === 'web') return false;
  try {
    await Notifications.cancelScheduledNotificationAsync(IDENTIFIER);
  } catch {
    // Nothing scheduled yet.
  }

  const fire = periodEndReminderDate(plan?.endDate);
  if (!fire) return false;

  try {
    const permission = await Notifications.getPermissionsAsync();
    if (!permission.granted) return false;
    await Notifications.scheduleNotificationAsync({
      identifier: IDENTIFIER,
      content: {
        ...REMINDER_CONTENT,
        data: { kind: 'plan-period-end' },
        sound: true,
        ...(Platform.OS === 'android' ? { channelId: WATER_REMINDER_CHANNEL_ID } : {}),
      },
      trigger: { type: Notifications.SchedulableTriggerInputTypes.DATE, date: fire },
    });
    return true;
  } catch {
    return false;
  }
}
