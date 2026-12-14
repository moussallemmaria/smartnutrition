// FR-069 Phase 6: mobile deposit payment flow. Mocked API responses only; no network, no provider.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  TEST_PAYMENT_LABEL,
  PAYMENT_RETURN_URL,
  PAYMENT_MESSAGES,
  pickPaymentMethods,
  pickPaymentAttempt,
  canSwitchMethod,
  otherPaymentsNote,
  checkoutUrl,
  describeAttempt,
  attemptDetailRows,
  describeRequestFailure,
  paymentReturnRoute,
  utcIso,
} = require('./paymentUi');
const { createDepositPaymentFlow } = require('./paymentFlow');
const { openCheckoutUrl } = require('./paymentCheckout');
const returnStore = require('./paymentReturnStore');

const repoRoot = path.resolve(__dirname, '../..');
const read = (file) => fs.readFileSync(path.join(repoRoot, file), 'utf8');

const LABEL = 'Test payment – no money moved';
const BASE = 'http://192.168.1.20:5227';
const CHECKOUT = '/api/payments/simulated/checkout/sim-0a1b2c-3d4e5f#token=AbC_d-123xyz';
const APPOINTMENT = '11111111-1111-1111-1111-111111111111';

const methodsBody = (methods = ['Card', 'Whish', 'OMT'], extra = {}) => ({
  available: methods.length > 0,
  message: methods.length > 0 ? null : "Online payment isn't available in this version of SmartNutrition.",
  methods: methods.map((method) => ({ method, isTest: true, testLabel: LABEL })),
  ...extra,
});

const attemptBody = (overrides = {}) => ({
  paymentId: 'p-1',
  appointmentId: APPOINTMENT,
  method: 'Card',
  status: 'Pending',
  statusReason: null,
  amount: 27.5,
  currency: 'USD',
  attemptExpiresAt: '2026-12-14T10:25:00Z',
  checkoutPath: null,
  isTest: true,
  testLabel: LABEL,
  appointmentStatus: 'PendingDeposit',
  recordLost: false,
  reversalLabel: null,
  notice: null,
  ...overrides,
});

const ok = (overrides) => ({ ok: true, attempt: pickPaymentAttempt(attemptBody(overrides)) });

/** Records every call. Each endpoint can be a value, a function, or a queue of values. */
function mockApi(overrides = {}) {
  const calls = { listMethods: 0, currentAttempt: [], startAttempt: [], verifyAttempt: [], cancelAttempt: [] };
  const answer = (spec, ...args) => {
    if (Array.isArray(spec)) return spec.length > 1 ? spec.shift() : spec[0];
    return typeof spec === 'function' ? spec(...args) : spec;
  };
  const specs = {
    listMethods: { ok: true, methods: pickPaymentMethods(methodsBody()) },
    currentAttempt: { ok: false, notFound: true, title: 'This appointment has no payment attempt.' },
    startAttempt: ok({ checkoutPath: CHECKOUT }),
    verifyAttempt: ok({ status: 'Succeeded', appointmentStatus: 'Booked' }),
    cancelAttempt: ok({ status: 'Failed', statusReason: 'Abandoned' }),
    ...overrides,
  };
  return {
    calls,
    api: {
      listMethods: async () => {
        calls.listMethods += 1;
        return answer(specs.listMethods);
      },
      currentAttempt: async (id) => {
        calls.currentAttempt.push(id);
        return answer(specs.currentAttempt, id);
      },
      startAttempt: async (id, method, ...rest) => {
        calls.startAttempt.push({ id, method, rest });
        return answer(specs.startAttempt, id, method);
      },
      verifyAttempt: async (id, paymentId) => {
        calls.verifyAttempt.push({ id, paymentId });
        return answer(specs.verifyAttempt, id, paymentId);
      },
      cancelAttempt: async (id, paymentId, ...rest) => {
        calls.cancelAttempt.push({ id, paymentId, rest });
        return answer(specs.cancelAttempt, id, paymentId);
      },
    },
  };
}

function makeFlow({ api, browser = async () => ({ type: 'success' }), canStart = () => true } = {}) {
  const opened = [];
  const confirmed = [];
  const changed = [];
  const states = [];
  const flow = createDepositPaymentFlow({
    api,
    apiBaseUrl: BASE,
    appointmentId: APPOINTMENT,
    returnStore,
    canStart,
    openCheckout: async (url) => {
      opened.push(url);
      return typeof browser === 'function' ? browser(url) : browser;
    },
    onChange: (state) => states.push(state),
    onConfirmed: (attempt) => confirmed.push(attempt),
    onAppointmentChanged: (attempt) => changed.push(attempt),
  });
  return { flow, opened, confirmed, changed, states };
}

const deferred = () => {
  let resolve;
  const promise = new Promise((r) => {
    resolve = r;
  });
  return { promise, resolve };
};

// ---- 1, 2, 3, 4: methods -----------------------------------------------------------------------

test('1. only the methods the server enabled are shown, in a fixed order, without duplicates', () => {
  const picked = pickPaymentMethods({
    available: true,
    methods: [
      { method: 'OMT', isTest: true, testLabel: LABEL },
      { method: 'card', isTest: true, testLabel: LABEL },
      { method: 'Card', isTest: true, testLabel: LABEL },
      { method: 'PayPal', isTest: true, testLabel: LABEL },
      null,
    ],
  });
  assert.equal(picked.available, true);
  assert.deepEqual(picked.methods.map((item) => item.method), ['Card', 'OMT']);
  assert.equal(picked.message, null);
});

