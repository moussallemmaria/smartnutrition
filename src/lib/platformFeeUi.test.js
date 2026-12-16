const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./platformFeeUi');
const history = require('./paymentHistoryUi');
const returnStore = require('./paymentReturnStore');

const CLINIC = '4c5619f1-1c87-4861-94bf-c5947ac29852';
const OTHER = '11111111-2222-4333-8444-555555555555';
const FEE = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee';
const PAYMENT = 'bbbbbbbb-cccc-4ddd-8eee-ffffffffffff';
const SCHEDULE = 'cccccccc-dddd-4eee-8fff-000000000000';
const root = path.join(__dirname, '..', '..');

const fee = (overrides = {}) => ({
  feeId: FEE,
  clinicId: CLINIC,
  clinicName: 'Alpha Clinic',
  periodStart: '2026-12-01',
  periodEnd: '2026-12-31',
  periodLabel: 'December 2026',
  amount: 25,
  currency: 'USD',
  dueDate: '2026-12-10',
  status: 'Due',
  displayStatus: 'Overdue',
  isOverdue: true,
  paymentInProgress: false,
  canPay: true,
  canWaive: false,
  paymentAttempts: 0,
  ...overrides,
});

test('FR-075 month and day labels are fixed English, independent of device time zone', () => {
  assert.equal(ui.monthLabel('2026-12-01'), 'December 2026');
  assert.equal(ui.monthLabel('2027-01'), 'January 2027');
  assert.equal(ui.monthLabel('2027-13'), null);
  assert.equal(ui.dayLabel('2026-12-10'), '10 December 2026');
  assert.equal(ui.dateOnly('2026-12-10T00:00:00'), '2026-12-10');
  assert.equal(ui.dateOnly('tomorrow'), null);
});

test('FR-075 fee items keep only server values; Overdue only describes a stored Due fee', () => {
  const due = ui.pickFeeItem(fee({ extra: 'ignored' }));
  assert.equal(due.displayStatus, 'Overdue');
  assert.equal(due.isOverdue, true);
  assert.equal(due.canPay, true);
  assert.equal('extra' in due, false);

  const paid = ui.pickFeeItem(fee({ status: 'Paid', displayStatus: 'Overdue', isOverdue: true, canPay: true, paymentId: PAYMENT, receiptAvailable: true }));
  assert.equal(paid.displayStatus, 'Paid');
  assert.equal(paid.isOverdue, false);
  assert.equal(paid.canPay, false);
  assert.equal(paid.receiptAvailable, true);

  const waived = ui.pickFeeItem(fee({ status: 'Waived', canWaive: true, receiptAvailable: true, paymentId: PAYMENT }));
  assert.equal(waived.displayStatus, 'Waived');
  assert.equal(waived.canWaive, false);
  assert.equal(waived.receiptAvailable, false);

  // A Due fee with a payment in progress cannot be waived from the app either.
  assert.equal(ui.pickFeeItem(fee({ canWaive: true, paymentInProgress: true })).canWaive, false);
  assert.equal(ui.pickFeeItem(fee({ status: 'Overdue' })), null);
  assert.equal(ui.pickFeeItem(fee({ amount: '25' })), null);
  assert.equal(ui.pickFeeItem(fee({ feeId: 'x' })), null);
});

test('FR-075 the clinic view drops fees of any other clinic', () => {
  const view = ui.pickClinicFees({
    clinicId: CLINIC,
    clinicName: 'Alpha Clinic',
    today: '2026-12-16',
    currentMonth: '2026-12-01',
    billingStartMonth: '2026-12-01',
    current: fee(),
    fees: [fee(), fee({ feeId: PAYMENT, clinicId: OTHER })],
    notice: null,
  });
  assert.equal(view.fees.length, 1);
  assert.equal(view.current.feeId, FEE);
  assert.equal(ui.pickClinicFees({ clinicId: CLINIC, current: fee({ clinicId: OTHER }), fees: [] }).current, null);
  assert.equal(ui.pickClinicFees({ clinicId: CLINIC }), null);

  assert.deepEqual(ui.describeClinicFeesState({ loading: true, error: null, fees: null }), { kind: 'loading' });
  assert.equal(ui.describeClinicFeesState({ loading: false, error: { forbidden: true }, fees: null }).message.title, ui.PLATFORM_FEE_MESSAGES.forbiddenClinic);
  assert.equal(ui.describeClinicFeesState({ loading: false, error: null, fees: view, clinicId: OTHER }).kind, 'loading');
  assert.deepEqual(ui.describeClinicFeesState({ loading: false, error: null, fees: view, clinicId: CLINIC }), { kind: 'ready', empty: false });
});

