const { test, beforeEach } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACCOUNT_STATUS_PATH,
  SUSPENDED_CODE,
  SUSPENDED_ROUTE,
  accountStatusView,
  interpretAccountStatus,
  isAccountSuspendedResponse,
  onAccountSuspended,
  reportIfAccountSuspended,
  shouldOpenSuspendedScreen,
  __resetAccountSuspensionListenersForTests,
} = require('./accountSuspension.js');

const ADMIN_ID = 'a0000000-0000-4000-8000-000000000001';
const suspendedRefusal = () => ({
  status: 403,
  body: { status: 403, title: 'This account is suspended.', code: 'account_suspended' },
  networkError: null,
});
const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');

beforeEach(() => __resetAccountSuspensionListenersForTests());

// Suspended.
test('recognizes only the backend 403 with code account_suspended', () => {
  assert.equal(SUSPENDED_CODE, 'account_suspended');
  assert.equal(isAccountSuspendedResponse(suspendedRefusal()), true);
  assert.equal(isAccountSuspendedResponse({ status: 403, body: { title: 'Only the clinic administrator can do this.' } }), false);
  assert.equal(isAccountSuspendedResponse({ status: 403, body: { code: 'account_status_unavailable' } }), false);
  assert.equal(isAccountSuspendedResponse({ status: 403, body: null }), false);
  assert.equal(isAccountSuspendedResponse({ status: 200, body: { code: 'account_suspended' } }), false);
  assert.equal(isAccountSuspendedResponse({ status: 401, body: { code: 'account_suspended' } }), false);
  assert.equal(isAccountSuspendedResponse({ status: 403, body: 'account_suspended' }), false);
  assert.equal(isAccountSuspendedResponse(null), false);
});

test('suspended status shows the status and date, and never who suspended the account', () => {
  const status = interpretAccountStatus({
    status: 200,
    body: { accountStatus: 'Suspended', suspendedAt: '2026-12-20T17:28:59Z', suspendedByUserId: ADMIN_ID, role: 'Admin' },
  });
  assert.deepEqual(status, { state: 'suspended', suspendedAt: '2026-12-20T17:28:59.000Z' });

  const view = accountStatusView(status, { locale: 'en-US' });
  assert.equal(view.key, 'suspended');
  assert.equal(view.title, 'Your account is suspended');
  assert.equal(view.statusLabel, 'Status: Suspended since December 20, 2026');
  assert.match(view.body, /information is kept/);
  assert.match(view.guidance, /contact the SmartNutrition team/);
  assert.equal(view.canContinue, false);
  const shown = JSON.stringify(view);
  assert.ok(!shown.includes(ADMIN_ID));
  assert.ok(!/suspendedBy|administrator id|Admin One/i.test(shown));
});

test('suspended status without a usable date still shows the status', () => {
  assert.deepEqual(interpretAccountStatus({ status: 200, body: { accountStatus: 'Suspended', suspendedAt: 'not a date' } }), { state: 'suspended', suspendedAt: null });
  assert.equal(accountStatusView({ state: 'suspended', suspendedAt: null }).statusLabel, 'Status: Suspended');
});

test('a suspension refusal notifies the app once per refused request; listeners cannot break requests', () => {
  const seen = [];
  onAccountSuspended((event) => seen.push(event.path));
  onAccountSuspended(() => {
    throw new Error('navigation failed');
  });
  assert.equal(reportIfAccountSuspended('/api/profile', suspendedRefusal()), true);
  assert.equal(reportIfAccountSuspended('/api/account/appointments', suspendedRefusal()), true);
  assert.deepEqual(seen, ['/api/profile', '/api/account/appointments']);
});

test('the suspended screen opens once, not again while it is showing', () => {
  assert.equal(SUSPENDED_ROUTE, '/account-suspended');
  assert.equal(shouldOpenSuspendedScreen('/home'), true);
  assert.equal(shouldOpenSuspendedScreen('/account-suspended'), false);
  assert.equal(shouldOpenSuspendedScreen('/account-suspended/'), false);
  assert.equal(shouldOpenSuspendedScreen('/account-suspended?x=1'), false);
});

// Active.
test('active and no-profile statuses are not suspensions and let the user continue', () => {
  const active = interpretAccountStatus({ status: 200, body: { accountStatus: 'Active', suspendedAt: null } });
  assert.deepEqual(active, { state: 'active' });
  assert.equal(accountStatusView(active).canContinue, true);
  assert.equal(accountStatusView(active).statusLabel, 'Status: Active');
  const noProfile = interpretAccountStatus({ status: 404, body: { title: 'No account profile exists yet.' } });
  assert.deepEqual(noProfile, { state: 'noProfile' });
  assert.equal(accountStatusView(noProfile).canContinue, true);
});

