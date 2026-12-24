// FR-083 (proposed) Phase 1: the regular user's Premium screen. Pure helpers plus source checks of the API client
// and screen. No network, payment or AI call.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./premiumSubscriptionUi');

const repoRoot = path.resolve(__dirname, '../..');
const read = (file) => fs.readFileSync(path.join(repoRoot, file), 'utf8');

const overview = (overrides = {}) =>
  ui.pickOverview({
    status: 'Free',
    endDate: null,
    renewalCancelled: false,
    canRenew: false,
    price: 25.0,
    currency: 'USD',
    periods: [],
    ...overrides,
  });

const ready = (overrides) => ui.describeScreen({ loading: false, error: null, overview: overview(overrides) });

// ------------------------------------------------------------------ states

test('loading shows the loading state until the overview arrives', () => {
  assert.equal(ui.describeScreen({ loading: true, error: null, overview: null }).kind, 'loading');
});

test('a failed load shows an error, and 503 shows the unavailable message', () => {
  const failed = ui.describeScreen({ loading: false, error: { title: 'Your plan details could not be loaded.' }, overview: null });
  assert.equal(failed.kind, 'error');
  assert.match(failed.title, /could not be loaded/);
  const unavailable = ui.describeScreen({ loading: false, error: { unavailable: true }, overview: null });
  assert.equal(unavailable.title, ui.PREMIUM_MESSAGES.unavailable);
});

test('a free user with no history sees Free, the USD 25 price, upgrade, and an empty history', () => {
  const view = ready();
  assert.equal(view.kind, 'ready');
  assert.equal(view.planLabel, 'Free');
  assert.equal(view.statusLabel, 'Not subscribed');
  assert.equal(view.priceLabel, 'USD 25.00 / month');
  assert.deepEqual(view.actions, ['upgrade']);
  assert.equal(view.history.length, 0);
  assert.equal(view.historyEmpty, ui.PREMIUM_MESSAGES.historyEmpty);
  assert.equal(view.endDate, null);
  assert.equal(view.expired, false);
});

test('an active premium user outside the renewal window can cancel renewal but not renew', () => {
  const view = ready({
    status: 'Premium',
    endDate: '2027-01-22',
    periods: [{ startDate: '2026-12-23', endDate: '2027-01-22', source: 'Paid', hasPayment: true }],
  });
  assert.equal(view.planLabel, 'Premium');
  assert.equal(view.statusLabel, 'Active');
  assert.equal(view.startDate, '23 Dec 2026');
  assert.equal(view.endDate, '22 Jan 2027');
  assert.equal(view.canRenew, false);
  assert.deepEqual(view.actions, ['cancel']);
  assert.ok(view.notes.some((note) => /last 7 days/.test(note)));
});

test('inside the renewal window renew is offered; after cancelling, undo replaces cancel', () => {
  const open = ready({
    status: 'Premium',
    endDate: '2027-01-22',
    canRenew: true,
    periods: [{ startDate: '2026-12-23', endDate: '2027-01-22', source: 'Paid' }],
  });
  assert.deepEqual(open.actions, ['renew', 'cancel']);

  const cancelled = ready({
    status: 'Premium',
    endDate: '2027-01-22',
    canRenew: true,
    renewalCancelled: true,
    periods: [{ startDate: '2026-12-23', endDate: '2027-01-22', source: 'Paid' }],
  });
  assert.deepEqual(cancelled.actions, ['renew', 'undo']);
  assert.equal(cancelled.statusLabel, 'Active, renewal cancelled');
  assert.equal(cancelled.renewalCancelled, true);
  assert.ok(cancelled.notes.some((note) => /will not renew/.test(note)));
});

test('after an early renewal the current period is the latest one ending on the end date', () => {
  const view = ready({
    status: 'Premium',
    endDate: '2027-02-22',
    periods: [
      { startDate: '2026-12-23', endDate: '2027-01-22', source: 'Paid' },
      { startDate: '2027-01-23', endDate: '2027-02-22', source: 'Paid' },
    ],
  });
  assert.equal(view.startDate, '23 Jan 2027');
  assert.equal(view.history[0].range, '23 Jan 2027 – 22 Feb 2027');
});

test('an expired user sees Expired, the end date of the last period, and can upgrade again', () => {
  const view = ready({ periods: [{ startDate: '2026-10-01', endDate: '2026-10-31', source: 'Paid' }] });
  assert.equal(view.planLabel, 'Free');
  assert.equal(view.statusLabel, 'Expired');
  assert.equal(view.expired, true);
  assert.deepEqual(view.actions, ['upgrade']);
  assert.ok(view.notes.some((note) => /ended on 31 Oct 2026/.test(note)));
});