test('FR-075 attempts: Paid only when the server reports a verified payment and a Paid fee', () => {
  const base = { paymentId: PAYMENT, feeId: FEE, clinicId: CLINIC, method: 'card', amount: 25, currency: 'USD', isTest: true };
  const pending = ui.pickFeeAttempt({ ...base, status: 'Pending', feeStatus: 'Due', checkoutPath: '/api/payments/simulated/checkout/x#token=y' });
  assert.equal(pending.method, 'Card');
  assert.equal(pending.testLabel, 'Test payment – no money moved');
  assert.equal(ui.describeFeeAttempt(pending).pending, true);
  assert.equal(ui.describeFeeAttempt(pending).confirmed, false);

  const succeededButDue = ui.pickFeeAttempt({ ...base, status: 'Succeeded', feeStatus: 'Due', checkoutPath: 'kept?' });
  assert.equal(succeededButDue.checkoutPath, null);
  assert.equal(ui.describeFeeAttempt(succeededButDue).confirmed, false);

  const paid = ui.pickFeeAttempt({ ...base, status: 'Succeeded', feeStatus: 'Paid' });
  assert.deepEqual(ui.describeFeeAttempt(paid), { kind: 'success', title: ui.PLATFORM_FEE_MESSAGES.confirmed, confirmed: true, pending: false });

  const declined = ui.pickFeeAttempt({ ...base, status: 'Failed', statusReason: 'Declined', feeStatus: 'Due' });
  assert.equal(ui.describeFeeAttempt(declined).title, ui.PLATFORM_FEE_MESSAGES.failed);
  const returned = ui.pickFeeAttempt({ ...base, status: 'Reversed', statusReason: 'Duplicate', feeStatus: 'Paid' });
  assert.equal(ui.describeFeeAttempt(returned).confirmed, false);
  assert.equal(ui.pickFeeAttempt({ ...base, status: 'Paid' }), null);
});

test('FR-075 fee rows show the waiver reason and actor to the System Administrator only', () => {
  const item = ui.pickFeeItem(fee({ status: 'Waived', waivedByName: 'Platform Admin', waiverReason: 'Launch promotion', waivedAt: '2026-12-16T10:00:00Z' }));
  const clinicRows = Object.fromEntries(ui.feeRows(item));
  assert.equal(clinicRows['Waiver reason'], undefined);
  assert.equal(clinicRows['Waived by'], undefined);
  assert.equal(clinicRows['Due date'], '10 December 2026');
  assert.equal(clinicRows.Status, 'Waived');
  const adminRows = Object.fromEntries(ui.feeRows(item, { admin: true }));
  assert.equal(adminRows['Waiver reason'], 'Launch promotion');
  assert.equal(adminRows['Waived by'], 'Platform Admin');
  assert.equal(adminRows.Clinic, 'Alpha Clinic');
  assert.equal(ui.statusTone(item), 'neutral');
  assert.equal(ui.statusTone(ui.pickFeeItem(fee())), 'failed');
  assert.match(ui.feeSummary(ui.pickFeeItem(fee({ paymentInProgress: true }))), /due 10 December 2026 · payment in progress$/);
});

test('FR-075 schedule and overview pickers', () => {
  const schedule = ui.pickSchedule({
    currentMonth: '2026-12-01',
    current: { scheduleId: SCHEDULE, amount: 25, currency: 'USD', effectiveMonth: '2026-12-01', state: 'Current', createdByName: 'Platform Admin' },
    history: [{ scheduleId: SCHEDULE, amount: 25, effectiveMonth: '2026-12-01', state: 'Odd' }, { scheduleId: 'bad' }],
    earliestEffectiveMonth: '2027-01-01',
    latestEffectiveMonth: '2028-12-01',
    maxAmount: 100000,
  });
  assert.equal(schedule.current.effectiveMonthLabel, 'December 2026');
  assert.equal(schedule.history.length, 1);
  assert.equal(schedule.history[0].state, 'Past');
  assert.equal(ui.pickSchedule({ history: [] }), null);

  const overview = ui.pickAdminFees({
    clinics: [{ clinicId: CLINIC, clinicName: 'Alpha Clinic' }, { clinicId: 'bad', clinicName: 'x' }],
    fees: [fee(), { feeId: 'bad' }],
    dueCount: 1,
    overdueCount: 1,
    paidCount: -1,
  });
  assert.equal(overview.clinics.length, 1);
  assert.equal(overview.fees.length, 1);
  assert.deepEqual(overview.counts, { Due: 1, Overdue: 1, Paid: 0, Waived: 0 });
});

