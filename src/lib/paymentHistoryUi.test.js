// FR-070 payment history, details and receipts: pure helpers plus source checks of the API client and screens.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./paymentHistoryUi');

const repoRoot = path.resolve(__dirname, '../..');
const read = (file) => fs.readFileSync(path.join(repoRoot, file), 'utf8');

const PAY = '11111111-2222-4333-8444-555555555555';
const APPT = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee';

const item = (overrides = {}) => ({
  paymentId: PAY,
  amount: 27.5,
  currency: 'USD',
  method: 'Card',
  purpose: 'AppointmentDeposit',
  purposeLabel: 'Appointment deposit (50%)',
  status: 'Succeeded',
  statusReason: null,
  statusLabel: 'Paid',
  statusTone: 'success',
  createdAt: '2026-12-14T20:17:55Z',
  verifiedAt: '2026-12-14T20:18:39Z',
  isTest: true,
  receiptAvailable: true,
  reference: 'sim-abc123',
  appointment: {
    appointmentId: APPT,
    startsAt: '2026-12-25T07:30:00Z',
    endsAt: '2026-12-25T08:30:00Z',
    mode: 'Online',
    status: 'Booked',
    dietitianName: 'Dr Lina',
    clientName: null,
    consultationPrice: 55,
    consultationCurrency: 'USD',
    requiredDepositAmount: 27.5,
  },
  ...overrides,
});

const receipt = (overrides = {}) => ({
  receiptNumber: 'SN-111111112222',
  paymentId: PAY,
  title: 'Payment confirmation',
  paidBy: 'Sara',
  amount: 27.5,
  currency: 'USD',
  method: 'Whish',
  purposeLabel: 'Appointment deposit (50%)',
  status: 'Succeeded',
  paidAt: '2026-12-14T20:26:24Z',
  reference: 'sim-xyz',
  isTest: true,
  testNotice: 'Test payment – no money moved.',
  appointment: item().appointment,
  remainingAmount: 27.5,
  ...overrides,
});

test('history 1. only known fields are copied; unexpected or sensitive fields never reach the screen', () => {
  const page = ui.pickHistoryPage({
    viewerRole: 'User',
    items: [
      { ...item(), cardNumber: '4242424242424242', cvv: '123', email: 'x@y.z', walletPin: '1234' },
      { paymentId: 'not-a-guid', amount: 1, currency: 'USD', status: 'Pending' },
      { paymentId: PAY, amount: 'NaN', currency: 'USD', status: 'Pending' },
    ],
    offset: 0,
    limit: 20,
    hasMore: false,
    token: 'secret',
  });
  assert.equal(page.items.length, 1);
  const text = JSON.stringify(page);
  assert.doesNotMatch(text, /4242|cvv|walletPin|x@y\.z|secret|"email"/i);
  assert.deepEqual(Object.keys(page).sort(), ['hasMore', 'items', 'limit', 'offset', 'viewerRole']);
  assert.equal(ui.pickHistoryPage(null), null);
  assert.equal(ui.pickHistoryPage({ items: 'x' }), null);
});

test('history 2. a receipt is offered only for a Succeeded payment, whatever the server flag says', () => {
  assert.equal(ui.pickPaymentItem(item()).receiptAvailable, true);
  for (const status of ['Pending', 'Failed', 'RefundPending', 'Reversed', 'Refunded']) {
    assert.equal(ui.pickPaymentItem(item({ status, receiptAvailable: true })).receiptAvailable, false, status);
  }
  assert.equal(ui.pickPaymentItem(item({ statusTone: 'weird' })).statusTone, 'pending');
  assert.equal(ui.pickPaymentItem(item({ statusLabel: '' })).statusLabel, 'Succeeded');
});

test('history 3. loading, error, empty and ready states', () => {
  assert.deepEqual(ui.describeHistoryState({ loading: true, page: null }), { kind: 'loading' });
  assert.equal(ui.describeHistoryState({ error: { title: 'Offline' } }).title, 'Offline');
  assert.equal(ui.describeHistoryState({ error: {} }).title, ui.PAYMENT_HISTORY_MESSAGES.loadFailed);
  assert.equal(
    ui.describeHistoryState({ page: { viewerRole: 'User', items: [] } }).title,
    ui.PAYMENT_HISTORY_MESSAGES.empty,
  );
  assert.equal(
    ui.describeHistoryState({ page: { viewerRole: 'Dietitian', items: [] } }).title,
    ui.PAYMENT_HISTORY_MESSAGES.emptyProfessional,
  );
  const ready = ui.describeHistoryState({
    page: {
      viewerRole: 'User',
      hasMore: true,
      items: [
        ui.pickPaymentItem(item({ paymentId: 'bbbbbbbb-2222-4333-8444-555555555555', status: 'Failed', statusReason: 'Declined', statusLabel: 'Declined', statusTone: 'failed', receiptAvailable: false })),
        ui.pickPaymentItem(item()),
      ],
    },
  });
  assert.equal(ready.kind, 'ready');
  assert.equal(ready.hasMore, true);
  // A later failure never hides an earlier payment: both rows are shown.
  assert.deepEqual(ready.rows.map((row) => row.statusLabel), ['Declined', 'Paid']);
  assert.match(ready.rows[1].title, /27\.50 USD/);
  assert.ok(ready.rows[1].lines.includes('Appointment deposit (50%) · Card'));
  assert.ok(ready.rows[1].lines.some((line) => line.startsWith('With Dr Lina')));
  assert.ok(ready.rows[1].lines.includes('Test payment – no money moved.'));
});

