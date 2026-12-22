const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ASSIGN_MESSAGES,
  actionLabel,
  assignmentAction,
  assignmentBody,
  assignmentPath,
  confirmAssignmentText,
  createAssignmentRunner,
  currentManagerLabel,
  describeAssignResult,
  eligibleManagers,
  eligibleManagersQuery,
  emptyManagersMessage,
} = require('./adminClinicManagerUi.js');
const { pickClinicList } = require('./adminClinicsUi.js');
const { pickUserList } = require('./adminUi.js');

const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');
const ADMIN = 'a0000000-0000-4000-8000-000000000001';
const NADA = 'b0000000-0000-4000-8000-000000000001';
const HADI = 'b0000000-0000-4000-8000-000000000002';
const CLINIC = 'c0000000-0000-4000-8000-000000000001';

// Clinics as GET /api/admin/clinics returns them, through the Part 8D1 picker.
const clinics = pickClinicList({
  items: [
    { clinicId: CLINIC, name: 'New Clinic', managerStatus: 'Unassigned', manager: null },
    { clinicId: 'c0000000-0000-4000-8000-000000000002', name: 'Cedar Nutrition', managerStatus: 'Assigned', manager: { userId: NADA, displayName: 'Nada Manager', email: 'nada@example.invalid' } },
  ],
  page: 1, pageSize: 25, totalCount: 2, totalPages: 1,
}).items;
const [unassigned, assigned] = clinics;
// Users as GET /api/admin/users?role=ClinicAdmin&status=Active returns them, through the Part 7A picker.
const user = (userId, displayName, role = 'ClinicAdmin', accountStatus = 'Active') => ({ userId, displayName, email: `${displayName.split(' ')[0].toLowerCase()}@example.invalid`, role, accountStatus, registeredAt: '2026-11-01T00:00:00Z' });
const users = (items) => pickUserList({ items, page: 1, pageSize: 25, totalCount: items.length, totalPages: 1 });
const nada = { userId: NADA, displayName: 'Nada Manager', email: 'nada@example.invalid' };
const hadi = { userId: HADI, displayName: 'Hadi Manager', email: 'hadi@example.invalid' };
const ok = { status: 200, body: { clinicId: CLINIC, name: 'New Clinic', managerStatus: 'Assigned', manager: { userId: NADA, displayName: 'Nada Manager', email: 'nada@example.invalid' } }, networkError: null };
const problem = (status, title) => ({ status, body: { status, title }, networkError: null });

function harness({ confirmed = true, response = ok } = {}) {
  const calls = { confirm: [], submit: [], refresh: 0, busy: [] };
  const runner = createAssignmentRunner({
    confirm: async (text) => {
      calls.confirm.push(text);
      return typeof confirmed === 'function' ? confirmed() : confirmed;
    },
    submit: async (clinicId, managerUserId) => {
      calls.submit.push([clinicId, managerUserId]);
      return typeof response === 'function' ? response() : response;
    },
    refresh: async () => {
      calls.refresh += 1;
    },
    onBusyChange: (value) => calls.busy.push(value),
  });
  return { runner, calls };
}

// Actions.
test('Assign manager for Unassigned clinics, Change manager for assigned ones', () => {
  assert.equal(assignmentAction(unassigned), 'assign');
  assert.equal(assignmentAction(assigned), 'change');
  assert.equal(actionLabel('assign'), 'Assign manager');
  assert.equal(actionLabel('change'), 'Change manager');
  assert.equal(assignmentAction({ clinicId: 'not-an-id', managerStatus: 'Unassigned' }), null);
  assert.equal(currentManagerLabel(unassigned), 'Unassigned');
  assert.equal(currentManagerLabel(assigned), 'Nada Manager');
});

// Eligible managers.
test('only existing Active ClinicAdmin accounts are offered, never an Admin, the placeholder or the current manager', () => {
  assert.equal(eligibleManagersQuery({ search: ' nada ', page: 2 }), '?search=nada&role=ClinicAdmin&status=Active&page=2&pageSize=25');
  assert.equal(eligibleManagersQuery(), '?role=ClinicAdmin&status=Active&page=1&pageSize=25');
  const list = users([
    user(NADA, 'Nada Manager'),
    user(HADI, 'Hadi Manager'),
    user(ADMIN, 'Admin Person', 'Admin'),
    user('b0000000-0000-4000-8000-000000000003', 'Suspended Manager', 'ClinicAdmin', 'Suspended'),
    user('b0000000-0000-4000-8000-000000000004', 'Leaving Manager', 'ClinicAdmin', 'DeletionRequested'),
    user('b0000000-0000-4000-8000-000000000005', 'Plain User', 'User'),
    user('b0000000-0000-4000-8000-000000000006', 'Diet Person', 'Dietitian'),
    user('not-a-guid', 'Odd Manager'),
  ]);
  assert.deepEqual(eligibleManagers(list, unassigned).map((m) => m.displayName), ['Nada Manager', 'Hadi Manager']);
  assert.deepEqual(eligibleManagers(list, assigned).map((m) => m.displayName), ['Hadi Manager'], 'the current manager is left out');
  assert.deepEqual(Object.keys(eligibleManagers(list, unassigned)[0]), ['userId', 'displayName', 'email'], 'no role, status or dates are kept');
  assert.ok(!eligibleManagers(list, unassigned).some((m) => m.userId === ADMIN));
});

