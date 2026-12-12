const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  APPOINTMENT_REMINDER_CHANNEL_ID,
  APPOINTMENT_REMINDER_ID_PREFIX,
  MAX_SCHEDULED_REMINDERS,
  applyAppointmentReminderSchedule,
  appointmentIdFromNotificationResponse,
  appointmentRouteFromNotificationResponse,
  buildAppointmentReminders,
  cancelAppointmentReminderNotifications,
  describeReminderPermission,
  enabledLeadMinutes,
  isAppointmentReminderIdentifier,
  normalizeReminderPreferences,
  reminderWording,
} = require('./appointmentReminders');
const { IDENTIFIER: PLAN_IDENTIFIER } = require('./planPeriodReminder');
const { WATER_REMINDER_CATEGORY, WATER_REMINDER_CHANNEL_ID } = require('./waterReminders');

// FR-066 / BR-040. Reminders 24 h and 1 h before Booked appointments.

const NOW = new Date('2026-12-14T08:00:00Z');
const ID_A = '11111111-2222-4333-8444-555555555555';
const ID_B = '66666666-7777-4888-9999-aaaaaaaaaaaa';
const BOTH = { remind24Hours: true, remind1Hour: true };

function booking(overrides = {}) {
  return {
    appointmentId: ID_A,
    status: 'Booked',
    startsAt: '2026-12-16T10:00:00Z',
    mode: 'Online',
    dietitianDisplayName: 'Dr. Lina',
    clientDisplayName: 'Omar',
    ...overrides,
  };
}

function fakeNotifications(existing = []) {
  const scheduled = [...existing];
  const calls = { cancelled: [], scheduled: [] };
  return {
    calls,
    scheduled,
    SchedulableTriggerInputTypes: { DATE: 'date' },
    async getAllScheduledNotificationsAsync() {
      return scheduled.map((item) => ({ ...item }));
    },
    async cancelScheduledNotificationAsync(identifier) {
      calls.cancelled.push(identifier);
      const index = scheduled.findIndex((item) => item.identifier === identifier);
      if (index >= 0) scheduled.splice(index, 1);
    },
    async scheduleNotificationAsync(request) {
      calls.scheduled.push(request);
      scheduled.push({ identifier: request.identifier, content: request.content });
      return request.identifier;
    },
  };
}

test('defaults: both reminders on when nothing is stored or the shape is unknown', () => {
  for (const raw of [null, undefined, 'x', {}, { remind24Hours: 'yes' }]) {
    const prefs = normalizeReminderPreferences(raw);
    assert.equal(prefs.remind24Hours, true);
    assert.equal(prefs.remind1Hour, true);
  }
  assert.deepEqual(enabledLeadMinutes(null), [1440, 60]);
  assert.deepEqual(
    normalizeReminderPreferences({ Remind24Hours: false, Remind1Hour: true, IsDefault: false }),
    { remind24Hours: false, remind1Hour: true, isDefault: false, note: null },
  );
});

test('a Booked future appointment gets reminders exactly 24 h and 1 h before its start', () => {
  const reminders = buildAppointmentReminders([booking()], BOTH, { now: NOW });
  assert.equal(reminders.length, 2);
  assert.equal(reminders[0].fireAt.toISOString(), '2026-12-15T10:00:00.000Z');
  assert.equal(reminders[0].minutesBefore, 1440);
  assert.equal(reminders[1].fireAt.toISOString(), '2026-12-16T09:00:00.000Z');
  assert.equal(reminders[1].minutesBefore, 60);
  assert.deepEqual(reminders[0].data, { kind: 'appointment-reminder', appointmentId: ID_A });
});

test('each reminder is independent; both off schedules nothing', () => {
  const only24 = buildAppointmentReminders([booking()], { remind24Hours: true, remind1Hour: false }, { now: NOW });
  assert.deepEqual(only24.map((item) => item.minutesBefore), [1440]);
  const only1 = buildAppointmentReminders([booking()], { remind24Hours: false, remind1Hour: true }, { now: NOW });
  assert.deepEqual(only1.map((item) => item.minutesBefore), [60]);
  assert.deepEqual(
    buildAppointmentReminders([booking()], { remind24Hours: false, remind1Hour: false }, { now: NOW }),
    [],
  );
});

test('reminder times already past are skipped, started appointments get none', () => {
  // Starts in 5 hours: the 24 h reminder is past, only the 1 h reminder remains.
  const soon = buildAppointmentReminders(
    [booking({ startsAt: '2026-12-14T13:00:00Z' })], BOTH, { now: NOW });
  assert.deepEqual(soon.map((item) => item.minutesBefore), [60]);
  // Starts in 30 minutes: both reminder times are past.
  assert.deepEqual(
    buildAppointmentReminders([booking({ startsAt: '2026-12-14T08:30:00Z' })], BOTH, { now: NOW }), []);
  // Exactly at the reminder time counts as past (never fire immediately).
  assert.deepEqual(
    buildAppointmentReminders([booking({ startsAt: '2026-12-14T09:00:00Z' })], BOTH, { now: NOW }), []);
  // Already started or invalid start.
  assert.deepEqual(
    buildAppointmentReminders([booking({ startsAt: '2026-12-14T07:00:00Z' })], BOTH, { now: NOW }), []);
  assert.deepEqual(buildAppointmentReminders([booking({ startsAt: 'not a date' })], BOTH, { now: NOW }), []);
});

