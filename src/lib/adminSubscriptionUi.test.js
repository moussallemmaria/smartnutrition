// FR-083 (proposed) Phase 2: platform-admin Premium grant and cancel. Pure helpers plus source checks of the API
// client and screens. No network, payment or AI call.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./adminSubscriptionUi');

const repoRoot = path.resolve(__dirname, '../..');
const read = (file) => fs.readFileSync(path.join(repoRoot, file), 'utf8');
const code = (file) =>
  read(file)
    .split(/\r?\n/)
    .filter((line) => !line.trim().startsWith('//') && !line.trim().startsWith('*'))
    .join('\n');

const USER = 'c0000000-0000-4000-8000-000000000001';
const ADMIN = 'c0000000-0000-4000-8000-000000000002';
const problem = (status, title) => ({ status, body: { title }, networkError: null });
const M = ui.ADMIN_SUBSCRIPTION_MESSAGES;

// ------------------------------------------------------------------ authorization and own account

test('only regular users other than the administrator are offered subscription management', () => {
  assert.equal(ui.canManageSubscription({ userId: USER, role: 'User' }, ADMIN), true);
  assert.equal(ui.canManageSubscription({ userId: ADMIN, role: 'User' }, ADMIN), false);
  assert.equal(ui.canManageSubscription({ userId: ADMIN.toUpperCase(), role: 'User' }, ADMIN), false);
  for (const role of ['Admin', 'ClinicAdmin', 'Dietitian', 'Unknown']) {
    assert.equal(ui.canManageSubscription({ userId: USER, role }, ADMIN), false, role);
  }
  assert.equal(ui.canManageSubscription({ userId: 'not-a-guid', role: 'User' }, ADMIN), false);
  assert.equal(ui.canManageSubscription(null, ADMIN), false);
});

test('a non-admin caller gets the authorization state, never a success', () => {
  for (const result of [problem(403, 'platform_admin_required'), { status: 403, body: null, networkError: null }]) {
    const outcome = ui.describeAdminSubscriptionResult(result, 'grant');
    assert.equal(outcome.forbidden, true);
    assert.equal(outcome.title, M.forbidden);
    assert.equal(outcome.change, undefined);
  }
});

test('the server refusal of your own account and of non-regular accounts is shown plainly', () => {
  assert.equal(ui.describeAdminSubscriptionResult(problem(403, 'cannot_act_on_own_account'), 'grant').title, M.ownAccount);
  const regular = ui.describeAdminSubscriptionResult(problem(403, 'only_regular_users_can_subscribe'), 'grant');
  assert.equal(regular.title, M.regularOnly);
  assert.notEqual(regular.forbidden, true);
});

test('an expired session signs out', () => {
  assert.equal(ui.describeAdminSubscriptionResult({ status: 401, body: null }, 'cancel').unauthorized, true);
});

// ------------------------------------------------------------------ reason validation

test('a reason is required, trimmed and at most 500 characters', () => {
  assert.deepEqual(ui.validateReason('  Support compensation  '), { ok: true, value: 'Support compensation' });
  assert.equal(ui.validateReason('').error, M.reasonRequired);
  assert.equal(ui.validateReason('   ').error, M.reasonRequired);
  assert.equal(ui.validateReason(undefined).error, M.reasonRequired);
  assert.equal(ui.validateReason('x'.repeat(500)).ok, true);
  assert.equal(ui.validateReason('x'.repeat(501)).error, M.reasonTooLong);
  assert.equal(ui.validateReason('bad\u0000reason').error, M.reasonInvalid);
  assert.equal(ui.validateReason('line one\nline two').ok, true);
});

// ------------------------------------------------------------------ grant and cancel

test('paths are built only for a valid id and grant or cancel', () => {
  assert.equal(ui.adminSubscriptionPath(USER, 'grant'), `/api/admin/users/${USER}/subscription/grant`);
  assert.equal(ui.adminSubscriptionPath(USER, 'cancel'), `/api/admin/users/${USER}/subscription/cancel`);
  assert.equal(ui.adminSubscriptionPath(USER, 'refund'), null);
  assert.equal(ui.adminSubscriptionPath('../x', 'grant'), null);
});