test('FR-075 price form: future months from the server range only, USD amounts up to 2 decimals', () => {
  const schedule = { earliestEffectiveMonth: '2027-01-01', latestEffectiveMonth: '2028-12-01', maxAmount: 100000 };
  const months = ui.monthChoices(schedule.earliestEffectiveMonth, schedule.latestEffectiveMonth, 12);
  assert.equal(months.length, 12);
  assert.deepEqual(months[0], { value: '2027-01', label: 'January 2027' });
  assert.equal(months[11].value, '2027-12');
  assert.equal(ui.monthChoices('2026-11-01', '2027-02-01').map((item) => item.value).join(','), '2026-11,2026-12,2027-01,2027-02');

  const ok = ui.validatePriceForm({ amount: ' 30.5 ', month: '2027-02' }, schedule);
  assert.equal(ok.ok, true);
  assert.deepEqual(ok.payload, { amount: 30.5, effectiveMonth: '2027-02' });
  assert.match(ok.confirm, /from February 2027/);
  assert.match(ok.confirm, /keep their amount/);

  for (const amount of ['', '0', '-1', '12.345', '100000.01', 'abc']) {
    assert.ok(ui.validatePriceForm({ amount, month: '2027-02' }, schedule).errors.amount, amount);
  }
  assert.ok(ui.validatePriceForm({ amount: '25', month: '2026-12' }, schedule).errors.effectiveMonth);
  assert.ok(ui.validatePriceForm({ amount: '25', month: null }, schedule).errors.effectiveMonth);
});

test('FR-075 waiver reasons and confirmations', () => {
  assert.deepEqual(ui.validateWaiverReason('  Launch promotion '), { ok: true, reason: 'Launch promotion' });
  for (const reason of [null, '', 'ok', 'line\nbreak', 'x'.repeat(501)]) assert.equal(ui.validateWaiverReason(reason).ok, false);
  const text = ui.waiveConfirmText(ui.pickFeeItem(fee()));
  assert.match(text, /December 2026 platform fee of 25\.00 USD for Alpha Clinic/);
  assert.match(text, /cannot be undone/);
});

test('FR-075 overview filters build a safe query', () => {
  assert.equal(ui.adminFeesQuery(), '');
  assert.equal(ui.adminFeesQuery({ clinicId: CLINIC, period: '2026-12', status: 'Overdue' }), `?clinicId=${CLINIC}&period=2026-12&status=Overdue`);
  assert.equal(ui.adminFeesQuery({ clinicId: '../x', period: '2026-12-01', status: 'Late' }), '');
});

test('FR-075 fee checkout return: ids only, back to the clinic fee screen', () => {
  returnStore.setPendingFeeReturn({ clinicId: CLINIC, feeId: FEE, paymentId: PAYMENT }, 1);
  const pending = returnStore.getPendingPaymentReturn();
  assert.deepEqual(pending, { kind: 'fee', clinicId: CLINIC, feeId: FEE, paymentId: PAYMENT, openedAt: 1 });
  assert.equal(ui.feeReturnRoute(pending), `/clinic/fees?clinicId=${CLINIC}`);
  // Clearing for an appointment never clears a fee return, and vice versa.
  returnStore.clearPendingPaymentReturn('some-appointment');
  assert.ok(returnStore.getPendingPaymentReturn());
  returnStore.clearPendingFeeReturn(FEE);
  assert.equal(returnStore.getPendingPaymentReturn(), null);
  assert.equal(ui.feeReturnRoute({ kind: 'fee', clinicId: '../x' }), null);
  assert.equal(ui.feeReturnRoute({ appointmentId: 'a' }), null);

  const screen = fs.readFileSync(path.join(root, 'src/app/payments/return.js'), 'utf8');
  assert.match(screen, /feeReturnRoute\(pending\)/);
});