test('2. disabled payment methods: unavailable with the server message, and nothing can start', async () => {
  const off = pickPaymentMethods(methodsBody([]));
  assert.deepEqual(off, { available: false, message: "Online payment isn't available in this version of SmartNutrition.", methods: [] });
  // "available" without any known method, or a malformed body, is still unavailable.
  assert.equal(pickPaymentMethods({ available: true, methods: [{ method: 'Bitcoin' }] }).available, false);
  assert.equal(pickPaymentMethods(null).available, false);
  assert.equal(pickPaymentMethods(null).message, PAYMENT_MESSAGES.paymentsUnavailable);
  // Methods present but "available": false is respected (availability is never assumed).
  assert.equal(pickPaymentMethods({ available: false, methods: [{ method: 'Card' }] }).methods.length, 0);

  const { api, calls } = mockApi({ listMethods: { ok: true, methods: off } });
  const { flow, opened } = makeFlow({ api });
  await flow.load();
  await flow.start();
  assert.equal(flow.getState().methods.available, false);
  assert.equal(calls.startAttempt.length, 0);
  assert.equal(opened.length, 0);
  assert.equal(flow.select('Card'), false);
});

test('3. Card, Whish and OMT can each be selected and are sent as chosen; others are refused', async () => {
  for (const method of ['Card', 'Whish', 'OMT']) {
    const { api, calls } = mockApi();
    const { flow } = makeFlow({ api });
    await flow.load();
    assert.equal(flow.getState().selectedMethod, 'Card');
    assert.equal(flow.select(method), true);
    await flow.start();
    assert.deepEqual(calls.startAttempt.map((call) => call.method), [method]);
  }
  const { api } = mockApi({ listMethods: { ok: true, methods: pickPaymentMethods(methodsBody(['Whish'])) } });
  const { flow } = makeFlow({ api });
  await flow.load();
  assert.equal(flow.getState().selectedMethod, 'Whish');
  assert.equal(flow.select('Card'), false);
  assert.equal(flow.select('PayPal'), false);
});

test('4. the test label is shown exactly as "Test payment – no money moved"', () => {
  assert.equal(TEST_PAYMENT_LABEL, 'Test payment – no money moved');
  const [card] = pickPaymentMethods(methodsBody(['Card'])).methods;
  assert.equal(card.testLabel, 'Test payment – no money moved');
  // A test method without a label still gets the exact label; a non-test method gets none.
  assert.equal(pickPaymentMethods({ available: true, methods: [{ method: 'Card', isTest: true }] }).methods[0].testLabel, LABEL);
  assert.equal(pickPaymentMethods({ available: true, methods: [{ method: 'Card', isTest: false }] }).methods[0].testLabel, null);
  assert.equal(pickPaymentAttempt(attemptBody()).testLabel, LABEL);

  const component = read('src/components/OnlineDepositPayment.js');
  assert.match(component, /selected\?\.testLabel \? <Text style=\{styles\.testLabel\}>\{selected\.testLabel\}<\/Text>/);
  assert.match(component, /attempt\.testLabel \? <Text style=\{styles\.testLabel\}>\{attempt\.testLabel\}<\/Text>/);
});

// ---- 5, 6, 7, 8: start, amount, resume, checkout link -------------------------------------------

test('5. starting sends only the selected method and opens the returned checkout', async () => {
  const { api, calls } = mockApi();
  const { flow, opened } = makeFlow({ api });
  await flow.load();
  await flow.start();
  assert.deepEqual(calls.startAttempt, [{ id: APPOINTMENT, method: 'Card', rest: [] }]);
  assert.deepEqual(opened, [`${BASE}${CHECKOUT}`]);

  const client = read('src/api/payments.js');
  assert.match(client, /body: \{ method \},/);
  assert.match(client, /\/payment-attempts`/);
  assert.match(client, /\/api\/account\/payments\/methods/);
  assert.match(client, /\/current`/);
  assert.match(client, /\/verify`/);
  assert.match(client, /\/cancel`/);
  // Payment POSTs (start, verify, cancel) are never retried automatically.
  assert.equal((client.replace(/\/\/.*$/gm, '').match(/retry: false/g) || []).length, 3);
});

test('6. amount and currency come only from the server and are never sent', async () => {
  const attempt = pickPaymentAttempt(attemptBody({ amount: 27.5, currency: 'usd' }));
  assert.match(attempt.amountLabel, /^27\.50 USD$/);
  assert.equal(attemptDetailRows(attempt)[0].label, 'Deposit');
  assert.match(attemptDetailRows(attempt)[0].value, /27\.50 USD/);

  const client = read('src/api/payments.js');
  for (const field of ['amount', 'currency', 'userId', 'cardNumber', 'cvv', 'pin']) {
    assert.doesNotMatch(client.replace(/\/\/.*$/gm, ''), new RegExp(`body:[^\\n]*${field}`, 'i'), field);
  }
});