test('a grant shows its new end date and asks for a refresh; only { status, endDate } is read', () => {
  const outcome = ui.describeAdminSubscriptionResult({ status: 200, body: { status: 'Active', endDate: '2027-01-22' } }, 'grant');
  assert.equal(outcome.kind, 'success');
  assert.match(outcome.title, /granted/i);
  assert.match(outcome.title, /22 Jan 2027/);
  assert.equal(outcome.refresh, true);
  assert.deepEqual(outcome.change, { action: 'grant', endDate: '2027-01-22', source: 'Granted' });
  assert.deepEqual(ui.pickAdminChange({ status: 'Active', endDate: '2027-01-22', audit: { after: {} } }), { status: 'Active', endDate: '2027-01-22' });
  // The old response shape (no status, with an audit payload) is not accepted as a success.
  assert.equal(ui.pickAdminChange({ subscriptionId: 's', endDate: '2027-01-22', audit: {} }), null);
});

test('a cancellation says it is immediate with no refund, shows no end date, and asks for a refresh', () => {
  const outcome = ui.describeAdminSubscriptionResult({ status: 200, body: { status: 'Cancelled', endDate: null } }, 'cancel');
  assert.equal(outcome.kind, 'success');
  assert.match(outcome.title, /immediately/);
  assert.match(outcome.title, /No refund/);
  assert.doesNotMatch(outcome.title, /\d{4}/);
  assert.equal(outcome.refresh, true);
  assert.match(M.noRefund, /immediately/);
});

// ------------------------------------------------------------------ the read view

const viewBody = (overrides = {}) => ({
  plan: 'Free',
  status: 'Free',
  startDate: null,
  endDate: null,
  renewalCancelled: false,
  canRenew: false,
  periods: [],
  ...overrides,
});

test('the view path is a plain GET route for a valid id only', () => {
  assert.equal(ui.adminSubscriptionPath(USER, 'view'), `/api/admin/users/${USER}/subscription`);
  assert.equal(ui.adminSubscriptionPath('x', 'view'), null);
});

test('a free user with no subscription shows Free, an empty history, and only grant', () => {
  const state = ui.describeViewState({ loading: false, result: ui.readViewResult({ status: 200, body: viewBody() }) });
  assert.equal(state.kind, 'ready');
  assert.deepEqual(state.view.rows, [['Plan', 'Free'], ['Status', 'Free, never subscribed']]);
  assert.equal(state.view.historyEmpty, M.historyEmpty);
  assert.deepEqual(state.view.actions, ['grant']);
});

test('active, renewal-cancelled, cancelled and expired subscriptions read distinctly', () => {
  const read = (body) => ui.describeAdminView(ui.pickAdminView(viewBody(body)));
  const active = read({ plan: 'Premium', status: 'Active', startDate: '2026-11-28', endDate: '2026-12-27', canRenew: true });
  assert.deepEqual(active.rows, [
    ['Plan', 'Premium'],
    ['Status', 'Premium, active'],
    ['Premium since', '28 Nov 2026'],
    ['Premium until', '27 Dec 2026'],
    ['Renewal available now', 'Yes'],
  ]);
  assert.deepEqual(active.actions, ['grant', 'cancel']);
  assert.equal(read({ plan: 'Premium', status: 'RenewalCancelled', renewalCancelled: true }).rows[1][1], 'Premium, renewal cancelled by the user');
  const cancelled = read({ status: 'Cancelled', startDate: '2026-12-23', endDate: '2027-01-22' });
  assert.equal(cancelled.rows[1][1], 'Cancelled by an administrator');
  assert.deepEqual(cancelled.actions, ['grant']);
  const expired = read({ status: 'Expired', startDate: '2026-10-01', endDate: '2026-10-31' });
  assert.deepEqual(expired.rows.slice(1), [['Status', 'Expired'], ['Last started', '1 Oct 2026'], ['Last ended', '31 Oct 2026']]);
  assert.equal(read({ status: 'Hacked' }).rows[1][1], 'Free, never subscribed');
});

