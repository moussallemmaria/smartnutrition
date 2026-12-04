import { getCurrentMealPlan } from '../api/mealPlan';
import { getWaterReminders } from '../api/waterReminders';
import { isoDate } from './mealPlanUi';
import { syncWaterReminderSchedule } from './waterReminderScheduler';
import { normalizePreferences } from './waterReminders';
import {
  loadLocalWaterReminders,
  mergeWaterReminderPreferences,
  saveLocalWaterReminders,
} from './waterReminderStore';

/**
 * FR-046. Refresh OS schedules on normal app use (Home focus), not only on the settings screen.
 * Safe to call often: cancel-then-schedule with stable ids.
 */
export async function refreshWaterReminderScheduleForSession(session) {
  const token = session?.accessToken;
  const userId = session?.user?.id || session?.user?.userId || null;
  if (!token || !userId) return { scheduled: 0, active: false };

  const local = await loadLocalWaterReminders(userId);
  const remote = await getWaterReminders(token);
  const prefs = remote.ok && remote.preference
    ? mergeWaterReminderPreferences(remote.preference, local)
    : normalizePreferences(local || { enabled: false });

  if (remote.ok && remote.preference) {
    await saveLocalWaterReminders(userId, prefs);
  }

  if (!prefs.enabled) {
    return syncWaterReminderSchedule(prefs);
  }

  let skipTodayBecauseComplete = false;
  const plan = await getCurrentMealPlan(token);
  if (plan.ok && plan.plan) {
    const today = isoDate();
    const day = plan.plan.days?.find((item) => item.date === today) || null;
    skipTodayBecauseComplete = Boolean(
      day?.water && day.water.remainingMl === 0 && day.water.targetMl > 0,
    );
  }

  return syncWaterReminderSchedule(prefs, { skipTodayBecauseComplete, daysAhead: 2 });
}
