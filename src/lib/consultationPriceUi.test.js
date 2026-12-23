const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  CONSULTATION_CURRENCIES,
  PRICING_NOTES,
  buildClearPayload,
  buildPricePayload,
  depositOf,
  describeDepositPreview,
  describePricingStatus,
  formatMoney,
  parsePriceText,
  pickPricing,
  priceInputText,
  validatePriceForm,
} = require('./consultationPriceUi');

const root = path.join(__dirname, '..', '..');
const read = (file) => fs.readFileSync(path.join(root, file), 'utf8');

// FR-067 Dietitian Pricing — the rules below match ConsultationPriceRules on the server.

test('supported currencies are exactly USD (2 decimals, max 1,000) and LBP (whole, max 100,000,000)', () => {
  assert.deepEqual(
    CONSULTATION_CURRENCIES.map(({ code, max, decimals }) => ({ code, max, decimals })),
    [
      { code: 'USD', max: 1000, decimals: 2 },
      { code: 'LBP', max: 100000000, decimals: 0 },
    ],
  );
});

test('valid prices parse, including thousands separators and boundaries', () => {
  assert.deepEqual(parsePriceText('100', 'USD'), { ok: true, amount: 100 });
  assert.deepEqual(parsePriceText(' 49.99 ', 'USD'), { ok: true, amount: 49.99 });
  assert.deepEqual(parsePriceText('0.01', 'USD'), { ok: true, amount: 0.01 });
  assert.deepEqual(parsePriceText('1000', 'USD'), { ok: true, amount: 1000 });
  assert.deepEqual(parsePriceText('1,000.00', 'USD'), { ok: true, amount: 1000 });
  assert.deepEqual(parsePriceText('100,000', 'LBP'), { ok: true, amount: 100000 });
  assert.deepEqual(parsePriceText('100000000', 'LBP'), { ok: true, amount: 100000000 });
  assert.deepEqual(parsePriceText('1500000.00', 'LBP'), { ok: true, amount: 1500000 });
});

test('validation messages: empty, invalid, zero, negative, maximums, decimals, currency', () => {
  const error = (text, currency) => validatePriceForm({ text, currency });
  assert.deepEqual(error('', 'USD'), { consultationPrice: 'Enter a price.' });
  assert.deepEqual(error('   ', 'LBP'), { consultationPrice: 'Enter a price.' });
  assert.deepEqual(error('abc', 'USD'), { consultationPrice: 'Enter a number, for example 50 or 49.99.' });
  assert.deepEqual(error('12a', 'LBP'), { consultationPrice: 'Enter a whole number, for example 1500000.' });
  assert.deepEqual(error('0', 'USD'), { consultationPrice: 'The price must be greater than zero.' });
  assert.deepEqual(error('0.00', 'LBP'), { consultationPrice: 'The price must be greater than zero.' });
  assert.deepEqual(error('-5', 'USD'), { consultationPrice: 'The price must be greater than zero.' });
  assert.deepEqual(error('1000.01', 'USD'), { consultationPrice: 'The price cannot be more than 1,000 USD.' });
  assert.deepEqual(error('100000001', 'LBP'), { consultationPrice: 'The price cannot be more than 100,000,000 LBP.' });
  assert.deepEqual(error('10.555', 'USD'), { consultationPrice: 'USD prices can have at most 2 decimal places.' });
  assert.deepEqual(error('1500.5', 'LBP'), { consultationPrice: 'LBP prices must be whole numbers.' });
  assert.deepEqual(error('50', 'EUR'), { consultationCurrency: 'Currency must be USD or LBP.' });
  assert.deepEqual(error('50', ''), { consultationCurrency: 'Currency must be USD or LBP.' });
  assert.deepEqual(error('50', 'usd'), {});
});

test('the 50% deposit preview matches the examples and booking rounding', () => {
  assert.equal(describeDepositPreview({ text: '100', currency: 'USD' }).depositLabel, '50.00 USD');
  assert.equal(describeDepositPreview({ text: '80', currency: 'USD' }).depositLabel, '40.00 USD');
  assert.equal(describeDepositPreview({ text: '100000', currency: 'LBP' }).depositLabel, '50,000 LBP');
  assert.equal(
    describeDepositPreview({ text: '100', currency: 'USD' }).line,
    'Deposit: 50.00 USD (50% of 100.00 USD)',
  );
  assert.equal(
    describeDepositPreview({ text: '100000', currency: 'LBP' }).line,
    'Deposit: 50,000 LBP (50% of 100,000 LBP)',
  );
  // Same as AppointmentBookingService.DepositOf: 55 → 27.50, half a cent rounds away from zero.
  assert.equal(depositOf(55), 27.5);
  assert.equal(depositOf(0.01), 0.01);
  assert.equal(depositOf(80.25), 40.13);
  assert.equal(formatMoney(depositOf(100001), 'LBP'), '50,000.50 LBP');
  // No preview for an invalid amount, and never a converted currency.
  assert.equal(describeDepositPreview({ text: '0', currency: 'USD' }), null);
  assert.equal(describeDepositPreview({ text: '1500.5', currency: 'LBP' }), null);
  assert.match(describeDepositPreview({ text: '100', currency: 'LBP' }).line, /LBP/);
  assert.doesNotMatch(describeDepositPreview({ text: '100', currency: 'LBP' }).line, /USD/);
});