test('only Booked appointments: pending, cancelled, rescheduled and completed are excluded', () => {
  const list = ['PendingDeposit', 'Cancelled', 'Rescheduled', 'Completed', 'NoShow'].map((status, index) =>
    booking({ status, appointmentId: `${index}${ID_A.slice(1)}` }));
  assert.deepEqual(buildAppointmentReminders(list, BOTH, { now: NOW }), []);
  assert.deepEqual(buildAppointmentReminders(null, BOTH, { now: NOW }), []);
  assert.deepEqual(buildAppointmentReminders([null, {}], BOTH, { now: NOW }), []);
});

test('rescheduling: the old appointment drops out and the replacement gets reminders', () => {
  const list = [
    booking({ status: 'Rescheduled', appointmentId: ID_A }),
    booking({ status: 'Booked', appointmentId: ID_B, startsAt: '2026-12-17T12:30:00Z' }),
  ];
  const reminders = buildAppointmentReminders(list, BOTH, { now: NOW });
  assert.deepEqual([...new Set(reminders.map((item) => item.appointmentId))], [ID_B]);
  assert.equal(reminders[0].fireAt.toISOString(), '2026-12-16T12:30:00.000Z');
});

test('wording is role-appropriate and never mentions payment', () => {
  const user = reminderWording({ role: 'user', minutes: 1440, booking: booking() });
  assert.equal(user.title, 'Appointment in 24 hours');
  assert.match(user.body, /online consultation with Dr\. Lina/);
  const dietitian = reminderWording({ role: 'dietitian', minutes: 60, booking: booking({ mode: 'InPerson' }) });
  assert.equal(dietitian.title, 'Client appointment in 1 hour');
  assert.match(dietitian.body, /in-person consultation with Omar/);
  assert.doesNotMatch(dietitian.body, /Dr\. Lina/);
  const fallback = reminderWording({ role: 'dietitian', minutes: 60, booking: { mode: null } });
  assert.match(fallback.body, /consultation with a client/);
  for (const reminder of buildAppointmentReminders([booking()], BOTH, { now: NOW, role: 'dietitian' })) {
    assert.doesNotMatch(`${reminder.title} ${reminder.body}`, /deposit|payment|refund|\$|USD/i);
  }
});

test('identifiers and channel never collide with FR-046 water or FR-052 plan notifications', () => {
  const [reminder] = buildAppointmentReminders([booking()], BOTH, { now: NOW });
  assert.equal(reminder.identifier, `${APPOINTMENT_REMINDER_ID_PREFIX}${ID_A}-1440`);
  assert.ok(!reminder.identifier.startsWith('sn-water-'));
  assert.notEqual(reminder.identifier, PLAN_IDENTIFIER);
  assert.equal(isAppointmentReminderIdentifier('sn-water-20261214-0900'), false);
  assert.equal(isAppointmentReminderIdentifier(PLAN_IDENTIFIER), false);
  assert.notEqual(APPOINTMENT_REMINDER_CHANNEL_ID, WATER_REMINDER_CHANNEL_ID);
  assert.notEqual(reminder.data.kind, WATER_REMINDER_CATEGORY);
});

test('scheduler cancels only appointment reminders, then schedules the new set', async () => {
  const api = fakeNotifications([
    { identifier: 'sn-water-20261214-0900', content: { data: { category: 'water-reminder' } } },
    { identifier: PLAN_IDENTIFIER, content: { data: { kind: 'plan-period-end' } } },
    { identifier: `${APPOINTMENT_REMINDER_ID_PREFIX}${ID_B}-60`, content: { data: {} } },
    { identifier: 'legacy-id', content: { data: { kind: 'appointment-reminder', appointmentId: ID_B } } },
  ]);
  const reminders = buildAppointmentReminders([booking()], BOTH, { now: NOW });
  const result = await applyAppointmentReminderSchedule(api, reminders, { android: true });

  assert.deepEqual(result, { cancelled: 2, scheduled: 2, failed: 0 });
  assert.deepEqual(api.calls.cancelled.sort(), [`${APPOINTMENT_REMINDER_ID_PREFIX}${ID_B}-60`, 'legacy-id'].sort());
  const remaining = api.scheduled.map((item) => item.identifier);
  assert.ok(remaining.includes('sn-water-20261214-0900'));
  assert.ok(remaining.includes(PLAN_IDENTIFIER));
  const request = api.calls.scheduled[0];
  assert.equal(request.trigger.type, 'date');
  assert.equal(request.trigger.date.toISOString(), '2026-12-15T10:00:00.000Z');
  assert.equal(request.content.channelId, APPOINTMENT_REMINDER_CHANNEL_ID);
  assert.equal(request.trigger.channelId, APPOINTMENT_REMINDER_CHANNEL_ID);
});