test('7. reopening resumes the open attempt with its original expiry and the same method', async () => {
  const pending = attemptBody({ method: 'Whish', attemptExpiresAt: '2026-12-14T10:25:00Z' });
  const { api, calls } = mockApi({
    currentAttempt: { ok: true, attempt: pickPaymentAttempt(pending) },
    verifyAttempt: [
      { ok: true, attempt: pickPaymentAttempt(pending) },
      ok({ method: 'Whish', status: 'Succeeded', appointmentStatus: 'Booked' }),
    ],
    startAttempt: { ok: true, attempt: pickPaymentAttempt({ ...pending, checkoutPath: CHECKOUT }) },
  });
  const { flow, opened, confirmed } = makeFlow({ api });

  await flow.load();
  // Opening the screen checks the pending attempt once; it does not start a new one.
  assert.equal(calls.verifyAttempt.length, 1);
  assert.equal(calls.startAttempt.length, 0);
  const state = flow.getState();
  assert.equal(state.view.state, 'pending');
  assert.equal(state.view.canResume, true);
  assert.equal(state.selectedMethod, 'Whish');
  assert.equal(state.attempt.attemptExpiresAt, '2026-12-14T10:25:00.000Z');

  await flow.resume();
  assert.deepEqual(calls.startAttempt.map((call) => call.method), ['Whish']);
  assert.equal(opened.length, 1);
  // The expiry shown is still the server's original one; the app never sends or extends it.
  assert.equal(flow.getState().attempt.attemptExpiresAt, '2026-12-14T10:25:00.000Z');
  assert.equal(confirmed.length, 1);

  // An attempt time without a zone is read as UTC.
  assert.equal(utcIso('2026-12-14T10:25:00'), '2026-12-14T10:25:00.000Z');
});

test('8. the checkout URL is the API base joined to the returned path, and nothing else', () => {
  assert.equal(checkoutUrl(BASE, CHECKOUT), `${BASE}${CHECKOUT}`);
  assert.equal(checkoutUrl(`${BASE}/`, CHECKOUT), `${BASE}${CHECKOUT}`);
  assert.equal(checkoutUrl('https://api.example.test', CHECKOUT), `https://api.example.test${CHECKOUT}`);
  const refused = [
    [BASE, 'https://evil.test/api/payments/simulated/checkout/sim-1#token=a'],
    [BASE, '/api/payments/other/sim-1#token=a'],
    [BASE, '/api/payments/simulated/checkout/sim-1'],
    [BASE, '/api/payments/simulated/checkout/sim-1?token=abc'],
    [BASE, '/api/payments/simulated/checkout/../x#token=abc'],
    [BASE, '/api/payments/simulated/checkout/sim-1#token=a&next=https://evil'],
    [null, CHECKOUT],
    ['javascript:alert(1)', CHECKOUT],
    ['http://host?x=1', CHECKOUT],
  ];
  for (const [base, checkout] of refused) assert.equal(checkoutUrl(base, checkout), null, `${base} ${checkout}`);
});