test('history distinguishes Paid and Granted periods, newest first', () => {
  const view = ready({
    status: 'Premium',
    endDate: '2027-01-22',
    periods: [
      { startDate: '2026-11-01', endDate: '2026-11-30', source: 'Paid' },
      { startDate: '2026-12-23', endDate: '2027-01-22', source: 'Granted' },
    ],
  });
  assert.deepEqual(view.history.map((row) => row.sourceLabel), ['Granted by SmartNutrition', 'Paid']);
  assert.deepEqual(view.history.map((row) => row.source), ['Granted', 'Paid']);
});

// ------------------------------------------------------------------ server contract and payment safety

test('the overview keeps only plan fields; malformed periods are dropped and the price falls back to USD 25', () => {
  const picked = ui.pickOverview({
    status: 'Premium',
    endDate: '2027-01-22',
    price: 'x',
    periods: [{ startDate: 'bad', endDate: '2027-01-22' }, { startDate: '2026-12-23', endDate: '2027-01-22', source: 'Other', paymentId: 'p' }],
  });
  assert.equal(picked.price, 25);
  assert.equal(picked.currency, 'USD');
  assert.deepEqual(picked.periods, [{ startDate: '2026-12-23', endDate: '2027-01-22', source: 'Paid' }]);
  assert.equal(ui.pickOverview(null), null);
});

test('only the server payment status confirms premium', () => {
  assert.equal(ui.describeConfirmation({ paymentStatus: 'Succeeded' }).title, ui.PREMIUM_MESSAGES.confirmed);
  assert.equal(ui.describeConfirmation({ paymentStatus: 'Pending' }).done, false);
  assert.equal(ui.describeConfirmation({ paymentStatus: 'Failed' }).kind, 'error');
  assert.equal(ui.describeConfirmation({ paymentStatus: 'RefundPending' }).title, ui.PREMIUM_MESSAGES.refunded);
  assert.equal(ui.describeConfirmation({ paymentStatus: 'Reversed' }).kind, 'warning');
  assert.equal(ui.describeConfirmation(undefined).done, false);
  assert.equal(ui.pickConfirmation({ paymentStatus: 'Pending', subscriptionStatus: 'Active' }).isPremium, true);
  assert.equal(ui.pickConfirmation({}).paymentStatus, 'Pending');
});

test('server codes map to plain messages, with a generic fallback', () => {
  assert.match(ui.describeActionFailure({ code: 'checkout_already_open' }), /already open/);
  assert.match(ui.describeActionFailure({ code: 'renewal_window_not_open' }), /last 7 days/);
  assert.match(ui.describeActionFailure({ code: 'account_suspended' }), /suspended/);
  assert.match(ui.describeActionFailure({ code: 'deletion_pending' }), /deletion/);
  assert.equal(ui.describeActionFailure({ unavailable: true }), ui.PREMIUM_MESSAGES.unavailable);
  assert.equal(ui.describeActionFailure({ code: 'something_new', title: 'Server said no' }), 'Server said no');
});

test('a checkout needs a payment id and a checkout path; nothing else is kept', () => {
  assert.equal(ui.pickCheckout({ paymentId: 'p' }), null);
  assert.deepEqual(
    ui.pickCheckout({ paymentId: 'p', checkoutPath: '/x', amount: 25, currency: 'USD', subscriptionId: 's', isRenewal: true }),
    { paymentId: 'p', checkoutPath: '/x', isRenewal: true },
  );
});

