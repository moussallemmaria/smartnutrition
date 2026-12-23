const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const pn = require('./planNotifications');

const root = path.join(__dirname, '..');
const read = (relative) => fs.readFileSync(path.join(root, relative), 'utf8');

// 2026-12-21 07:00 local: every slot of today is still ahead.
const NOW = new Date(2026, 11, 21, 7, 0, 0);
const slot = (slotId, slotType, status = 'Planned', name = null) => ({
  slotId,
  slotType,
  status,
  selectedMealId: name ? `meal-${slotId}` : null,
  options: name ? [{ mealId: `meal-${slotId}`, name }] : [],
});
const plan = {
  planId: 'plan-1',
  days: [
    { date: '2026-12-20', slots: [slot('old-b', 'Breakfast')] },
    {
      date: '2026-12-21',
      slots: [
        slot('b1', 'Breakfast', 'Planned', 'Oat bowl'),
        slot('l1', 'Lunch', 'Completed'),
        slot('s1', 'Snack', 'Skipped'),
        slot('d1', 'Dinner'),
        slot('k1', 'Drink', 'Planned', 'Mint tea'),
      ],
    },
    { date: '2026-12-22', slots: [slot('b2', 'Breakfast'), slot('k2', 'Drink')] },
    { date: '2026-12-23', isFlexibleDay: false, slots: [slot('b3', 'Breakfast')] },
    { date: '2026-12-22x', slots: [slot('bad', 'Breakfast')] },
  ],
};
const all = { mealReminders: true, drinkReminders: true, newPlanNotices: true, progressNotices: true };

function fakeApi(existing = []) {
  const scheduled = new Map(existing.map((id) => [id, { identifier: id }]));
  const calls = { scheduled: [], cancelled: [] };
  return {
    calls,
    scheduled,
    SchedulableTriggerInputTypes: { DATE: 'date' },
    getAllScheduledNotificationsAsync: async () => [...scheduled.values()],
    cancelScheduledNotificationAsync: async (id) => {
      calls.cancelled.push(id);
      scheduled.delete(id);
    },
    scheduleNotificationAsync: async (request) => {
      calls.scheduled.push(request);
      scheduled.set(request.identifier, { identifier: request.identifier });
    },
  };
}

test('defaults: timed meal and drink reminders are opt-in, notices are on', () => {
  assert.deepEqual(pn.normalizePreferences(null), { mealReminders: false, drinkReminders: false, newPlanNotices: true, progressNotices: true });
  assert.deepEqual(pn.normalizePreferences({ mealReminders: true, drinkReminders: 'yes' }).drinkReminders, false);
});

test('meal and drink reminders follow the plan: upcoming planned slots of today and tomorrow only', () => {
  const reminders = pn.buildMealDrinkReminders(plan, all, NOW);
  assert.deepEqual(reminders.map((item) => item.identifier), [
    'sn-meal-reminder-b1', 'sn-drink-reminder-k1', 'sn-meal-reminder-d1', 'sn-meal-reminder-b2', 'sn-drink-reminder-k2',
  ]);
  const breakfast = reminders[0];
  assert.equal(breakfast.fireAt.getHours(), 8);
  assert.equal(breakfast.title, 'Time for breakfast');
  assert.equal(breakfast.body, 'Your plan has Oat bowl.');
  assert.deepEqual(breakfast.data, { kind: 'meal-reminder', route: '/plan', slotId: 'b1' });
  assert.equal(reminders[1].fireAt.getHours(), 10);
  assert.equal(reminders[1].body, 'Your plan has Mint tea.');
  assert.equal(reminders[2].fireAt.getHours(), 19);
  assert.equal(reminders[2].body, 'Open your plan to choose your dinner.');
});

