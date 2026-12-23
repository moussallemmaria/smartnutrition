// FR-079 Notifications: meal and drink reminders from the current meal plan, a one-time "new plan" notice and a
// one-time "weekly progress report ready" notice. Pure helpers plus cancel-then-schedule over an injected
// expo-notifications `api` (a fake in tests). Scheduling code is in planNotificationScheduler.js.
//
// Identifiers use their own prefixes, so FR-046 water ('sn-water-'), FR-052 plan period ('sn-plan-period-end') and
// FR-066 appointment ('sn-appointment-reminder-') notifications are never cancelled or replaced here.

const MEAL_PREFIX = 'sn-meal-reminder-';
const DRINK_PREFIX = 'sn-drink-reminder-';
const NEW_PLAN_PREFIX = 'sn-new-plan-';
const PROGRESS_PREFIX = 'sn-progress-report-';
const OWN_PREFIXES = Object.freeze([MEAL_PREFIX, DRINK_PREFIX, NEW_PLAN_PREFIX, PROGRESS_PREFIX]);
const FOREIGN_PREFIXES = Object.freeze(['sn-water-', 'sn-plan-period-end', 'sn-appointment-reminder-']);

// Meal plans store which meals a day has, not their clock times. These are the local times reminders use, one per
// slot type; Drink is the plan's drink slot (separate from FR-046 water reminders, which have their own schedule).
const SLOT_TIMES = Object.freeze({
  Breakfast: Object.freeze({ hour: 8, minute: 0 }),
  Lunch: Object.freeze({ hour: 13, minute: 0 }),
  Snack: Object.freeze({ hour: 16, minute: 30 }),
  Dinner: Object.freeze({ hour: 19, minute: 30 }),
  Drink: Object.freeze({ hour: 10, minute: 30 }),
});
const SLOT_LABELS = Object.freeze({ Breakfast: 'breakfast', Lunch: 'lunch', Snack: 'snack', Dinner: 'dinner', Drink: 'drink' });
const DAYS_AHEAD = 2; // today and tomorrow, refreshed on every sync

const DEFAULT_PREFERENCES = Object.freeze({
  mealReminders: false,
  drinkReminders: false,
  newPlanNotices: true,
  progressNotices: true,
});

const PLAN_ROUTE = '/plan';
const PROGRESS_ROUTE = '/weekly-report';

function normalizePreferences(raw) {
  const pick = (key) => (typeof raw?.[key] === 'boolean' ? raw[key] : DEFAULT_PREFERENCES[key]);
  return {
    mealReminders: pick('mealReminders'),
    drinkReminders: pick('drinkReminders'),
    newPlanNotices: pick('newPlanNotices'),
    progressNotices: pick('progressNotices'),
  };
}

function categoryOf(identifier) {
  const id = String(identifier || '');
  if (id.startsWith(MEAL_PREFIX)) return 'meal';
  if (id.startsWith(DRINK_PREFIX)) return 'drink';
  if (id.startsWith(NEW_PLAN_PREFIX)) return 'new-plan';
  if (id.startsWith(PROGRESS_PREFIX)) return 'progress';
  return null;
}

function parseDate(value) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(String(value || '').trim());
  return match ? match.slice(1).map(Number) : null;
}

function mealName(slot) {
  const chosen = (slot.options || []).find((option) => option?.mealId && option.mealId === slot.selectedMealId);
  return chosen?.name || null;
}

/**
 * Meal and drink reminders for the plan's upcoming planned slots (today and the next DAYS_AHEAD - 1 days), in device
 * local time. Skips: categories turned off, free (flexible) days, slots already Completed or Skipped, and times that
 * have passed. One reminder per slot, identified by its slot id, so a resync never duplicates it.
 */