test('FR-075 FR-070 history and receipts show the fee period', () => {
  const item = history.pickPaymentItem({
    paymentId: PAYMENT,
    amount: 25,
    currency: 'USD',
    status: 'Succeeded',
    purposeLabel: 'Clinic Platform Fee',
    method: 'Card',
    isTest: true,
    receiptAvailable: true,
    platformFee: { feeId: FEE, periodLabel: 'December 2026', dueDate: '2026-12-10', feeStatus: 'Paid', clinicName: 'Alpha Clinic' },
  });
  assert.equal(item.platformFee.periodLabel, 'December 2026');
  const row = history.historyRow(item, 'ClinicAdmin');
  assert.ok(row.lines.includes('Platform fee for December 2026'));
  assert.ok(row.lines.includes('Clinic Platform Fee · Card'));
  const details = Object.fromEntries(history.detailRows(item, 'ClinicAdmin'));
  assert.equal(details['Billing period'], 'December 2026');
  assert.equal(details['Fee status'], 'Paid');

  const receipt = history.pickReceipt({
    paymentId: PAYMENT,
    amount: 25,
    currency: 'USD',
    status: 'Succeeded',
    purposeLabel: 'Clinic Platform Fee',
    isTest: true,
    platformFee: { feeId: FEE, periodLabel: 'December 2026', clinicName: 'Alpha Clinic' },
  });
  const rows = Object.fromEntries(history.receiptRows(receipt));
  assert.equal(rows['Billing period'], 'December 2026');
  assert.equal(rows.Clinic, 'Alpha Clinic');
  assert.match(history.receiptText(receipt), /Test payment – no money moved/);
  assert.equal(history.pickPaymentItem({ paymentId: PAYMENT, amount: 1, currency: 'USD', status: 'Failed', platformFee: { feeId: 'x' } }).platformFee, null);
});

test('FR-075 screens: no editing or waiving for clinic administrators; admin changes need confirmation', () => {
  const clinicScreen = fs.readFileSync(path.join(root, 'src/app/clinic/fees.js'), 'utf8');
  assert.doesNotMatch(clinicScreen, /waivePlatformFee|configurePlatformFee/);
  assert.match(clinicScreen, /testWarning/);
  assert.match(clinicScreen, /router\.push\('\/payments'\)/);
  assert.doesNotMatch(clinicScreen, /amount:\s*selected/);

  const admin = fs.readFileSync(path.join(root, 'src/app/admin/platform-fees.js'), 'utf8');
  assert.match(admin, /confirmAction\('Waive fee\?'/);
  assert.match(admin, /confirmAction\('Set platform fee\?'/);

  const api = fs.readFileSync(path.join(root, 'src/api/platformFees.js'), 'utf8');
  assert.match(api, /body: \{ method \}/);
  assert.doesNotMatch(api, /userId|role:/);

  const home = fs.readFileSync(path.join(root, 'src/app/home.js'), 'utf8');
  assert.match(home, /clinicsResult\.forbidden \? await getPlatformFeeSchedule/);
});

test('FR-075 price tab: a price that starts next month is shown as the next price, not as missing', () => {
  const schedule = ui.pickSchedule({
    currentMonth: '2026-12-01',
    current: null,
    earliestEffectiveMonth: '2027-01-01',
    latestEffectiveMonth: '2028-12-01',
    history: [
      { scheduleId: '501142e3-389b-43ed-99e2-eb894a02d9c5', amount: 30, currency: 'USD', effectiveMonth: '2027-01-01', state: 'Upcoming' },
      { scheduleId: '11111111-1111-4111-8111-111111111111', amount: 35, currency: 'USD', effectiveMonth: '2027-06-01', state: 'Upcoming' },
    ],
  });
  assert.equal(schedule.current, null);
  const next = ui.nextScheduledPrice(schedule);
  assert.equal(next.amount, 30);
  assert.equal(next.effectiveMonthLabel, 'January 2027');
  assert.equal(ui.feeAmount(next.amount, next.currency), ui.feeAmount(30, 'USD'));
  assert.equal(ui.nextScheduledPrice({ history: [{ state: 'Current', effectiveMonth: '2026-12-01' }] }), null);
  assert.equal(ui.nextScheduledPrice(null), null);
});