test('save sends the amount and currency; clear sends both null; invalid input sends nothing', () => {
  assert.deepEqual(buildPricePayload({ text: '49.99', currency: 'usd' }), {
    consultationPrice: 49.99,
    consultationCurrency: 'USD',
  });
  assert.deepEqual(buildPricePayload({ text: '2,500,000', currency: 'LBP' }), {
    consultationPrice: 2500000,
    consultationCurrency: 'LBP',
  });
  assert.equal(buildPricePayload({ text: '0', currency: 'USD' }), null);
  assert.deepEqual(buildClearPayload(), { consultationPrice: null, consultationCurrency: null });
  // No dietitian id is ever part of the request.
  assert.ok(!Object.keys(buildPricePayload({ text: '1', currency: 'USD' })).some((key) => /dietitian/i.test(key)));
});

test('server responses: set price, no price, pending and verified status lines', () => {
  const verified = pickPricing({
    consultationPrice: 55,
    consultationCurrency: 'USD',
    hasPrice: true,
    requiredDepositAmount: 27.5,
    verificationStatus: 'Verified',
    visibleToUsers: true,
  });
  assert.equal(verified.priceLabel, '55.00 USD');
  assert.equal(verified.depositLabel, '27.50 USD');
  assert.equal(priceInputText(verified), '55');
  assert.deepEqual(describePricingStatus(verified), { kind: 'success', title: 'Users see 55.00 USD on your profile.' });

  const pending = pickPricing({
    consultationPrice: 1500000,
    consultationCurrency: 'LBP',
    hasPrice: true,
    requiredDepositAmount: 750000,
    verificationStatus: 'Pending',
    visibleToUsers: false,
  });
  assert.equal(pending.priceLabel, '1,500,000 LBP');
  assert.equal(priceInputText(pending), '1500000');
  assert.equal(describePricingStatus(pending).kind, 'warning');
  assert.match(describePricingStatus(pending).title, /once your profile is verified/);

  const none = pickPricing({ consultationPrice: null, consultationCurrency: null, hasPrice: false, verificationStatus: 'Verified' });
  assert.equal(none.hasPrice, false);
  assert.equal(none.priceLabel, null);
  assert.equal(priceInputText(none), '');
  assert.match(describePricingStatus(none).title, /Users cannot book with you until you add one/);
});

test('the screen explains both consultation types, the 50% deposit, new bookings only, and clearing', () => {
  const notes = PRICING_NOTES.join(' ');
  assert.match(notes, /both online and in-person/);
  assert.match(notes, /50% deposit/);
  assert.match(notes, /new bookings only/);
  assert.match(notes, /Existing appointments keep the price and deposit/);
  assert.match(notes, /Clearing the price stops new bookings/);
});

test('screen wiring: load, save/update, clear with confirmation, both currencies', () => {
  const screen = read('src/app/consultation-price/index.js');
  assert.match(screen, /getConsultationPrice\(session\.accessToken\)/);
  assert.match(screen, /saveConsultationPrice\(token, payload\)/);
  assert.match(screen, /validatePriceForm\(\{ text, currency \}\)/);
  assert.match(screen, /buildPricePayload\(\{ text, currency \}\)/);
  assert.match(screen, /buildClearPayload\(\)/);
  assert.match(screen, /'Update price' : 'Save price'/);
  assert.match(screen, /title="Clear price"/);
  assert.match(screen, /Yes, clear price/);
  assert.match(screen, /CONSULTATION_CURRENCIES\.map/);
  assert.match(screen, /describeDepositPreview/);
  assert.match(screen, /PRICING_NOTES\.map/);
});

test('API client uses the own-price endpoint and never sends a dietitian id', () => {
  const api = read('src/api/consultationPrice.js');
  assert.match(api, /'\/api\/account\/consultation-price'/);
  assert.match(api, /method: 'PUT'/);
  assert.doesNotMatch(api, /dietitianId/);
});

test('navigation: dietitian Home and dietitian Profile only, not the regular-user menu', () => {
  const home = read('src/app/home.js');
  const profile = read('src/app/profile/index.js');
  const menu = read('src/lib/homeToday.js');
  // 2026-12-23: the dietitian Home moved to components/DietitianHome.js; Home hands dietitians to it.
  const dietitianHome = read('src/components/DietitianHome.js');
  assert.match(home, /return <DietitianHome /);
  assert.match(dietitianHome, /href: '\/consultation-price'/);
  assert.match(dietitianHome, /router\.push\(action\.href\)/);
  assert.match(profile, /title="Consultation price"[\s\S]*?router\.push\('\/consultation-price'\)/);
  assert.doesNotMatch(menu, /consultation-price/);
  // Both links sit inside the dietitian-only parts of the screens.
  const workspace = profile.slice(profile.indexOf('title="Dietitian tools"'), profile.indexOf('title="Appointment reminders"'));
  assert.match(workspace, /\/consultation-price/);
});

test('browse shows the single consultation price, not "From"', () => {
  const list = read('src/app/dietitians/index.js');
  assert.match(list, /Consultation \{item\.priceLabel\}/);
  assert.doesNotMatch(list, /From \{item\.priceLabel\}/);
});