test('history shows Paid and Granted periods distinctly, newest first, and drops anything else', () => {
  const view = ui.pickAdminView(viewBody({
    periods: [
      { startDate: '2026-11-23', endDate: '2026-12-22', source: 'Paid', paymentId: 'p-1', providerReference: 'r-1' },
      { startDate: '2026-12-23', endDate: '2027-01-22', source: 'Granted', reason: 'secret', grantedByUserId: ADMIN },
      { startDate: 'bad', endDate: '2027-01-22', source: 'Granted' },
    ],
  }));
  const plain = (startDate, endDate, source) => ({
    startDate, endDate, effectiveEndDate: endDate, endedEarly: false, endedBeforeStart: false, source,
  });
  assert.deepEqual(view.periods, [plain('2026-11-23', '2026-12-22', 'Paid'), plain('2026-12-23', '2027-01-22', 'Granted')]);
  const rows = ui.describeAdminView(view).history;
  assert.deepEqual(rows.map((row) => row.sourceLabel), ['Granted', 'Paid']);
  assert.equal(rows[0].range, '23 Dec 2026 – 22 Jan 2027');
  assert.doesNotMatch(JSON.stringify(view), /payment|provider|reason|secret|grantedBy/i);
});

test('a period shortened by an administrator shows its effective end and is marked ended early', () => {
  const view = ui.pickAdminView(viewBody({
    status: 'Cancelled',
    periods: [{ startDate: '2026-12-10', endDate: '2027-01-09', effectiveEndDate: '2026-12-23', endedEarly: true, endedBeforeStart: false, source: 'Paid' }],
  }));
  const [row] = ui.describeAdminView(view).history;
  assert.equal(row.range, '10 Dec 2026 – 23 Dec 2026');
  assert.equal(row.note, 'Ended early (was scheduled to 9 Jan 2027)');
  assert.equal(row.sourceLabel, 'Paid');
});

test('a future period cancelled before it started is shown as ended before it started', () => {
  const view = ui.pickAdminView(viewBody({
    status: 'Cancelled',
    periods: [
      { startDate: '2026-12-10', endDate: '2027-01-09', effectiveEndDate: '2026-12-23', endedEarly: true, endedBeforeStart: false, source: 'Paid' },
      { startDate: '2027-01-10', endDate: '2027-02-09', effectiveEndDate: null, endedEarly: false, endedBeforeStart: true, source: 'Granted' },
    ],
  }));
  const rows = ui.describeAdminView(view).history;
  assert.deepEqual(rows.map((row) => row.sourceLabel), ['Granted', 'Paid']);
  assert.equal(rows[0].range, 'From 10 Jan 2027');
  assert.equal(rows[0].note, 'Ended before it started (was scheduled to 9 Feb 2027)');
  assert.equal(view.periods[1].effectiveEndDate, null);
  assert.equal(view.periods[1].endedEarly, false);
});

test('periods without an admin cancellation keep their scheduled range and no note', () => {
  const view = ui.pickAdminView(viewBody({
    periods: [
      { startDate: '2026-10-01', endDate: '2026-10-31', effectiveEndDate: '2026-10-31', endedEarly: false, endedBeforeStart: false, source: 'Paid' },
      // An older response without effective fields reads the same way.
      { startDate: '2026-11-01', endDate: '2026-11-30', source: 'Granted' },
    ],
  }));
  const rows = ui.describeAdminView(view).history;
  assert.deepEqual(rows.map((row) => [row.range, row.note]), [
    ['1 Nov 2026 – 30 Nov 2026', null],
    ['1 Oct 2026 – 31 Oct 2026', null],
  ]);
  // A claimed early end without an effective date is not shown as ended early.
  const odd = ui.pickAdminView(viewBody({ periods: [{ startDate: '2026-10-01', endDate: '2026-10-31', effectiveEndDate: 'bad', endedEarly: true, source: 'Paid' }] }));
  assert.equal(odd.periods[0].effectiveEndDate, '2026-10-31');
});

test('the screen shows each history note under its effective range', () => {
  const screen = code('src/app/admin/user-subscription.js');
  assert.match(screen, /<Text style=\{styles\.detail\}>\{row\.range\}<\/Text>/);
  assert.match(screen, /\{row\.note \? <Text style=\{styles\.note\}>\{row\.note\}<\/Text> : null\}/);
});