test('passed times, free days and turned-off categories are not scheduled', () => {
  const evening = new Date(2026, 11, 21, 20, 0, 0);
  assert.deepEqual(pn.buildMealDrinkReminders(plan, all, evening).map((item) => item.identifier), ['sn-meal-reminder-b2', 'sn-drink-reminder-k2']);
  const free = { days: [{ date: '2026-12-21', isFlexibleDay: true, slots: [slot('f1', 'Dinner')] }] };
  assert.equal(pn.buildMealDrinkReminders(free, all, NOW).length, 0);
  assert.ok(pn.buildMealDrinkReminders(plan, { ...all, drinkReminders: false }, NOW).every((item) => item.category === 'meal'));
  assert.ok(pn.buildMealDrinkReminders(plan, { ...all, mealReminders: false }, NOW).every((item) => item.category === 'drink'));
  assert.equal(pn.buildMealDrinkReminders(plan, { mealReminders: false, drinkReminders: false }, NOW).length, 0);
  assert.equal(pn.buildMealDrinkReminders(null, all, NOW).length, 0);
});

test('rescheduling cancels stale meal and drink reminders but never water, plan-period or appointment ones', async () => {
  const foreign = ['sn-water-20261221-0900', 'sn-plan-period-end', 'sn-appointment-reminder-abc-60'];
  const api = fakeApi([...foreign, 'sn-meal-reminder-stale', 'sn-drink-reminder-stale', 'sn-new-plan-plan-0']);

  const result = await pn.applyMealDrinkSchedule(api, pn.buildMealDrinkReminders(plan, all, NOW));

  assert.deepEqual(api.calls.cancelled.sort(), ['sn-drink-reminder-stale', 'sn-meal-reminder-stale']);
  assert.equal(result.cancelled, 2);
  assert.equal(result.scheduled, 5);
  for (const id of foreign) assert.ok(api.scheduled.has(id), id);
  assert.ok(api.scheduled.has('sn-new-plan-plan-0'));

  // A second sync gives the same set, without duplicates.
  await pn.applyMealDrinkSchedule(api, pn.buildMealDrinkReminders(plan, all, NOW));
  assert.equal([...api.scheduled.keys()].filter((id) => id.startsWith('sn-meal-reminder-')).length, 3);

  // Turning reminders off removes them all and keeps the others.
  await pn.applyMealDrinkSchedule(api, pn.buildMealDrinkReminders(plan, { ...all, mealReminders: false, drinkReminders: false }, NOW));
  assert.deepEqual([...api.scheduled.keys()].sort(), [...foreign, 'sn-new-plan-plan-0'].sort());
});

test('identifier prefixes are isolated from the existing categories', () => {
  for (const own of pn.OWN_PREFIXES) {
    for (const foreign of pn.FOREIGN_PREFIXES) {
      assert.ok(!own.startsWith(foreign) && !foreign.startsWith(own), `${own} vs ${foreign}`);
    }
  }
  assert.equal(pn.categoryOf('sn-water-20261221-0900'), null);
  assert.equal(pn.categoryOf('sn-plan-period-end'), null);
  assert.equal(pn.categoryOf('sn-appointment-reminder-x-60'), null);
  assert.equal(pn.categoryOf('sn-meal-reminder-x'), 'meal');
  // The existing modules still use their own prefixes.
  assert.match(read('lib/waterReminderScheduler.js'), /SCHEDULED_ID_PREFIX = 'sn-water-'/);
  assert.match(read('lib/planPeriodReminder.js'), /IDENTIFIER = 'sn-plan-period-end'/);
  assert.match(read('lib/appointmentReminders.js'), /APPOINTMENT_REMINDER_ID_PREFIX = 'sn-appointment-reminder-'/);
});

test('new-plan notice: once per plan, only when on', async () => {
  const notice = pn.newPlanNotice(plan, all, []);
  assert.equal(notice.identifier, 'sn-new-plan-plan-1');
  assert.equal(notice.body, 'Your 5-day plan is ready. Open it to choose your meals.');
  assert.equal(pn.newPlanNotice(plan, all, ['sn-new-plan-plan-1']), null);
  assert.equal(pn.newPlanNotice(plan, { ...all, newPlanNotices: false }, []), null);
  assert.equal(pn.newPlanNotice({ days: [] }, all, []), null);

  const api = fakeApi();
  assert.equal(await pn.presentNotice(api, notice), true);
  assert.equal(api.calls.scheduled[0].trigger, null);
  assert.equal(await pn.presentNotice(api, null), false);
  assert.deepEqual(pn.rememberKey(['a', 'b'], 'a'), ['b', 'a']);
  assert.equal(pn.rememberKey(Array.from({ length: 40 }, (_, i) => `k${i}`), 'new').length, 30);
});