test('8b. the checkout link is used once and never kept, stored or logged', async () => {
  const { api } = mockApi();
  const { flow, states } = makeFlow({ api });
  await flow.load();
  await flow.start();
  for (const state of states) {
    assert.doesNotMatch(JSON.stringify(state), /token=|\/checkout\//);
  }
  assert.equal(JSON.stringify(returnStore.getPendingPaymentReturn() || {}).includes('token'), false);

  const sources = [
    'src/api/payments.js',
    'src/lib/paymentUi.js',
    'src/lib/paymentFlow.js',
    'src/lib/paymentCheckout.js',
    'src/lib/paymentReturnStore.js',
    'src/components/OnlineDepositPayment.js',
    'src/app/payments/return.js',
  ].map((file) => [file, read(file)]);
  for (const [file, source] of sources) {
    assert.doesNotMatch(source, /SecureStore|AsyncStorage|localStorage|sessionStorage|saveSession/, file);
    assert.doesNotMatch(source, /console\./, file);
  }
  // No card or wallet credential fields anywhere in the payment UI.
  const component = read('src/components/OnlineDepositPayment.js');
  assert.doesNotMatch(component, /TextInput|Field\b|cardNumber|cvv|expiry date|wallet pin/i);
});

test('8c. an invalid checkout link is not opened and asks to try again', async () => {
  const { api } = mockApi({ startAttempt: ok({ checkoutPath: 'https://evil.test/pay#token=a' }) });
  const { flow, opened } = makeFlow({ api });
  await flow.load();
  await flow.start();
  assert.equal(opened.length, 0);
  assert.equal(flow.getState().failure.title, PAYMENT_MESSAGES.checkoutLinkInvalid);
});

// ---- 9, 10: return handling ---------------------------------------------------------------------

test('9. native: the auth session uses the fixed return address and its URL is discarded', async () => {
  assert.equal(PAYMENT_RETURN_URL, 'smartnutrition://payments/return');
  const calls = [];
  const webBrowser = {
    openAuthSessionAsync: async (url, redirect) => {
      calls.push([url, redirect]);
      return { type: 'success', url: 'smartnutrition://payments/return?status=paid&token=x' };
    },
  };
  const result = await openCheckoutUrl(`${BASE}${CHECKOUT}`, { platform: 'ios', webBrowser });
  assert.deepEqual(calls, [[`${BASE}${CHECKOUT}`, 'smartnutrition://payments/return']]);
  assert.deepEqual(result, { type: 'success' });
  assert.deepEqual(await openCheckoutUrl('x', { platform: 'android', webBrowser: { openAuthSessionAsync: async () => ({ type: 'dismiss' }) } }), { type: 'dismiss' });
  assert.deepEqual(await openCheckoutUrl('x', { platform: 'android', webBrowser: { openAuthSessionAsync: async () => { throw new Error('x'); } } }), { type: 'error' });

  // The deep-link screen only goes back to the pay screen; it confirms nothing and reads no parameters.
  assert.deepEqual(paymentReturnRoute({ pending: null, canGoBack: true }), { action: 'back', route: null });
  assert.deepEqual(paymentReturnRoute({ pending: { appointmentId: APPOINTMENT }, canGoBack: false }), {
    action: 'replace',
    route: `/appointments/pay?appointmentId=${APPOINTMENT}`,
  });
  assert.deepEqual(paymentReturnRoute({ pending: null, canGoBack: false }), { action: 'replace', route: '/appointments' });
  assert.deepEqual(paymentReturnRoute({ pending: { appointmentId: '../x?y' }, canGoBack: false }), { action: 'replace', route: '/appointments' });
  const screen = read('src/app/payments/return.js');
  assert.doesNotMatch(screen, /useLocalSearchParams|useGlobalSearchParams|verifyPaymentAttempt|Succeeded/);
  assert.match(screen, /paymentReturnRoute\(/);
});

test('9b. a return link (success) is only a reason to verify, never a success by itself', async () => {
  const { api, calls } = mockApi({ verifyAttempt: ok({ status: 'Pending' }) });
  const { flow, confirmed } = makeFlow({ api, browser: { type: 'success' } });
  await flow.load();
  await flow.start();
  assert.equal(calls.verifyAttempt.length, 1);
  assert.equal(confirmed.length, 0);
  assert.equal(flow.getState().view.state, 'pending');
  assert.equal(flow.getState().view.confirmed, false);
});

test('10. Expo Web: the checkout opens in a new tab and is verified when the app tab is focused', async () => {
  const opened = [];
  const tab = { opener: 'app' };
  const result = await openCheckoutUrl(`${BASE}${CHECKOUT}`, {
    platform: 'web',
    openWindow: (url, target) => {
      opened.push([url, target]);
      return tab;
    },
  });
  assert.deepEqual(result, { type: 'opened' });
  assert.deepEqual(opened, [[`${BASE}${CHECKOUT}`, '_blank']]);
  assert.equal(tab.opener, null);
  assert.deepEqual(await openCheckoutUrl('x', { platform: 'web', openWindow: () => null }), { type: 'blocked' });

  const { api, calls } = mockApi();
  const { flow, confirmed } = makeFlow({ api, browser: { type: 'opened' } });
  await flow.load();
  await flow.start();
  assert.equal(flow.getState().webReturnHint, true);
  assert.equal(flow.getState().awaitingReturn, true);
  assert.equal(flow.getState().message.title, PAYMENT_MESSAGES.webReturn);
  assert.equal(calls.verifyAttempt.length, 0);
  await flow.onAppActive();
  assert.equal(calls.verifyAttempt.length, 1);
  assert.equal(confirmed.length, 1);

  const blocked = makeFlow({ api: mockApi().api, browser: { type: 'blocked' } });
  await blocked.flow.load();
  await blocked.flow.start();
  assert.equal(blocked.flow.getState().failure.title, PAYMENT_MESSAGES.popupBlocked);
  assert.equal(blocked.flow.getState().awaitingReturn, false);
});

// ---- 11–18: outcomes ----------------------------------------------------------------------------

test('11. only a verified Succeeded result confirms, once', async () => {
  const { api } = mockApi();
  const { flow, confirmed } = makeFlow({ api });
  await flow.load();
  await flow.start();
  assert.equal(confirmed.length, 1);
  assert.equal(confirmed[0].status, 'Succeeded');
  assert.equal(flow.getState().view.title, 'Deposit confirmed. Your appointment is booked.');
  assert.equal(describeAttempt(pickPaymentAttempt(attemptBody({ status: 'Succeeded', appointmentStatus: 'Booked' }))).confirmed, true);
  for (const status of ['Pending', 'Failed', 'RefundPending', 'Reversed', 'Refunded', 'Weird']) {
    assert.equal(describeAttempt(pickPaymentAttempt(attemptBody({ status }))).confirmed, false, status);
  }

  const pay = read('src/app/appointments/pay.js');
  assert.match(pay, /if \(attempt\?\.status !== 'Succeeded' \|\| attempt\?\.appointmentStatus !== 'Booked'\) return;/);
});

test('12. a declined payment says so and allows another try while the hold lasts', async () => {
  const { api } = mockApi({ verifyAttempt: ok({ status: 'Failed', statusReason: 'Declined', notice: 'x' }) });
  const { flow, confirmed } = makeFlow({ api });
  await flow.load();
  await flow.start();
  const view = flow.getState().view;
  assert.equal(view.reason, 'declined');
  assert.equal(view.title, PAYMENT_MESSAGES.declined);
  assert.equal(view.canRetry, true);
  assert.equal(confirmed.length, 0);
});

test('13. a cancelled or closed checkout is never treated as paid', async () => {
  for (const type of ['cancel', 'dismiss']) {
    const { api, calls } = mockApi({ verifyAttempt: ok({ status: 'Pending' }) });
    const { flow, confirmed } = makeFlow({ api, browser: { type } });
    await flow.load();
    await flow.start();
    assert.equal(calls.verifyAttempt.length, 1, type);
    assert.equal(flow.getState().view.state, 'pending', type);
    assert.equal(confirmed.length, 0, type);
  }
  const view = describeAttempt(pickPaymentAttempt(attemptBody({ status: 'Failed', statusReason: 'Abandoned' })));
  assert.equal(view.reason, 'cancelled');
  assert.equal(view.title, PAYMENT_MESSAGES.cancelled);
});

test('14. a pending result keeps checking available and shows the original attempt expiry', () => {
  const attempt = pickPaymentAttempt(attemptBody());
  const view = describeAttempt(attempt);
  assert.equal(view.state, 'pending');
  assert.equal(view.canVerify, true);
  assert.match(view.title, /not confirmed yet/);
  assert.ok(view.detail.startsWith('This payment attempt is open until'));
  const rows = attemptDetailRows(attempt).map((row) => row.label);
  assert.deepEqual(rows, ['Deposit', 'Method', 'Pay before', 'Payment status']);
});

test('15. provider outage keeps the attempt pending and the user can retry', async () => {
  const outage = {
    ok: false,
    unavailable: true,
    retryAfterSeconds: 30,
    title: 'The payment service is not responding. Try again in a moment; your reservation is kept until it expires.',
  };
  const { api, calls } = mockApi({
    verifyAttempt: [outage, ok({ status: 'Succeeded', appointmentStatus: 'Booked' })],
  });
  const { flow, confirmed } = makeFlow({ api });
  await flow.load();
  await flow.start();
  let state = flow.getState();
  assert.equal(state.failure.retryable, true);
  assert.equal(state.failure.retryAfterSeconds, 30);
  assert.equal(state.attempt.status, 'Pending');
  assert.equal(confirmed.length, 0);
  await flow.verify();
  state = flow.getState();
  assert.equal(calls.verifyAttempt.length, 2);
  assert.equal(state.failure, null);
  assert.equal(confirmed.length, 1);

  // Outage while starting: nothing opens; a later start works.
  const starting = mockApi({ startAttempt: [{ ...outage }, ok({ checkoutPath: CHECKOUT })] });
  const second = makeFlow({ api: starting.api });
  await second.flow.load();
  await second.flow.start();
  assert.equal(second.opened.length, 0);
  assert.equal(second.flow.getState().failure.retryable, true);
  await second.flow.start();
  assert.equal(second.opened.length, 1);
  assert.equal(describeRequestFailure({ ok: false, rateLimited: true, retryAfterSeconds: 12 }).title, PAYMENT_MESSAGES.rateLimited);
});

test('16. an expired hold cannot start a payment and offers booking again', async () => {
  const expired = {
    ok: false,
    conflict: true,
    title: 'This reservation expired because the deposit was not paid within 30 minutes. Book the time again.',
  };
  const { api } = mockApi({ startAttempt: expired });
  const { flow, opened, changed } = makeFlow({ api });
  await flow.load();
  await flow.start();
  const failure = flow.getState().failure;
  assert.equal(failure.holdExpired, true);
  assert.equal(failure.title, expired.title);
  assert.equal(opened.length, 0);
  assert.equal(changed.length, 1);

  // Expired on this device: no request at all.
  const quiet = mockApi();
  const local = makeFlow({ api: quiet.api, canStart: () => false });
  await local.flow.load();
  await local.flow.start();
  assert.equal(quiet.calls.startAttempt.length, 0);

  const closed = describeAttempt(pickPaymentAttempt(attemptBody({ status: 'Failed', statusReason: 'Expired', appointmentStatus: 'Cancelled' })));
  assert.equal(closed.title, PAYMENT_MESSAGES.holdExpired);
  assert.equal(closed.canRetry, false);
  const component = read('src/components/OnlineDepositPayment.js');
  assert.match(component, /failure\?\.holdExpired \|\| failure\?\.attemptLimit/);
});

test('17. the attempt limit is shown with the server message and offers booking again', async () => {
  const limit = { ok: false, conflict: true, title: 'This appointment has reached the limit of 10 payment attempts. Book the time again.' };
  const { api } = mockApi({ startAttempt: limit });
  const { flow, opened } = makeFlow({ api });
  await flow.load();
  await flow.start();
  assert.equal(flow.getState().failure.attemptLimit, true);
  assert.equal(flow.getState().failure.title, limit.title);
  assert.equal(opened.length, 0);
  assert.equal(describeRequestFailure({ ok: false, conflict: true, title: 'This appointment is already confirmed.' }).alreadyConfirmed, true);
  assert.equal(
    describeRequestFailure({ ok: false, conflict: true, title: 'Your previous payment attempt is still being processed. Try again in a moment.' }).previousStillOpen,
    true,
  );
});

test('18. RefundPending, manual check and returned payments are never shown as paid or as refunded early', () => {
  const manual = describeAttempt(
    pickPaymentAttempt(
      attemptBody({
        status: 'RefundPending',
        statusReason: 'LateAfterHold',
        recordLost: true,
        appointmentStatus: 'Cancelled',
        notice: 'Your test payment is waiting for a manual check. No refund has been confirmed yet.',
      }),
    ),
  );
  assert.equal(manual.state, 'manualCheck');
  assert.equal(manual.title, 'Your test payment is waiting for a manual check. No refund has been confirmed yet.');
  assert.doesNotMatch(`${manual.title} ${manual.detail || ''}`, /was refunded|was returned|reversed/i);
  assert.equal(manual.canVerify, false);
  assert.equal(manual.confirmed, false);

  const late = describeAttempt(
    pickPaymentAttempt(
      attemptBody({
        status: 'RefundPending',
        statusReason: 'LateAfterHold',
        appointmentStatus: 'Cancelled',
        notice: 'Your payment arrived after the reservation expired. The appointment was not confirmed. Your test payment is being returned.',
      }),
    ),
  );
  assert.equal(late.state, 'refundPending');
  assert.match(late.title, /being returned/);
  assert.equal(late.detail, 'No refund has been confirmed yet.');
  assert.equal(late.confirmed, false);

  const reversed = describeAttempt(
    pickPaymentAttempt(attemptBody({ status: 'Reversed', notice: 'The test payment was returned.', reversalLabel: 'Simulated reversal – no real refund' })),
  );
  assert.equal(reversed.state, 'reversed');
  assert.equal(reversed.detail, 'Simulated reversal – no real refund');
  assert.equal(describeAttempt(pickPaymentAttempt(attemptBody({ status: 'Refunded' }))).state, 'refunded');
  assert.equal(attemptDetailRows(pickPaymentAttempt(attemptBody({ status: 'RefundPending', recordLost: true }))).at(-1).value, 'Waiting for a manual check');
});

// ---- 19, 20: lifecycle and duplicates ------------------------------------------------------------

test('19. foreground events verify only after a checkout was opened, once, and never start a payment', async () => {
  const { api, calls } = mockApi({ verifyAttempt: ok({ status: 'Pending' }) });
  const { flow } = makeFlow({ api, browser: { type: 'opened' } });
  await flow.load();
  await flow.onAppActive();
  assert.equal(calls.verifyAttempt.length, 0);

  await flow.start();
  await Promise.all([flow.onAppActive(), flow.onAppActive(), flow.onAppActive()]);
  assert.equal(calls.verifyAttempt.length, 1);
  await flow.onAppActive();
  assert.equal(calls.verifyAttempt.length, 1);
  assert.equal(calls.startAttempt.length, 1);

  // Native: the app becomes active while the browser session is still resolving: ignored, then one verify.
  const browser = deferred();
  const native = mockApi({ verifyAttempt: ok({ status: 'Pending' }) });
  const session = makeFlow({ api: native.api, browser: () => browser.promise });
  await session.flow.load();
  const starting = session.flow.start();
  await new Promise((resolve) => setImmediate(resolve));
  await session.flow.onAppActive();
  assert.equal(native.calls.verifyAttempt.length, 0);
  browser.resolve({ type: 'dismiss' });
  await starting;
  await session.flow.onAppActive();
  assert.equal(native.calls.verifyAttempt.length, 1);
  assert.equal(native.calls.startAttempt.length, 1);
});

test('20. a double tap or a tap while the checkout is open sends one start request', async () => {
  const browser = deferred();
  const { api, calls } = mockApi();
  const { flow } = makeFlow({ api, browser: () => browser.promise });
  await flow.load();
  const first = flow.start();
  const second = flow.start();
  await new Promise((resolve) => setImmediate(resolve));
  await flow.start();
  await flow.resume();
  assert.equal(flow.select('OMT'), false);
  browser.resolve({ type: 'success' });
  await Promise.all([first, second]);
  assert.equal(calls.startAttempt.length, 1);
  assert.equal(calls.verifyAttempt.length, 1);
});

// ---- 21: existing booking when online payment is off ---------------------------------------------

test('21. with no online method the FR-063 isolated test deposit stays, and it is never offered otherwise', async () => {
  const pay = read('src/app/appointments/pay.js');
  assert.match(pay, /const legacyTestDeposit = onlineMethods\?\.available === false;/);
  assert.match(pay, /if \(!token \|\| submitting \|\| !booking \|\| !payment\.canPay\) return;\s*\n\s*if \(!legacyTestDeposit\) return;/);
  assert.match(pay, /\{booking && payment\.canPay && legacyTestDeposit \? \(/);
  const legacy = pay.slice(pay.indexOf('{booking && payment.canPay && legacyTestDeposit ? ('));
  assert.match(legacy.slice(0, legacy.indexOf('<OnlineDepositPayment')), /Confirm test deposit/);
  assert.match(pay, /isolatedTestSettle: true/);
  assert.match(pay, /<OnlineDepositPayment/);
  assert.match(pay, /onMethods=\{setOnlineMethods\}/);
  assert.match(pay, /canStart=\{payment\.canPay\}/);

  // The online flow stays idle; attempt history errors are not shown while it is off.
  const { api, calls } = mockApi({
    listMethods: { ok: true, methods: pickPaymentMethods(methodsBody([])) },
    currentAttempt: { ok: false, unavailable: true, title: 'Payments are temporarily unavailable.' },
  });
  const { flow } = makeFlow({ api });
  await flow.load();
  assert.equal(flow.getState().failure, null);
  assert.equal(calls.verifyAttempt.length, 0);

  // A server without the methods endpoint keeps the FR-063 behaviour.
  const old = mockApi({ listMethods: { ok: false, notFound: true } });
  const legacyFlow = makeFlow({ api: old.api });
  await legacyFlow.flow.load();
  assert.equal(legacyFlow.flow.getState().methods.available, false);
  assert.equal(legacyFlow.flow.getState().methodsFailure, null);

  // A methods error is shown with a retry, and no deposit form of either kind is offered.
  const down = mockApi({ listMethods: { ok: false, kind: 'danger', title: 'Server error' } });
  const failing = makeFlow({ api: down.api });
  await failing.flow.load();
  assert.equal(failing.flow.getState().methods, null);
  assert.equal(failing.flow.getState().methodsFailure.title, 'Server error');
});

test('21b. the appointment screen shows the current payment state read-only and a session end is handled', async () => {
  const detail = read('src/app/appointments/[appointmentId].js');
  assert.match(detail, /getCurrentPaymentAttempt\(session\.accessToken, appointmentId\)/);
  assert.match(detail, /describeAttempt\(paymentAttempt\)/);
  assert.match(detail, /paymentView\.state !== 'succeeded'/);
  assert.doesNotMatch(detail, /verifyPaymentAttempt|startPaymentAttempt/);

  const { api } = mockApi({ startAttempt: { ok: false, unauthorized: true } });
  const { flow, opened } = makeFlow({ api });
  await flow.load();
  await flow.start();
  assert.equal(flow.getState().unauthorized, true);
  assert.equal(opened.length, 0);
});

// ---- 22-28: method switching, cancelling an attempt, settled deposit (FR-069 completion) ------------

const pendingCard = () => ({ ok: true, attempt: pickPaymentAttempt(attemptBody({ method: 'Card' })) });

test('22. BR-059: while an attempt is open another enabled method can be chosen; the server supersedes it', async () => {
  const methods = pickPaymentMethods(methodsBody());
  const open = pickPaymentAttempt(attemptBody({ method: 'Card' }));
  assert.equal(canSwitchMethod(open, methods, 'Whish'), true);
  assert.equal(canSwitchMethod(open, methods, 'OMT'), true);
  // Not the same method (that is "Continue payment"), not a disabled one, not a closed attempt or hold.
  assert.equal(canSwitchMethod(open, methods, 'Card'), false);
  assert.equal(canSwitchMethod(open, pickPaymentMethods(methodsBody(['Card'])), 'Whish'), false);
  assert.equal(canSwitchMethod(open, methods, 'PayPal'), false);
  assert.equal(canSwitchMethod({ ...open, status: 'Failed' }, methods, 'Whish'), false);
  assert.equal(canSwitchMethod({ ...open, appointmentStatus: 'Cancelled' }, methods, 'Whish'), false);
  assert.equal(canSwitchMethod(open, pickPaymentMethods(methodsBody([])), 'Whish'), false);

  const { api, calls } = mockApi({
    currentAttempt: pendingCard(),
    verifyAttempt: [pendingCard(), ok({ paymentId: 'p-2', method: 'Whish', status: 'Succeeded', appointmentStatus: 'Booked' })],
    startAttempt: ok({ paymentId: 'p-2', method: 'Whish', checkoutPath: CHECKOUT }),
  });
  const { flow, opened, confirmed } = makeFlow({ api });
  await flow.load();
  await flow.switchMethod('Whish');
  // Only the new method is sent; the server closes the open Card checkout first (Superseded).
  assert.deepEqual(calls.startAttempt.map((call) => [call.method, call.rest.length]), [['Whish', 0]]);
  assert.equal(opened.length, 1);
  assert.equal(flow.getState().selectedMethod, 'Whish');
  // Confirmation still comes only from verifying the new attempt.
  assert.deepEqual(calls.verifyAttempt.map((call) => call.paymentId), ['p-1', 'p-2']);
  assert.equal(confirmed.length, 1);
  assert.equal(confirmed[0].paymentId, 'p-2');
});

test('22b. switching is refused without a request for the same method, a closed hold or while busy', async () => {
  const { api, calls } = mockApi({ currentAttempt: pendingCard(), verifyAttempt: pendingCard() });
  const { flow, opened } = makeFlow({ api });
  await flow.load();
  await flow.switchMethod('Card');
  await flow.switchMethod('PayPal');
  assert.equal(calls.startAttempt.length, 0);

  const closed = makeFlow({ api: mockApi({ currentAttempt: pendingCard(), verifyAttempt: pendingCard() }).api, canStart: () => false });
  await closed.flow.load();
  await closed.flow.switchMethod('Whish');
  assert.equal(closed.opened.length, 0);
  assert.equal(opened.length, 0);
});

test('23. switching when the open attempt was already paid keeps it, shows it confirmed and opens nothing', async () => {
  const { api, calls } = mockApi({
    currentAttempt: [pendingCard(), ok({ status: 'Succeeded', appointmentStatus: 'Booked' })],
    verifyAttempt: pendingCard(),
    startAttempt: { ok: false, conflict: true, title: 'This appointment is already confirmed.' },
  });
  const { flow, opened, confirmed } = makeFlow({ api });
  await flow.load();
  await flow.switchMethod('OMT');
  assert.equal(calls.startAttempt.length, 1);
  assert.equal(opened.length, 0);
  assert.equal(flow.getState().view.state, 'succeeded');
  assert.equal(flow.getState().failure, null);
  assert.equal(confirmed.length, 1);
  assert.equal(confirmed[0].status, 'Succeeded');
});

test('24. switching while the previous attempt is still processing says so and shows the open attempt', async () => {
  const { api } = mockApi({
    currentAttempt: pendingCard(),
    verifyAttempt: pendingCard(),
    startAttempt: { ok: false, conflict: true, title: 'Your previous payment attempt is still being processed. Try again in a moment.' },
  });
  const { flow, opened, confirmed } = makeFlow({ api });
  await flow.load();
  await flow.switchMethod('Whish');
  assert.equal(opened.length, 0);
  assert.equal(confirmed.length, 0);
  assert.equal(flow.getState().failure.previousStillOpen, true);
  assert.equal(flow.getState().attempt.status, 'Pending');
});

test('25. cancelling the open attempt asks the server, shows its result and never confirms on its own', async () => {
  const { api, calls } = mockApi({ currentAttempt: pendingCard(), verifyAttempt: pendingCard() });
  const { flow, confirmed } = makeFlow({ api });
  await flow.load();
  await flow.cancelAttempt();
  assert.deepEqual(calls.cancelAttempt.map((call) => [call.paymentId, call.rest.length]), [['p-1', 0]]);
  const state = flow.getState();
  assert.equal(state.view.state, 'failed');
  assert.equal(state.view.reason, 'cancelled');
  assert.equal(state.view.canRetry, true);
  assert.equal(confirmed.length, 0);
  // A closed attempt cannot be cancelled again.
  await flow.cancelAttempt();
  assert.equal(calls.cancelAttempt.length, 1);

  // Paid on the payment page just before cancelling: the server's Succeeded is what is shown.
  const paid = mockApi({
    currentAttempt: pendingCard(),
    verifyAttempt: pendingCard(),
    cancelAttempt: ok({ status: 'Succeeded', appointmentStatus: 'Booked' }),
  });
  const second = makeFlow({ api: paid.api });
  await second.flow.load();
  await second.flow.cancelAttempt();
  assert.equal(second.confirmed.length, 1);

  // Provider unreachable: the attempt stays open and the outage message is shown.
  const down = mockApi({
    currentAttempt: pendingCard(),
    verifyAttempt: pendingCard(),
    cancelAttempt: { ok: false, unavailable: true, retryAfterSeconds: 30 },
  });
  const third = makeFlow({ api: down.api });
  await third.flow.load();
  await third.flow.cancelAttempt();
  assert.equal(third.flow.getState().attempt.status, 'Pending');
  assert.equal(third.flow.getState().failure.title, PAYMENT_MESSAGES.providerUnavailable);
});

test('26. a settled deposit stays shown and other payments being returned are announced (BR-060)', () => {
  const settled = pickPaymentAttempt(attemptBody({ status: 'Succeeded', appointmentStatus: 'Booked', otherPaymentsBeingReturned: 1 }));
  assert.equal(describeAttempt(settled).confirmed, true);
  assert.equal(otherPaymentsNote(settled), 'Another test payment for this appointment could not be used and is being returned.');
  assert.match(otherPaymentsNote(pickPaymentAttempt(attemptBody({ OtherPaymentsBeingReturned: 2 }))), /^2 other test payments/);
  for (const value of [0, -1, 1.5, 'x', null, undefined]) {
    assert.equal(pickPaymentAttempt(attemptBody({ otherPaymentsBeingReturned: value })).otherPaymentsBeingReturned, 0);
    assert.equal(otherPaymentsNote(pickPaymentAttempt(attemptBody({ otherPaymentsBeingReturned: value }))), null);
  }
  assert.doesNotMatch(PAYMENT_MESSAGES.otherBeingReturned(1), /refunded|reversed/i);
});

test('27. every attempt state has a clear, non-misleading label', () => {
  const view = (overrides) => describeAttempt(pickPaymentAttempt(attemptBody(overrides)));
  assert.equal(view({}).state, 'pending');
  assert.equal(view({ status: 'Succeeded', appointmentStatus: 'Booked' }).title, PAYMENT_MESSAGES.confirmedBooked);
  assert.equal(view({ status: 'Failed', statusReason: 'Declined' }).title, PAYMENT_MESSAGES.declined);
  assert.equal(view({ status: 'Failed', statusReason: 'Abandoned' }).title, PAYMENT_MESSAGES.cancelled);
  assert.equal(view({ status: 'Failed', statusReason: 'Superseded' }).title, PAYMENT_MESSAGES.superseded);
  assert.equal(view({ status: 'Failed', statusReason: 'Expired', appointmentStatus: 'Cancelled' }).title, PAYMENT_MESSAGES.holdExpired);
  assert.equal(view({ status: 'Failed', statusReason: 'ProviderRecordLost' }).title, PAYMENT_MESSAGES.checkoutLost);
  assert.equal(view({ status: 'RefundPending', statusReason: 'LateAfterHold', appointmentStatus: 'Cancelled' }).state, 'refundPending');
  assert.equal(view({ status: 'RefundPending', recordLost: true }).state, 'manualCheck');
  // Nothing but a verified Succeeded is ever confirmed.
  for (const status of ['Pending', 'Failed', 'RefundPending', 'Reversed', 'Refunded', 'Other']) {
    assert.equal(view({ status, appointmentStatus: 'Booked' }).confirmed, false, status);
  }
});

test('28. the screens wire switching, cancelling and the returned-payment note safely', () => {
  const component = read('src/components/OnlineDepositPayment.js');
  assert.match(component, /canSwitchMethod\(attempt, methods, option\.method\)/);
  assert.match(component, /flow\.switchMethod\(switchSelected\.method\)/);
  // Cancelling always asks first.
  assert.match(component, /if \(await confirmCancelAttempt\(\)\) flow\.cancelAttempt\(\)/);
  assert.match(component, /otherPaymentsNote\(attempt\)/);
  assert.doesNotMatch(component, /TextInput|cardNumber|cvv|expiry date|wallet pin/i);

  const api = read('src/api/payments.js');
  const cancel = api.slice(api.indexOf('export async function cancelPaymentAttempt'));
  assert.match(cancel.slice(0, cancel.indexOf('}\n')), /method: 'POST',\s+token,\s+retry: false,/);
  assert.doesNotMatch(cancel.slice(0, cancel.indexOf('}\n')), /body:/);

  const detail = read('src/app/appointments/[appointmentId].js');
  assert.match(detail, /otherPaymentsNote\(paymentAttempt\)/);
});