function buildMealDrinkReminders(plan, preferences, now = new Date(), daysAhead = DAYS_AHEAD) {
  const prefs = normalizePreferences(preferences);
  if (!plan || !Array.isArray(plan.days) || (!prefs.mealReminders && !prefs.drinkReminders)) return [];
  const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const lastDay = new Date(startOfToday.getFullYear(), startOfToday.getMonth(), startOfToday.getDate() + daysAhead - 1);
  const reminders = [];
  for (const day of plan.days) {
    const parts = parseDate(day?.date);
    if (!parts || day.isFlexibleDay) continue;
    const [year, month, date] = parts;
    const dayStart = new Date(year, month - 1, date);
    if (dayStart < startOfToday || dayStart > lastDay) continue;
    for (const slot of day.slots || []) {
      if (!slot?.slotId || slot.status !== 'Planned') continue;
      const time = SLOT_TIMES[slot.slotType];
      if (!time) continue;
      const isDrink = slot.slotType === 'Drink';
      if (isDrink ? !prefs.drinkReminders : !prefs.mealReminders) continue;
      const fireAt = new Date(year, month - 1, date, time.hour, time.minute, 0, 0);
      if (fireAt.getTime() <= now.getTime()) continue;
      const name = mealName(slot);
      const label = SLOT_LABELS[slot.slotType];
      reminders.push({
        identifier: `${isDrink ? DRINK_PREFIX : MEAL_PREFIX}${slot.slotId}`,
        category: isDrink ? 'drink' : 'meal',
        fireAt,
        title: isDrink ? 'Time for your planned drink' : `Time for ${label}`,
        body: name ? `Your plan has ${name}.` : `Open your plan to choose your ${label}.`,
        data: { kind: isDrink ? 'drink-reminder' : 'meal-reminder', route: PLAN_ROUTE, slotId: slot.slotId },
      });
    }
  }
  return reminders.sort((a, b) => a.fireAt - b.fireAt);
}

/** A one-time notice for a plan that was just generated. Null when off or already notified for this plan. */
function newPlanNotice(plan, preferences, notifiedKeys = []) {
  if (!plan?.planId || !normalizePreferences(preferences).newPlanNotices) return null;
  const identifier = `${NEW_PLAN_PREFIX}${plan.planId}`;
  if (notifiedKeys.includes(identifier)) return null;
  const days = Array.isArray(plan.days) ? plan.days.length : 0;
  return {
    identifier,
    category: 'new-plan',
    title: 'Your new meal plan is ready',
    body: days ? `Your ${days}-day plan is ready. Open it to choose your meals.` : 'Open your plan to choose your meals.',
    data: { kind: 'new-plan', route: PLAN_ROUTE, planId: plan.planId },
  };
}

/**
 * A one-time notice when a completed week's nutrition report (FR-030) is available: the existing weekly progress
 * milestone. Null when off, when the report is not a completed week, or when this week was already notified.
 */
function progressNotice(report, preferences, notifiedKeys = []) {
  if (!report?.isCompletedWeek || !parseDate(report.weekStartDate) || !normalizePreferences(preferences).progressNotices) return null;
  const identifier = `${PROGRESS_PREFIX}${report.weekStartDate}`;
  if (notifiedKeys.includes(identifier)) return null;
  return {
    identifier,
    category: 'progress',
    title: 'Your weekly progress report is ready',
    body: `See how the week of ${report.weekStartDate} went.`,
    data: { kind: 'progress-report', route: PROGRESS_ROUTE, weekStartDate: report.weekStartDate },
  };
}

/** Cancels only this module's scheduled notifications of the given categories. Returns how many were cancelled. */
async function cancelOwnNotifications(api, categories = ['meal', 'drink']) {
  let scheduled = [];
  try {
    scheduled = (await api.getAllScheduledNotificationsAsync()) || [];
  } catch {
    return 0;
  }
  let cancelled = 0;
  for (const item of scheduled) {
    const category = categoryOf(item?.identifier);
    if (!category || !categories.includes(category)) continue;
    try {
      await api.cancelScheduledNotificationAsync(item.identifier);
      cancelled += 1;
    } catch {
      // A reminder that cannot be cancelled opens the live plan when tapped.
    }
  }
  return cancelled;
}