test('progress notice: once per completed weekly report, only when on', () => {
  const report = { isCompletedWeek: true, weekStartDate: '2026-12-14' };
  const notice = pn.progressNotice(report, all, []);
  assert.equal(notice.identifier, 'sn-progress-report-2026-12-14');
  assert.equal(notice.data.route, '/weekly-report');
  assert.equal(pn.progressNotice(report, all, [notice.identifier]), null);
  assert.equal(pn.progressNotice({ ...report, isCompletedWeek: false }, all, []), null);
  assert.equal(pn.progressNotice(report, { ...all, progressNotices: false }, []), null);
  assert.equal(pn.progressNotice(null, all, []), null);
});

test('tapping a notification opens the plan or the weekly report; other notifications are ignored', () => {
  const response = (identifier, route) => ({ notification: { request: { identifier, content: { data: { route } } } } });
  assert.equal(pn.routeFromNotificationResponse(response('sn-meal-reminder-b1', '/plan')), '/plan');
  assert.equal(pn.routeFromNotificationResponse(response('sn-new-plan-p', '/plan')), '/plan');
  assert.equal(pn.routeFromNotificationResponse(response('sn-progress-report-2026-12-14', '/weekly-report')), '/weekly-report');
  assert.equal(pn.routeFromNotificationResponse(response('sn-meal-reminder-b1', '/admin/users')), null);
  assert.equal(pn.routeFromNotificationResponse(response('sn-water-1', '/plan')), null);
  assert.equal(pn.routeFromNotificationResponse(null), null);
});

test('API client, scheduler and app wiring', () => {
  const api = read('api/notificationPreferences.js');
  assert.ok(api.includes("'/api/account/notification-preferences'"));
  assert.match(api, /method: 'PUT',\s+token,\s+retry: false,/);
  assert.doesNotMatch(api, /userId|role/);

  const scheduler = read('lib/planNotificationScheduler.js');
  assert.match(scheduler, /getPermissionsAsync/);
  assert.doesNotMatch(scheduler, /requestPermissionsAsync|cancelAllScheduledNotificationsAsync/);

  const layout = read('app/_layout.js');
  assert.match(layout, /await syncPlanNotificationsForSession\(session\);/);
  assert.match(layout, /await cancelPlanNotifications\(\)/);
  assert.match(layout, /appointmentRouteFromNotificationResponse\(lastResponse\) \|\| planNotificationRoute\(lastResponse\)/);
  // The existing water, appointment and plan-period wiring is still there.
  assert.match(layout, /refreshWaterReminderScheduleForSession\(session\)/);
  assert.match(layout, /syncAppointmentRemindersForSession\(session\)/);

  const planScreen = read('app/plan.js');
  assert.match(planScreen, /schedulePlanPeriodReminder\(plan\)/);
  assert.match(planScreen, /setState\(\(current\) => \(\{ \.\.\.current, status: 'plan', plan: result\.plan \}\)\);\r?\n\s+\/\/ FR-079[^\n]*\n\s+notifyNewPlan\(session, result\.plan\)/);
  // Not on failure: the notice comes after the !result.ok return.
  assert.ok(planScreen.replace(/\r\n/g, '\n').indexOf('notifyNewPlan(session') > planScreen.replace(/\r\n/g, '\n').indexOf('if (!result.ok) {\n      setNotice(result);'));

  const screen = read('app/notification-settings/index.js');
  assert.match(screen, /<ActivityIndicator/);
  assert.match(screen, /<GhostButton title="Try again" onPress=\{load\} \/>/);
  assert.match(screen, /if \(!prefs \|\| savingRef\.current\) return;/);
  assert.match(screen, /setPrefs\(previous\);/);
  assert.match(screen, /title="Allow notifications"/);
  assert.match(screen, /CATEGORY_OPTIONS\.map/);
  assert.match(read('app/profile/index.js'), /router\.push\('\/notification-settings'\)/);
  assert.deepEqual(pn.CATEGORY_OPTIONS.map((item) => item.key), ['mealReminders', 'drinkReminders', 'newPlanNotices', 'progressNotices']);
  assert.equal(pn.describePermission('granted').canSchedule, true);
  assert.equal(pn.describePermission('denied').canSchedule, false);
});
