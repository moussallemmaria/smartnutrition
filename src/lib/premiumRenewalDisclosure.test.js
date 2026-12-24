// FR-083 (proposed) M6 purchase disclosures and M5 in-app renewal reminder. Pure helpers plus source checks.
// No network, payment or AI call.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./premiumSubscriptionUi');

const appDir = path.join(__dirname, '..', 'app');
const read = (file) => fs.readFileSync(path.join(appDir, file), 'utf8');
const overview = (overrides = {}) =>
  ui.pickOverview({
    status: 'Premium',
    endDate: '2027-01-22',
    renewalCancelled: false,
    canRenew: true,
    price: 25,
    currency: 'USD',
    periods: [],
    ...overrides,
  });

test('M6: the Premium screen terms state price, manual renewal, cancellation and refund policy', () => {
  const lines = ui.purchaseDisclosures(ui.pickOverview({ status: 'Free', price: 25, currency: 'USD' }));
  assert.deepEqual(lines, [
    'Premium costs USD 25 per month.',
    'Renewal is manual. You are never charged automatically.',
    'You can cancel renewal at any time and keep Premium until your paid period ends.',
    'Cancelling does not issue a refund automatically. Any refund follows the applicable payment policy.',
  ]);
  // Without an overview the server's price is unknown: the fixed D2 price is shown.
  assert.equal(ui.purchaseDisclosures(null)[0], 'Premium costs USD 25 per month.');
  assert.equal(ui.purchaseDisclosures({ price: 25.5, currency: 'USD' })[0], 'Premium costs USD 25.50 per month.');
  // No refund guarantee and no automatic charge are implied.
  const all = lines.join(' ');
  assert.doesNotMatch(all, /will be refunded|full refund|money back|charged automatically each|auto-renew/i);
});

test('M6: the terms are shown with the payment buttons, before checkout, for upgrade and renewal', () => {
  const screen = read('profile/subscription.js');
  const block = screen.slice(screen.indexOf('{wantsPayment ? ('), screen.indexOf('{pending.current ?'));
  const terms = block.indexOf('purchaseDisclosures(state.overview)');
  assert.ok(terms > 0, 'terms inside the payment block');
  assert.ok(terms < block.indexOf('title="Upgrade to Premium"'));
  assert.ok(terms < block.indexOf('title="Renew Premium"'));
  assert.match(screen, /const wantsPayment = view\.kind === 'ready' && \(view\.actions\.includes\('upgrade'\) \|\| view\.actions\.includes\('renew'\)\);/);
});

test('M5: the reminder appears only while the server says renewal is open', () => {
  const reminder = ui.describeRenewalReminder(overview());
  assert.deepEqual(reminder, {
    title: 'Renew Premium',
    body: "Your Premium ends on 22 Jan 2027. Renewal is manual, so you won't be charged automatically.",
    actionLabel: 'Renew',
    href: '/profile/subscription',
  });
  assert.doesNotMatch(reminder.body, /will be charged|auto(matic)? renew(al)? (is )?on/i);
});

test('M5: no reminder outside the window, after renewal, after cancelling renewal, when expired, or for Free', () => {
  // Active but the server has not opened renewal (more than 7 days left, or already renewed: end moved on).
  assert.equal(ui.describeRenewalReminder(overview({ canRenew: false })), null);
  assert.equal(ui.describeRenewalReminder(overview({ canRenew: false, endDate: '2027-02-22' })), null);
  // The user cancelled renewal: Premium stays until the end, no reminder (renewal stays possible on the screen).
  assert.equal(ui.describeRenewalReminder(overview({ renewalCancelled: true })), null);
  // Expired or Free: the server reports a non-Premium status.
  assert.equal(ui.describeRenewalReminder(overview({ status: 'Free', canRenew: false })), null);
  assert.equal(ui.describeRenewalReminder(overview({ status: 'Free', canRenew: true })), null);
  // No data (request failed) or no end date.
  assert.equal(ui.describeRenewalReminder(null), null);
  assert.equal(ui.describeRenewalReminder(overview({ endDate: null })), null);
});

test('M5: Home shows the reminder from the server overview and opens the existing Premium screen', () => {
  const home = read('home.js');
  assert.match(home, /getPremiumOverview\(session\.accessToken\)\.catch\(\(\) => null\)/);
  assert.match(home, /premium: premiumResult\?\.ok \? premiumResult\.value : null,/);
  assert.match(home, /const premiumRenewal = describeRenewalReminder\(state\.premium\);/);
  assert.match(home, /onAction=\{\(\) => router\.push\(premiumRenewal\.href\)\}/);
  // The reminder failing to load never signs the user out or blocks Home.
  const start = home.indexOf('readinessResult.unauthorized');
  const unauthorized = home.slice(start, home.indexOf("router.replace('/sign-in?expired=1');", start));
  assert.ok(start > 0 && unauthorized.includes('reviewResult.unauthorized'));
  assert.doesNotMatch(unauthorized, /premiumResult/);
  // No date rule of its own: the reminder uses only the server's canRenew.
  const helper = fs.readFileSync(path.join(__dirname, 'premiumSubscriptionUi.js'), 'utf8');
  const fn = helper.slice(helper.indexOf('function describeRenewalReminder'), helper.indexOf('/** What a backend check'));
  assert.doesNotMatch(fn, /Date\.now|new Date|getTime|RenewalWindowDays|7 \*/);
  assert.doesNotMatch(home, /startPremiumCheckout|confirmPremiumCheckout/);
});