test('the view states: loading, forbidden, own account, not a regular user, unavailable and errors', () => {
  assert.equal(ui.describeViewState({ loading: true, result: null }).kind, 'loading');
  const forbidden = ui.describeViewState({ result: ui.readViewResult(problem(403, 'platform_admin_required')) });
  assert.deepEqual([forbidden.kind, forbidden.title], ['forbidden', M.forbidden]);
  const own = ui.describeViewState({ result: ui.readViewResult(problem(403, 'cannot_act_on_own_account')) });
  assert.deepEqual([own.kind, own.title], ['refused', M.ownAccount]);
  const dietitian = ui.describeViewState({ result: ui.readViewResult(problem(403, 'only_regular_users_can_subscribe')) });
  assert.deepEqual([dietitian.kind, dietitian.title], ['refused', M.regularOnly]);
  assert.equal(ui.describeViewState({ result: ui.readViewResult(problem(404, 'user_not_found')) }).kind, 'refused');
  const unavailable = ui.describeViewState({ result: ui.readViewResult({ status: 503, body: {} }) });
  assert.deepEqual([unavailable.kind, unavailable.title, unavailable.retry], ['error', M.unavailable, true]);
  assert.equal(ui.describeViewState({ result: ui.readViewResult({ status: 0, networkError: 'x' }) }).title, M.connection);
  assert.equal(ui.describeViewState({ result: ui.readViewResult({ status: 200, body: null }) }).kind, 'error');
  assert.equal(ui.readViewResult({ status: 401, body: null }).unauthorized, true);
});

// ------------------------------------------------------------------ error states

test('errors map to plain messages', () => {
  assert.match(ui.describeAdminSubscriptionResult(problem(404, 'no_active_subscription'), 'cancel').title, /no active Premium/);
  assert.equal(ui.describeAdminSubscriptionResult(problem(400, 'reason_required'), 'grant').title, M.reasonRequired);
  assert.equal(ui.describeAdminSubscriptionResult({ status: 503, body: {} }, 'grant').title, M.unavailable);
  assert.equal(ui.describeAdminSubscriptionResult({ status: 0, networkError: 'offline' }, 'grant').title, M.connection);
  assert.equal(ui.describeAdminSubscriptionResult({ status: 200, body: {} }, 'grant').title, M.failed);
  assert.match(ui.describeAdminSubscriptionResult(problem(409, 'audit_refused'), 'grant').title, /audit/);
  assert.equal(ui.describeAdminSubscriptionResult(problem(409, 'Something else'), 'grant').title, 'Something else');
});

// ------------------------------------------------------------------ wiring

test('the API client reads with a plain GET and sends only { reason } on changes, without automatic retry', () => {
  const source = code('src/api/adminSubscription.js');
  const view = source.slice(source.indexOf('export async function getUserSubscription'), source.indexOf('export async function changeUserSubscription'));
  assert.match(view, /readViewResult\(await request\(path, \{ token \}\)\)/);
  const fn = source.slice(source.indexOf('export async function changeUserSubscription'));
  assert.match(fn, /adminSubscriptionPath\(userId, action\)/);
  assert.match(fn, /validateReason\(reason\)/);
  assert.match(fn, /body: \{ reason: checked\.value \}, retry: false/);
  assert.match(fn, /if \(action === 'view' \|\| !path \|\| !checked\.ok\) return \{ status: 400/);
  assert.doesNotMatch(source, /actor|role|amount|refund/i);
});

test('the screen trusts only the server view, validates and confirms first, and re-reads after a change', () => {
  const screen = code('src/app/admin/user-subscription.js');
  assert.doesNotMatch(screen, /params\.role|canManageSubscription/);
  assert.match(screen, /const result = await getUserSubscription\(session\.accessToken, userId\)/);
  assert.match(screen, /if \(running\.current \|\| state\.kind !== 'ready'\) return;/);
  assert.match(screen, /const checked = validateReason\(reason\)/);
  assert.match(screen, /const confirmed = await confirmAction\(/);
  assert.match(screen, /describeAdminSubscriptionResult\(result, action\)/);
  assert.match(screen, /if \(outcome\.refresh \|\| outcome\.forbidden\) await load\(\);/);
  assert.match(screen, /\{view\.actions\.includes\('cancel'\) \? \(/);
  assert.match(screen, /if \(outcome\.unauthorized\)/);
  assert.doesNotMatch(screen, /setData\(\(current\) => \(\{ \.\.\.current, result:/, 'the view is never patched locally');
});

test('the Users screen links to subscription management only for rows the helper allows, without a role param', () => {
  const users = read('src/app/admin/users.js');
  assert.match(users, /\{canManageSubscription\(user, currentUserId\) \? \(/);
  assert.match(users, /pathname: '\/admin\/user-subscription'/);
  assert.match(users, /params: \{ userId: user\.userId, name: user\.displayName \}/);
});