test('history 4. professionals see the client, never the payer reference', () => {
  const professional = ui.pickPaymentItem(item({ reference: null, appointment: { ...item().appointment, clientName: 'Sara' } }));
  const row = ui.historyRow(professional, 'Dietitian');
  assert.ok(row.lines.some((line) => line.startsWith('Client: Sara')));
  const rows = Object.fromEntries(ui.detailRows(ui.pickPaymentItem(item()), 'ClinicAdmin'));
  assert.equal(rows['Payment reference'], undefined);
  assert.equal(Object.fromEntries(ui.detailRows(ui.pickPaymentItem(item()), 'User'))['Payment reference'], 'sim-abc123');
});

test('history 5. details list only fields that exist', () => {
  const rows = ui.detailRows(ui.pickPaymentItem(item({ verifiedAt: null, appointment: null })), 'User');
  const labels = rows.map(([label]) => label);
  assert.ok(labels.includes('Amount'));
  assert.ok(!labels.includes('Confirmed with the provider'));
  assert.ok(!labels.includes('Appointment'));
  for (const [, value] of rows) assert.ok(value != null && value !== '');
});

test('receipt 1. only a Succeeded receipt is accepted and it holds only safe stored facts', () => {
  assert.equal(ui.pickReceipt(receipt({ status: 'Failed' })), null);
  assert.equal(ui.pickReceipt(receipt({ paymentId: 'x' })), null);
  const picked = ui.pickReceipt({ ...receipt(), cvv: '123', cardNumber: '4242', email: 'a@b.c' });
  assert.doesNotMatch(JSON.stringify(picked), /cvv|cardNumber|a@b\.c/);
  const labels = ui.receiptRows(picked).map(([label]) => label);
  assert.deepEqual(labels.slice(0, 4), ['Receipt number', 'Paid by', 'Amount paid', 'Method']);
  assert.ok(labels.includes('Remaining at the visit'));
  assert.ok(labels.includes('Consultation price'));
});

test('receipt 2. the shareable text carries the confirmation and the test notice, nothing else', () => {
  const text = ui.receiptText(ui.pickReceipt(receipt()));
  assert.match(text, /^SmartNutrition\nPayment confirmation\nTest payment – no money moved\./);
  assert.match(text, /Receipt number: SN-111111112222/);
  assert.match(text, /Amount paid: 27\.50 USD/);
  assert.match(text, /Method: Whish/);
  assert.doesNotMatch(text, /cvv|card number|expiry|pin|password|login|@/i);
  const real = ui.receiptText(ui.pickReceipt(receipt({ isTest: false, testNotice: null, reference: null })));
  assert.doesNotMatch(real, /Test payment/);
  assert.doesNotMatch(real, /Payment reference/);
});

test('receipt 3. clinic administrators are not sent to an appointment screen they cannot open', () => {
  const payment = ui.pickPaymentItem(item());
  assert.equal(ui.canOpenAppointment(payment, 'User'), true);
  assert.equal(ui.canOpenAppointment(payment, 'Dietitian'), true);
  assert.equal(ui.canOpenAppointment(payment, 'ClinicAdmin'), false);
  assert.equal(ui.canOpenAppointment(ui.pickPaymentItem(item({ appointment: null })), 'User'), false);
});

test('source 1. the API client only reads, never sends a body or a user id, and maps every failure', () => {
  const api = read('src/api/paymentHistory.js');
  assert.doesNotMatch(api, /method:\s*'(POST|PUT|PATCH|DELETE)'/);
  assert.doesNotMatch(api, /body:\s*\{/);
  assert.doesNotMatch(api, /userId|console\.|AsyncStorage|SecureStore|localStorage/);
  for (const status of [401, 403, 404, 409, 503]) assert.match(api, new RegExp(`status === ${status}`));
  assert.match(api, /\/api\/account\/payments/);
  assert.match(api, /encodeURIComponent\(paymentId\)/);
});

test('source 2. the screens show loading, error and empty states, share safely and keep nothing', () => {
  const list = read('src/app/payments/index.js');
  const detail = read('src/app/payments/[paymentId].js');
  for (const source of [list, detail]) {
    assert.doesNotMatch(source, /TextInput|console\.|AsyncStorage|SecureStore|localStorage|sessionStorage/);
    assert.match(source, /ActivityIndicator/);
    assert.match(source, /MessageBox/);
  }
  assert.match(list, /list\.kind === 'empty'/);
  assert.match(list, /Show more/);
  assert.match(list, /router\.push\(`\/payments\/\$\{row\.key\}`\)/);
  assert.match(detail, /Share\.share\(\{ title: receipt\.title, message \}\)/);
  assert.match(detail, /window\.print\(\)/);
  assert.match(detail, /receiptText\(receipt\)/);
  assert.match(detail, /canOpenAppointment\(payment, detail\.viewerRole\)/);
  assert.match(detail, /router\.push\(`\/appointments\/\$\{payment\.appointment\.appointmentId\}`\)/);
});

test('source 3. every role can reach Payments from the profile', () => {
  const profile = read('src/app/profile/index.js');
  // User, dietitian and the error-state fallback (FR-070), plus the FR-071 clinic administrator view.
  assert.equal((profile.match(/router\.push\('\/payments'\)/g) || []).length, 4);
});