test('empty eligible-manager lists explain why', () => {
  assert.deepEqual(eligibleManagers(users([]), unassigned), []);
  assert.deepEqual(eligibleManagers(null, unassigned), []);
  assert.deepEqual(eligibleManagers(users([user(NADA, 'Nada Manager')]), assigned), []);
  assert.equal(emptyManagersMessage(''), ASSIGN_MESSAGES.noEligible);
  assert.equal(emptyManagersMessage('zz'), ASSIGN_MESSAGES.noMatches);
});

// The request.
test('the request body is exactly { managerUserId } and the clinic id is only in the path', () => {
  assert.deepEqual(assignmentBody(NADA), { managerUserId: NADA });
  assert.deepEqual(assignmentBody(NADA.toUpperCase()), { managerUserId: NADA });
  assert.equal(assignmentBody('nope'), null);
  assert.equal(assignmentBody(undefined), null);
  assert.equal(assignmentPath(CLINIC), `/api/admin/clinics/${CLINIC}/manager`);
  assert.equal(assignmentPath('../users'), null);
  const api = read('api/admin.js');
  const call = api.slice(api.indexOf('export async function assignClinicManager'), api.indexOf('/**', api.indexOf('export async function assignClinicManager')));
  assert.match(call, /return request\(path, \{ method: 'PUT', token, body, retry: false \}\);/);
  assert.ok(!/role|actor|billing|clinicId:/i.test(call.replace(/assignmentPath\(clinicId\)|clinicId, managerUserId/g, '')));
});

// Confirmation.
test('the confirmation shows the clinic, the current manager and the new manager; cancelling sends nothing', async () => {
  assert.deepEqual(confirmAssignmentText(unassigned, nada), {
    title: 'Assign clinic manager?',
    body: 'New Clinic\nCurrent manager: Unassigned\nNew manager: Nada Manager\n\nNada Manager will manage this clinic. No account role is changed.',
    confirm: 'Assign manager',
  });
  const change = confirmAssignmentText(assigned, hadi);
  assert.equal(change.title, 'Change clinic manager?');
  assert.match(change.body, /Current manager: Nada Manager\nNew manager: Hadi Manager/);

  const { runner, calls } = harness({ confirmed: false });
  assert.deepEqual(await runner.run(unassigned, nada), { status: 'cancelled' });
  assert.equal(calls.confirm.length, 1);
  assert.deepEqual(calls.submit, []);
  assert.equal(calls.refresh, 0);
  assert.equal(runner.busy, false);
});

// Success.
test('a confirmed assignment submits once for that clinic and manager, then reloads the directory', async () => {
  const { runner, calls } = harness();
  const result = await runner.run(unassigned, nada);
  assert.equal(result.status, 'done');
  assert.deepEqual(result.outcome, { ok: true, kind: 'success', title: 'Nada Manager now manages New Clinic.', refresh: true });
  assert.deepEqual(calls.submit, [[CLINIC, NADA]]);
  assert.equal(calls.refresh, 1);
  assert.deepEqual(calls.busy, [true, false]);
});

// Validation.
test('no choice, an invalid id or the current manager is refused before asking', async () => {
  const { runner, calls } = harness();
  for (const [clinic, manager] of [[unassigned, null], [unassigned, { userId: 'x', displayName: 'X' }], [assigned, nada], [{ clinicId: 'bad', name: 'Bad' }, hadi]]) {
    assert.deepEqual(await runner.run(clinic, manager), { status: 'invalid', title: ASSIGN_MESSAGES.chooseManager });
  }
  assert.deepEqual(calls.confirm, []);
  assert.deepEqual(calls.submit, []);
});