test('the API client uses only the FR-083 routes, sends only the method, and never retries payment actions', () => {
  const source = read('src/api/premiumSubscription.js')
    .split(/\r?\n/)
    .filter((line) => !line.trim().startsWith('//'))
    .join('\n');
  const routes = [...source.matchAll(/`\$\{BASE\}([^`]*)`/g)].map((match) => match[1]);
  assert.deepEqual(routes, ['/premium', "/${renew ? 'renew' : 'checkout'}", '/checkout/${encodeURIComponent(paymentId)}/confirm', '/cancel', '/undo-cancel']);
  assert.match(source, /const BASE = '\/api\/account\/subscription';/);
  assert.match(source, /body: \{ method \}/);
  assert.equal((source.match(/method: 'POST'/g) || []).length, 4);
  assert.equal((source.match(/retry: false/g) || []).length, 4);
  assert.doesNotMatch(source, /userId|amount|currency|cardNumber/i);
});

test('the screen never shows payment ids or checkout links and verifies with the backend after checkout', () => {
  const screen = read('src/app/profile/subscription.js');
  assert.doesNotMatch(screen, /<Text[^>]*>\s*\{[^}]*(paymentId|checkoutPath|providerReference)/);
  assert.match(screen, /confirmPremiumCheckout\(session\.accessToken, paymentId\)/);
  assert.match(screen, /openCheckoutUrl\(url/);
  assert.match(screen, /checkoutUrl\(API_BASE_URL, result\.value\.checkoutPath\)/);
  assert.doesNotMatch(screen, /admin/i);
});

test('the profile plan card links to the Premium screen instead of saying it cannot be bought', () => {
  const profile = read('src/app/profile/index.js');
  assert.match(profile, /router\.push\('\/profile\/subscription'\)/);
  assert.doesNotMatch(profile, /Premium can't be bought in the app yet/);
});

// FR-083 device check follow-up: the Premium screen never shows the appointment-deposit "unavailable" wording.
test('the Premium screen uses Premium wording when no payment method is available', () => {
  const deposit = "Online payment isn't available in this version of SmartNutrition.";
  assert.equal(ui.paymentMethodsNote({ available: false, message: deposit, methods: [] }), "Buying Premium isn't available right now. Try again later.");
  assert.equal(ui.paymentMethodsNote(null), ui.PREMIUM_MESSAGES.paymentsUnavailable);
  assert.equal(ui.paymentMethodsNote({ available: true, methods: [] }), ui.PREMIUM_MESSAGES.paymentsUnavailable);
  assert.equal(ui.paymentMethodsNote({ available: true, methods: [{ method: 'Card' }] }), null);
  const screen = fs.readFileSync(path.join(__dirname, '..', 'app', 'profile', 'subscription.js'), 'utf8');
  assert.match(screen, /\{paymentMethodsNote\(methods\)\}/);
  assert.doesNotMatch(screen, /methods\?\.message/);
  assert.doesNotMatch(screen, /in this version of SmartNutrition/);
});

test('Card, Whish and OMT are selectable for both upgrade and renewal, and activation stays server-confirmed', () => {
  const screen = fs.readFileSync(path.join(__dirname, '..', 'app', 'profile', 'subscription.js'), 'utf8');
  // One method list serves both actions; every listed method is a selectable radio.
  assert.match(screen, /methods\.methods\.map\(\(item\) => \([\s\S]*?accessibilityRole="radio"[\s\S]*?onPress=\{\(\) => setMethod\(item\.method\)\}/);
  assert.match(screen, /title="Upgrade to Premium" onPress=\{\(\) => startCheckout\(false\)\}[^\n]*disabled=\{!canPay\}/);
  assert.match(screen, /title="Renew Premium" onPress=\{\(\) => startCheckout\(true\)\}[^\n]*disabled=\{!canPay\}/);
  assert.match(screen, /startPremiumCheckout\(session\.accessToken, method, \{ renew \}\)/);
  // A closed browser only triggers the backend check; the app never marks Premium itself.
  assert.match(screen, /only the backend's check decides\.\s*await check\(\);/);
});

test('FR-083: checkout user_not_found asks for profile setup with a Set up profile button', () => {
  const failure = { ok: false, code: 'user_not_found' };
  assert.equal(ui.describeActionFailure(failure), 'Finish setting up your profile before buying Premium.');
  assert.doesNotMatch(ui.describeActionFailure(failure), /Sign in again/);
  assert.deepEqual(ui.profileSetupAction(failure), { title: 'Set up profile', route: '/profile/edit?returnTo=premium' });
  for (const other of [{ ok: false, code: 'checkout_already_open' }, { ok: false, code: null }, { unavailable: true }, null]) {
    assert.equal(ui.profileSetupAction(other), null);
  }
  const screen = read('src/app/profile/subscription.js');
  assert.match(screen, /title: describeActionFailure\(result\), action: profileSetupAction\(result\)/);
  assert.match(screen, /message\?\.action \? \(\s*<PrimaryButton title=\{message\.action\.title\} onPress=\{\(\) => router\.replace\(message\.action\.route\)\}/);
  // Activation is still only what the server reports after checking the payment.
  assert.doesNotMatch(screen, /isPremium\s*=\s*true|setPremium\(true\)/);
});
