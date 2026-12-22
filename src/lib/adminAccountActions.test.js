const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACCOUNT_ACTIONS_ENABLED,
  ACTION_MESSAGES,
  accountActionPath,
  availableAction,
  confirmText,
  createAccountActionRunner,
  describeActionResult,
  isOwnAccount,
} = require('./adminAccountActions.js');
const { pickUserList } = require('./adminUi.js');

const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');
const ME = 'a0000000-0000-4000-8000-000000000001';
const user = (overrides = {}) => ({
  userId: 'b0000000-0000-4000-8000-000000000001',
  displayName: 'Lina Haddad',
  email: 'lina@example.invalid',
  role: 'User',
  accountStatus: 'Active',
  registeredAt: '2026-11-01T08:00:00.000Z',
  ...overrides,
});
const ok = (accountStatus) => ({ status: 200, body: { userId: user().userId, role: 'User', accountStatus }, networkError: null });
const problem = (status, title, extra = {}) => ({ status, body: { status, title, ...extra }, networkError: null });

// Mocked confirm / submit / refresh; records every call.
function harness({ confirmed = true, response = ok('Suspended'), enabled = true } = {}) {
  const calls = { confirm: [], submit: [], refresh: 0, busy: [] };
  const runner = createAccountActionRunner({
    enabled,
    confirm: async (text) => {
      calls.confirm.push(text);
      return typeof confirmed === 'function' ? confirmed() : confirmed;
    },
    submit: async (userId, action) => {
      calls.submit.push([userId, action]);
      return typeof response === 'function' ? response() : response;
    },
    refresh: async () => {
      calls.refresh += 1;
    },
    onBusyChange: (id) => calls.busy.push(id),
  });
  return { runner, calls };
}

// Gate.
test('the frontend gate is OFF: no control is offered and nothing can be submitted', async () => {
  assert.equal(ACCOUNT_ACTIONS_ENABLED, false);
  assert.equal(availableAction(user(), ME), null);
  assert.equal(availableAction(user({ accountStatus: 'Suspended' }), ME), null);
  const { runner, calls } = harness({ enabled: ACCOUNT_ACTIONS_ENABLED });
  assert.deepEqual(await runner.run('suspend', user(), ME), { status: 'notAllowed' });
  assert.deepEqual(calls, { confirm: [], submit: [], refresh: 0, busy: [] });
});