test('ordinary responses of an active account never notify the app', () => {
  const seen = [];
  onAccountSuspended(() => seen.push('suspended'));
  for (const result of [
    { status: 200, body: { ok: true } },
    { status: 204, body: null },
    { status: 400, body: { title: 'Invalid' } },
    { status: 403, body: { title: 'Only an active System Administrator can change account status.' } },
    { status: 404, body: null },
    { status: 409, body: { title: 'Conflict' } },
  ]) {
    assert.equal(reportIfAccountSuspended('/api/profile', result), false);
  }
  assert.deepEqual(seen, []);
});

// Anonymous / signed out.
test('a signed-out or anonymous status check is not a suspension', () => {
  const status = interpretAccountStatus({ status: 401, body: null });
  assert.deepEqual(status, { state: 'signedOut' });
  assert.equal(accountStatusView(status).canContinue, false);
  assert.equal(accountStatusView(status).title, null);
  assert.equal(isAccountSuspendedResponse({ status: 401, body: null }), false);
});

// Unavailable status.
test('network errors, timeouts and server failures never mark the account suspended', () => {
  const seen = [];
  onAccountSuspended(() => seen.push('suspended'));
  const failures = [
    { status: 0, body: null, networkError: 'Cannot reach the server.', failureKind: 'connection' },
    { status: 0, body: null, networkError: 'Timed out.', timedOut: true },
    { status: 503, body: { status: 503, title: 'Your account status could not be checked. Try again.', code: 'account_status_unavailable' }, retryAfterSeconds: 5 },
    { status: 500, body: null },
    { status: 502, body: null },
    { status: 200, body: { accountStatus: 'Banned' } },
    { status: 200, body: null },
    { status: 200, body: 'Suspended' },
    // Even a body that looks like a refusal does not count when the request itself failed.
    { status: 403, body: { code: 'account_suspended' }, networkError: 'Cannot reach the server.' },
    undefined,
  ];
  for (const failure of failures) {
    const status = interpretAccountStatus(failure);
    assert.equal(status.state, 'unavailable', JSON.stringify(failure));
    const view = accountStatusView(status);
    assert.equal(view.key, 'unavailable');
    assert.equal(view.canContinue, false);
    assert.ok(!/suspended/i.test(`${view.title} ${view.body}`));
    reportIfAccountSuspended('/api/profile', failure);
  }
  assert.equal(interpretAccountStatus(failures[2]).retryAfterSeconds, 5);
  assert.deepEqual(seen, []);
});

test('the status endpoint itself never triggers the suspended screen', () => {
  const seen = [];
  onAccountSuspended(() => seen.push('suspended'));
  assert.equal(ACCOUNT_STATUS_PATH, '/api/account/status');
  assert.equal(reportIfAccountSuspended(ACCOUNT_STATUS_PATH, suspendedRefusal()), false);
  assert.deepEqual(seen, []);
});

// Wiring.
test('requests report suspensions and still return the same result to every screen', () => {
  const http = read('api/http.js');
  assert.match(http, /import \{ reportIfAccountSuspended \} from '\.\.\/lib\/accountSuspension';/);
  assert.match(http, /if \(options\.retry === false \|\| !shouldRetry\(first\)\) return reported\(path, first\);/);
  assert.match(http, /return reported\(path, await requestOnce\(path, options\)\);/);
  assert.match(http, /function reported\(path, result\) \{\n  reportIfAccountSuspended\(path, result\);\n  return result;\n\}/);
  // 403 is still never retried.
  assert.match(http, /return result\.networkError != null \|\| result\.status === 502 \|\| result\.status === 408 \|\| result\.status === 503;/);
});

test('the layout opens the screen, which reads only the own status and sends no user id', () => {
  const layout = read('app/_layout.js').replace(/\r\n/g, '\n'); // same check for CRLF and LF checkouts
  assert.match(layout, /onAccountSuspended\(\(\) => \{\n\s+if \(shouldOpenSuspendedScreen\(pathnameRef\.current\)\) router\.replace\(SUSPENDED_ROUTE\);/);
  const api = read('api/accountStatus.js');
  assert.match(api, /request\(ACCOUNT_STATUS_PATH, \{ token \}\)/);
  const screen = read('app/account-suspended.js');
  assert.match(screen, /getAccountStatus\(session\.accessToken\)/);
  assert.match(screen, /accountStatusView\(status\)/);
  for (const source of [api, screen]) {
    assert.ok(!/suspendedBy|SuspendedByUserID|userId|user\.id/i.test(source), 'no identity is sent or shown');
  }
  // Signed-out checks go back to sign-in, as elsewhere in the app.
  assert.match(screen, /router\.replace\('\/sign-in\?expired=1'\)/);
});