test('scheduler: cancelling the appointment removes its reminders; resync is idempotent', async () => {
  const api = fakeNotifications();
  await applyAppointmentReminderSchedule(api, buildAppointmentReminders([booking()], BOTH, { now: NOW }));
  await applyAppointmentReminderSchedule(api, buildAppointmentReminders([booking()], BOTH, { now: NOW }));
  assert.equal(api.scheduled.length, 2);
  assert.equal(api.calls.scheduled[0].content.channelId, undefined);

  await applyAppointmentReminderSchedule(
    api, buildAppointmentReminders([booking({ status: 'Cancelled' })], BOTH, { now: NOW }));
  assert.equal(api.scheduled.length, 0);
  assert.equal(await cancelAppointmentReminderNotifications(api), 0);
});

test('scheduler reports OS failures honestly and keeps going', async () => {
  const api = fakeNotifications();
  let first = true;
  const original = api.scheduleNotificationAsync;
  api.scheduleNotificationAsync = async (request) => {
    if (first) {
      first = false;
      throw new Error('alarm limit');
    }
    return original(request);
  };
  const result = await applyAppointmentReminderSchedule(
    api, buildAppointmentReminders([booking()], BOTH, { now: NOW }));
  assert.deepEqual(result, { cancelled: 0, scheduled: 1, failed: 1 });

  const broken = { ...fakeNotifications(), getAllScheduledNotificationsAsync: async () => { throw new Error('x'); } };
  assert.equal(await cancelAppointmentReminderNotifications(broken), 0);
});

test('many appointments are capped and kept in fire-time order', () => {
  const list = Array.from({ length: 50 }, (_, index) => booking({
    appointmentId: `${String(index).padStart(8, '0')}-2222-4333-8444-555555555555`,
    startsAt: new Date(NOW.getTime() + (index + 2) * 24 * 3600 * 1000).toISOString(),
  }));
  const reminders = buildAppointmentReminders(list, BOTH, { now: NOW });
  assert.equal(reminders.length, MAX_SCHEDULED_REMINDERS);
  for (let i = 1; i < reminders.length; i += 1) {
    assert.ok(reminders[i].fireAt >= reminders[i - 1].fireAt);
  }
});

test('tap navigation opens the appointment detail for a valid reminder only', () => {
  const response = (data) => ({ notification: { request: { identifier: 'x', content: { data } } } });
  assert.equal(
    appointmentRouteFromNotificationResponse(response({ kind: 'appointment-reminder', appointmentId: ID_A })),
    `/appointments/${ID_A}`,
  );
  assert.equal(appointmentIdFromNotificationResponse(response({ kind: 'appointment-reminder', appointmentId: ` ${ID_B} ` })), ID_B);
  for (const data of [
    { kind: 'appointment-reminder', appointmentId: '../home' },
    { kind: 'appointment-reminder', appointmentId: 'abc' },
    { kind: 'appointment-reminder', appointmentId: 42 },
    { kind: 'appointment-reminder' },
    { kind: 'water-reminder', category: 'water-reminder' },
    { kind: 'plan-period-end' },
    null,
  ]) {
    assert.equal(appointmentRouteFromNotificationResponse(response(data)), null);
  }
  assert.equal(appointmentRouteFromNotificationResponse(null), null);
  assert.equal(appointmentRouteFromNotificationResponse({}), null);
});

test('root layout wires the tap handler, foreground sync and sign-out cancel', () => {
  const root = path.join(__dirname, '..', '..');
  const layout = fs.readFileSync(path.join(root, 'src/app/_layout.js'), 'utf8');
  assert.match(layout, /useLastNotificationResponse\(\)/);
  assert.match(layout, /appointmentRouteFromNotificationResponse\(lastResponse\)/);
  assert.match(layout, /syncAppointmentRemindersForSession\(session\)/);
  assert.match(layout, /cancelAppointmentReminders\(\)/);
  // FR-046 water refresh still runs from the same effect.
  assert.match(layout, /refreshWaterReminderScheduleForSession\(session\)/);
  // Sign-out / expiry: the account effect re-checks the session on every route change and
  // cancels appointment reminders when nobody is signed in.
  assert.match(layout, /if \(session\) \{\s*syncAppointmentRemindersForSession\(session\);\s*\} else \{\s*await cancelAppointmentReminders\(\)/);
  assert.match(layout, /\}, \[pathname\]\);/);
});

test('permission states explain honestly when reminders cannot be scheduled', () => {
  assert.equal(describeReminderPermission('granted').canSchedule, true);
  for (const status of ['denied', 'undetermined', 'unavailable', undefined]) {
    assert.equal(describeReminderPermission(status).canSchedule, false);
  }
  assert.match(describeReminderPermission('denied').hint, /phone settings/);
});