/** Cancel-then-schedule the meal and drink reminders. Returns honest counts. */
async function applyMealDrinkSchedule(api, reminders, { channelId } = {}) {
  const cancelled = await cancelOwnNotifications(api, ['meal', 'drink']);
  let scheduled = 0;
  let failed = 0;
  for (const reminder of reminders || []) {
    try {
      await api.scheduleNotificationAsync({
        identifier: reminder.identifier,
        content: { title: reminder.title, body: reminder.body, data: reminder.data, sound: true, ...(channelId ? { channelId } : {}) },
        trigger: { type: api.SchedulableTriggerInputTypes.DATE, date: reminder.fireAt, ...(channelId ? { channelId } : {}) },
      });
      scheduled += 1;
    } catch {
      failed += 1;
    }
  }
  return { cancelled, scheduled, failed };
}

/** Shows a one-time notice now (trigger null). Returns true only when it was handed to the OS. */
async function presentNotice(api, notice, { channelId } = {}) {
  if (!notice) return false;
  try {
    await api.scheduleNotificationAsync({
      identifier: notice.identifier,
      content: { title: notice.title, body: notice.body, data: notice.data, sound: true, ...(channelId ? { channelId } : {}) },
      trigger: null,
    });
    return true;
  } catch {
    return false;
  }
}

/** Tapped FR-079 notification → the screen to open. Other notifications (water, plan period, appointments) → null. */
function routeFromNotificationResponse(response) {
  const request = response?.notification?.request;
  if (!categoryOf(request?.identifier)) return null;
  const route = request?.content?.data?.route;
  return route === PLAN_ROUTE || route === PROGRESS_ROUTE ? route : null;
}

const CATEGORY_OPTIONS = Object.freeze([
  Object.freeze({ key: 'mealReminders', label: 'Meal reminders', hint: 'Breakfast 8:00, lunch 13:00, snack 16:30, dinner 19:30, for planned meals.' }),
  Object.freeze({ key: 'drinkReminders', label: 'Drink reminders', hint: 'At 10:30 for the drink in your plan. Water reminders are set separately.' }),
  Object.freeze({ key: 'newPlanNotices', label: 'New plan ready', hint: 'Once, when a new meal plan has been created.' }),
  Object.freeze({ key: 'progressNotices', label: 'Weekly progress report', hint: 'Once a week, when your completed week’s report is ready (Premium).' }),
]);

/** Permission → what the settings screen may honestly say. */
function describePermission(status) {
  if (status === 'granted') return { canSchedule: true, title: 'Notifications are allowed.', hint: 'Notifications are scheduled on this phone.' };
  if (status === 'denied') {
    return { canSchedule: false, title: 'Notifications are turned off for SmartNutrition.', hint: 'Turn them on in your phone settings to get these notifications.' };
  }
  if (status === 'unsupported') return { canSchedule: false, title: 'Notifications are not available here.', hint: 'Use the mobile app to get these notifications.' };
  return { canSchedule: false, title: 'Notifications are not allowed yet.', hint: 'Allow notifications so this phone can remind you.' };
}

/** Remembers at most `limit` notified keys (newest last), for duplicate prevention across app launches. */
function rememberKey(keys, key, limit = 30) {
  const list = Array.isArray(keys) ? keys.filter((item) => typeof item === 'string' && item !== key) : [];
  list.push(key);
  return list.slice(-limit);
}

module.exports = {
  DAYS_AHEAD,
  DEFAULT_PREFERENCES,
  DRINK_PREFIX,
  FOREIGN_PREFIXES,
  MEAL_PREFIX,
  NEW_PLAN_PREFIX,
  OWN_PREFIXES,
  PLAN_ROUTE,
  PROGRESS_PREFIX,
  PROGRESS_ROUTE,
  SLOT_TIMES,
  CATEGORY_OPTIONS,
  applyMealDrinkSchedule,
  buildMealDrinkReminders,
  cancelOwnNotifications,
  categoryOf,
  describePermission,
  newPlanNotice,
  normalizePreferences,
  presentNotice,
  progressNotice,
  rememberKey,
  routeFromNotificationResponse,
};