// Errors.
test('400, 401, 403, 404, 409, 503 and network failures give clear messages', () => {
  assert.equal(describeAssignResult(unassigned, nada, problem(400, 'bad')).title, ASSIGN_MESSAGES.invalid);
  assert.equal(describeAssignResult(unassigned, nada, problem(401, 'Unauthorized')).unauthorized, true);
  const forbidden = describeAssignResult(unassigned, nada, problem(403, 'Only an active System Administrator can assign clinic managers.'));
  assert.equal(forbidden.title, ASSIGN_MESSAGES.forbidden);
  assert.equal(forbidden.refresh, false);
  const missing = describeAssignResult(unassigned, nada, problem(404, 'This clinic was not found.'));
  assert.equal(missing.title, ASSIGN_MESSAGES.notFound);
  assert.equal(missing.refresh, true);
  for (const title of ['Only an account that already has the Clinic Administrator role can manage a clinic.', "This clinic administrator's account is suspended.", 'This clinic administrator already manages this clinic.']) {
    const conflict = describeAssignResult(unassigned, nada, problem(409, title));
    assert.equal(conflict.title, title);
    assert.equal(conflict.refresh, true);
  }
  assert.equal(describeAssignResult(unassigned, nada, { status: 409, body: null }).title, ASSIGN_MESSAGES.conflict);
  assert.equal(describeAssignResult(unassigned, nada, problem(503, 'down')).title, ASSIGN_MESSAGES.unavailable);
  assert.equal(describeAssignResult(unassigned, nada, problem(429, 'slow')).unavailable, true);
  const offline = describeAssignResult(unassigned, nada, { status: 0, body: null, networkError: 'Cannot reach the server.' });
  assert.equal(offline.title, ASSIGN_MESSAGES.connection);
  assert.equal(offline.refresh, true, 'the outcome is unknown, so the directory is reloaded');
  assert.equal(describeAssignResult(unassigned, nada, { status: 500, body: null }).title, ASSIGN_MESSAGES.failed);
});

test('error flows through the runner: submit once, reload only when the state may have changed, never retry', async () => {
  for (const [response, refreshes] of [[problem(409, 'x'), 1], [problem(404, 'x'), 1], [problem(403, 'x'), 0], [problem(503, 'x'), 0], [problem(400, 'x'), 0], [{ status: 0, body: null, networkError: 'x' }, 1]]) {
    const { runner, calls } = harness({ response });
    const result = await runner.run(unassigned, nada);
    assert.equal(result.outcome.ok, false);
    assert.equal(calls.submit.length, 1);
    assert.equal(calls.refresh, refreshes, String(response.status));
  }
  const { runner } = harness({ response: () => { throw new Error('boom'); } });
  assert.equal((await runner.run(unassigned, nada)).outcome.connection, true);
});

// Repeated submissions.
test('taps while the confirmation is open or the request runs are ignored', async () => {
  let answer;
  const asking = harness({ confirmed: () => new Promise((resolve) => { answer = resolve; }) });
  const first = asking.runner.run(unassigned, nada);
  await Promise.resolve();
  assert.deepEqual(await asking.runner.run(unassigned, hadi), { status: 'busy' });
  answer(true);
  await first;
  assert.equal(asking.calls.confirm.length, 1);
  assert.equal(asking.calls.submit.length, 1);

  let release;
  const pending = new Promise((resolve) => { release = resolve; });
  const sending = harness({ response: () => pending.then(() => ok) });
  const running = sending.runner.run(unassigned, nada);
  await Promise.resolve();
  await Promise.resolve();
  assert.deepEqual(await sending.runner.run(assigned, hadi), { status: 'busy' });
  release();
  assert.equal((await running).status, 'done');
  assert.equal(sending.calls.submit.length, 1);
  assert.equal(sending.runner.busy, false);
});

// Screen wiring.
test('the Clinics screen offers the right action, confirms first, disables while busy and keeps search, paging and creation', () => {
  const screen = read('app/admin/clinics.js');
  assert.match(screen, /title=\{actionLabel\(assignmentAction\(clinic\)\)\}/);
  assert.match(screen, /confirm: confirmAction/);
  assert.match(screen, /listAdminUsers\(session\.accessToken, \{ \.\.\.query, role: 'ClinicAdmin', status: 'Active', pageSize: LIMITS\.pageSize \}\)/);
  assert.match(screen, /const managers = eligibleManagers\(list, clinic\);/);
  assert.match(screen, /<Text style=\{styles\.lineLabel\}>Current manager<\/Text>/);
  assert.match(screen, /<Text style=\{styles\.lineLabel\}>New manager<\/Text>/);
  assert.match(screen, /disabled=\{!selected \|\| busy\}/);
  assert.match(screen, /disabled=\{assigning \|\| data\.loading\}/);
  assert.match(screen, /emptyManagersMessage\(query\.search\)/);
  assert.match(screen, /refresh: \(\) => loadRef\.current\?\.\(\)/);
  // Part 8D1 is still in place.
  assert.match(screen, /createClinicSubmitter\(/);
  assert.match(screen, /<Field\n\s+label="Search by clinic name"/);
  assert.match(screen, /emptyClinicMessage\(query\)/);
  assert.match(screen, /goToPage\(list\.page \+ 1\)/);
  // Ids are keys only, never shown.
  assert.ok(!/\{manager\.userId\}|\{clinic\.clinicId\}/.test(screen.replace(/key=\{manager\.userId\}|key=\{clinic\.clinicId\}/g, '')));
});