test('the API call refuses to send while the gate is off, and sends no body, actor or role when on', () => {
  const api = read('api/admin.js');
  assert.match(api, /export async function changeAccountStatus\(token, userId, action\) \{\n  if \(!ACCOUNT_ACTIONS_ENABLED\) return \{ disabled: true, status: 0, body: null, networkError: null \};/);
  assert.match(api, /return request\(path, \{ method: 'POST', token, retry: false \}\);/);
  const call = api.slice(api.indexOf('export async function changeAccountStatus'));
  assert.ok(!/body:|actor|role|currentUserId/i.test(call.replace(/body: null/g, '')), 'no body, actor or role');
  assert.deepEqual(describeActionResult('suspend', user(), { disabled: true }), { ok: false, kind: 'warning', title: ACTION_MESSAGES.disabled, refresh: false });
  // The backend switch stays OFF too.
  assert.match(fs.readFileSync(path.join(__dirname, '..', '..', 'Program.cs'), 'utf8'), /AdminAccountSuspensionGate\(Enabled: false\)/);
});

test('the endpoints are exactly the backend routes; only a valid account id is put in the path', () => {
  assert.equal(accountActionPath(user().userId, 'suspend'), '/api/admin/users/b0000000-0000-4000-8000-000000000001/suspend');
  assert.equal(accountActionPath(user().userId.toUpperCase(), 'reactivate'), '/api/admin/users/b0000000-0000-4000-8000-000000000001/reactivate');
  assert.equal(accountActionPath('../overview', 'suspend'), null);
  assert.equal(accountActionPath(user().userId, 'delete'), null);
  assert.equal(accountActionPath(undefined, 'suspend'), null);
});

// Eligibility.
test('Suspend for Active accounts, Reactivate for Suspended accounts, nothing for deletion requests', () => {
  assert.equal(availableAction(user(), ME, true), 'suspend');
  assert.equal(availableAction(user({ role: 'Admin', userId: 'a0000000-0000-4000-8000-000000000002' }), ME, true), 'suspend');
  assert.equal(availableAction(user({ accountStatus: 'Suspended' }), ME, true), 'reactivate');
  assert.equal(availableAction(user({ accountStatus: 'DeletionRequested' }), ME, true), null);
  assert.equal(availableAction(user({ accountStatus: 'Unknown' }), ME, true), null);
});

test('your own account is never offered for suspension, including when your id is unknown', () => {
  const me = user({ userId: ME, role: 'Admin' });
  assert.equal(isOwnAccount(me, ME.toUpperCase()), true);
  assert.equal(availableAction(me, ME, true), null);
  assert.equal(availableAction(me, ME.toUpperCase(), true), null);
  assert.equal(availableAction(user(), null, true), null);
  assert.equal(availableAction(user(), 'not-an-id', true), null);
});

// Confirmation.
test('both actions ask first; cancelling sends nothing and keeps the list as it is', async () => {
  assert.deepEqual(confirmText('suspend', user()), {
    title: 'Suspend account?',
    body: 'Suspend Lina Haddad? They will not be able to use SmartNutrition until an administrator reactivates the account. Their information is kept.',
    confirm: 'Suspend',
  });
  assert.equal(confirmText('reactivate', user()).confirm, 'Reactivate');
  for (const [action, target] of [['suspend', user()], ['reactivate', user({ accountStatus: 'Suspended' })]]) {
    const { runner, calls } = harness({ confirmed: false });
    assert.deepEqual(await runner.run(action, target, ME), { status: 'cancelled' });
    assert.equal(calls.confirm.length, 1);
    assert.deepEqual(calls.submit, []);
    assert.equal(calls.refresh, 0);
    assert.equal(runner.busyId, null);
  }
});

// Success.
test('a confirmed suspension submits once for that account and reloads the list', async () => {
  const { runner, calls } = harness({ response: ok('Suspended') });
  const result = await runner.run('suspend', user(), ME);
  assert.equal(result.status, 'done');
  assert.deepEqual(result.outcome, { ok: true, kind: 'success', title: 'Lina Haddad is suspended. Their information is kept.', refresh: true });
  assert.deepEqual(calls.submit, [[user().userId, 'suspend']]);
  assert.equal(calls.refresh, 1);
  assert.deepEqual(calls.busy, [user().userId, null]);
});

test('a confirmed reactivation submits once and reloads; the reloaded list keeps the server status (e.g. a deletion request)', async () => {
  const { runner, calls } = harness({ response: ok('Active') });
  const result = await runner.run('reactivate', user({ accountStatus: 'Suspended' }), ME);
  assert.equal(result.outcome.title, 'Lina Haddad is active again.');
  assert.deepEqual(calls.submit, [[user().userId, 'reactivate']]);
  assert.equal(calls.refresh, 1);
  // After reactivation the server may list the account as DeletionRequested; the screen shows exactly that.
  const reloaded = pickUserList({ items: [user({ accountStatus: 'DeletionRequested' })], page: 1, pageSize: 25, totalCount: 1, totalPages: 1 });
  assert.equal(reloaded.items[0].accountStatus, 'DeletionRequested');
  assert.equal(availableAction(reloaded.items[0], ME, true), null);
});

// Errors.
test('403, 404, 409, 503, 400, 401 and network failures give clear messages', () => {
  const target = user();
  assert.deepEqual(describeActionResult('suspend', target, problem(403, 'Only an active System Administrator can change account status.')),
    { ok: false, kind: 'warning', title: ACTION_MESSAGES.forbidden, refresh: false, forbidden: true });
  assert.equal(describeActionResult('suspend', target, problem(403, 'This account is suspended.', { code: 'account_suspended' })).title, ACTION_MESSAGES.ownSuspended);
  assert.equal(describeActionResult('suspend', target, problem(404, 'Not Found')).title, ACTION_MESSAGES.notFound);
  assert.equal(describeActionResult('suspend', target, problem(404, 'Not Found')).refresh, true);
  assert.equal(describeActionResult('suspend', target, problem(409, 'This is the last active System Administrator; it cannot be suspended.')).title,
    'This is the last active System Administrator; it cannot be suspended.');
  assert.equal(describeActionResult('suspend', target, problem(409, 'You cannot suspend your own account.')).title, 'You cannot suspend your own account.');
  assert.equal(describeActionResult('suspend', target, problem(409, 'This account is already suspended.')).conflict, true);
  assert.equal(describeActionResult('reactivate', target, { status: 409, body: null }).title, ACTION_MESSAGES.conflictReactivate);
  const unavailable = describeActionResult('suspend', target, { ...problem(503, 'Account status is unavailable. Nothing was changed.'), retryAfterSeconds: 5 });
  assert.equal(unavailable.title, ACTION_MESSAGES.unavailable);
  assert.equal(unavailable.retryAfterSeconds, 5);
  assert.equal(unavailable.refresh, false);
  assert.equal(describeActionResult('suspend', target, problem(400, 'Choose a valid account.')).title, ACTION_MESSAGES.invalid);
  assert.equal(describeActionResult('suspend', target, problem(401, 'Unauthorized')).unauthorized, true);
  const offline = describeActionResult('suspend', target, { status: 0, body: null, networkError: 'Cannot reach the server.' });
  assert.equal(offline.title, ACTION_MESSAGES.connection);
  assert.equal(offline.refresh, true, 'the outcome is unknown, so the list is reloaded from the server');
  assert.equal(describeActionResult('suspend', target, { status: 500, body: null }).title, ACTION_MESSAGES.failed);
  assert.ok(!/\b(a0000000|b0000000)/.test(JSON.stringify(offline)));
});

test('error flows through the runner: submit once, reload when the state may have changed, never retry', async () => {
  const cases = [
    [problem(409, 'This is the last active System Administrator; it cannot be suspended.'), 1],
    [problem(404, 'Not Found'), 1],
    [problem(403, 'Forbidden'), 0],
    [problem(503, 'Unavailable'), 0],
    [{ status: 0, body: null, networkError: 'Cannot reach the server.' }, 1],
  ];
  for (const [response, refreshes] of cases) {
    const { runner, calls } = harness({ response });
    const result = await runner.run('suspend', user({ role: 'Admin', userId: 'a0000000-0000-4000-8000-000000000002' }), ME);
    assert.equal(result.outcome.ok, false);
    assert.equal(calls.submit.length, 1, `${response.status} submitted once`);
    assert.equal(calls.refresh, refreshes, `${response.status} refresh`);
    assert.equal(runner.busyId, null);
  }
  // A submit that throws is treated as a network failure, not a success.
  const { runner } = harness({ response: () => { throw new Error('boom'); } });
  assert.equal((await runner.run('suspend', user(), ME)).outcome.connection, true);
});

// Repeated submissions.
test('repeated taps while confirming or while the request runs are ignored', async () => {
  let release;
  const pending = new Promise((resolve) => { release = resolve; });
  const { runner, calls } = harness({ response: () => pending.then(() => ok('Suspended')) });
  const first = runner.run('suspend', user(), ME);
  assert.deepEqual(await runner.run('suspend', user(), ME), { status: 'busy' });
  assert.deepEqual(await runner.run('reactivate', user({ userId: 'b0000000-0000-4000-8000-000000000009', accountStatus: 'Suspended' }), ME), { status: 'busy' });
  release();
  assert.equal((await first).status, 'done');
  assert.equal(calls.submit.length, 1);
  assert.equal(calls.confirm.length, 1);
  // Free again afterwards.
  assert.equal((await runner.run('suspend', user(), ME)).status, 'done');
});

test('a tap while the confirmation is still open is ignored too', async () => {
  let answer;
  const { runner, calls } = harness({ confirmed: () => new Promise((resolve) => { answer = resolve; }) });
  const first = runner.run('suspend', user(), ME);
  await Promise.resolve();
  assert.deepEqual(await runner.run('suspend', user(), ME), { status: 'busy' });
  answer(true);
  await first;
  assert.equal(calls.confirm.length, 1);
  assert.equal(calls.submit.length, 1);
});

test('an action the account no longer qualifies for is refused before asking', async () => {
  const { runner, calls } = harness();
  assert.deepEqual(await runner.run('reactivate', user(), ME), { status: 'notAllowed' });
  assert.deepEqual(await runner.run('suspend', user({ userId: ME }), ME), { status: 'notAllowed' });
  assert.deepEqual(await runner.run('suspend', user({ accountStatus: 'DeletionRequested' }), ME), { status: 'notAllowed' });
  assert.deepEqual(calls.confirm, []);
  assert.deepEqual(calls.submit, []);
});

// Screen wiring.
test('the Users screen offers only availableAction, confirms first, disables while busy and keeps its filters', () => {
  const screen = read('app/admin/users.js');
  assert.match(screen, /action=\{availableAction\(user, currentUserId\)\}/);
  assert.match(screen, /setCurrentUserId\(session\.user\?\.id \?\? null\)/);
  assert.match(screen, /confirm: confirmAction/);
  assert.match(screen, /disabled=\{Boolean\(busyId\) \|\| data\.loading\}/);
  assert.match(screen, /refresh: \(\) => loadRef\.current\?\.\(\)/);
  assert.match(screen, /<Chips label="Account status filter" options=\{STATUS_FILTERS\}/);
  assert.match(screen, /<Chips label="Role filter" options=\{ROLE_FILTERS\}/);
  assert.ok(!/setData\(\(current\) => \(\{ \.\.\.current, value:/.test(screen), 'the list is never patched locally');
});
