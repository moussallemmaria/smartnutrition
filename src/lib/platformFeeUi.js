// FR-075 Platform Clinic Fee (BR-077 to BR-094). Pure helpers for the clinic administrator fee screen and the minimal
// System Administrator screens. No I/O, no storage. Matches Models/PlatformFees/PlatformFeeDtos.cs.
//
// Every amount, currency, due date and status comes from the server's stored fee record or price schedule. The app
// never computes a fee, converts a currency or decides that a fee is paid: Overdue is the server's displayStatus,
// and Paid is shown only from a server response.

const { formatWhen, moneyLabel } = require('./appointmentBookingUi');
const { canonicalMethod, TEST_PAYMENT_LABEL, utcIso } = require('./paymentUi');

const STORED_STATUSES = Object.freeze(['Due', 'Paid', 'Waived']);
const DISPLAY_STATUSES = Object.freeze(['Due', 'Overdue', 'Paid', 'Waived']);
const ATTEMPT_STATUSES = Object.freeze(['Pending', 'Succeeded', 'Failed', 'RefundPending', 'Reversed', 'Refunded']);
const SCHEDULE_STATES = Object.freeze(['Current', 'Upcoming', 'Replaced', 'Past']);
const MONTH_NAMES = Object.freeze([
  'January', 'February', 'March', 'April', 'May', 'June',
  'July', 'August', 'September', 'October', 'November', 'December',
]);
const WAIVER_REASON_MIN = 3;
const WAIVER_REASON_MAX = 500;
const FEE_CURRENCY = 'USD';

const MESSAGES = Object.freeze({
  loadFailed: 'Platform fees could not be loaded. Try again.',
  forbiddenClinic: 'Platform fees are available to clinic administrators.',
  forbiddenAdmin: 'Only a System Administrator can manage platform fees.',
  notFound: 'This clinic or fee was not found.',
  noFees: 'No platform fee has been recorded for this clinic yet.',
  testWarning: 'Test payments only – no money moves. Use only the test details shown on the checkout page.',
  dueNote: 'The fee is due on the 10th of the month (Beirut time). It is shown as Overdue after that day. There are no late fees.',
  operationsNote: 'Clinic operations are not affected by an unpaid platform fee.',
  pending: 'Payment started. The fee stays Due until SmartNutrition checks the payment with the provider.',
  confirmed: 'Payment confirmed. The fee is Paid.',
  failed: 'The payment did not go through. The fee is still due and you can pay again.',
  returned: 'This payment could not be used for the fee and is being returned. The fee status is unchanged.',
  paidAlready: 'This fee is already paid.',
  waived: 'This fee was waived by the platform. Nothing is due.',
  checkoutLinkInvalid: 'The checkout link could not be opened. Check the payment status, then try again.',
  popupBlocked: 'The checkout tab was blocked. Allow pop-ups for this site, then try again.',
  webReturn: 'Finish the test payment in the other tab, then come back here. The status is checked when you return.',
  cancelConfirm: 'Cancel this payment attempt? The fee stays due and you can pay again later.',
  startFailed: 'The payment could not be started.',
  verifyFailed: 'The payment status could not be checked. Try again.',
  scheduleIntro: 'One monthly platform fee applies to every clinic, in USD. A new price applies from the month you choose; fees already recorded keep their amount.',
  configureConfirm: (amount, month) =>
    `Set the platform fee to ${amount} from ${month}? Fees already recorded keep their amount. This cannot be undone; a later price can replace it.`,
  waiveConfirm: (clinic, period, amount) =>
    `Waive the ${period} platform fee of ${amount} for ${clinic}? The clinic will owe nothing for this month. This cannot be undone.`,
  waiveBlocked: 'A payment attempt for this fee is in progress. It can be waived only after that attempt ends.',
  amountRequired: 'Enter the monthly amount in USD, for example 25 or 25.50.',
  amountRange: (max) => `Enter an amount above 0 and at most ${max} USD, with at most 2 decimals.`,
  monthRequired: 'Choose the month the new price starts.',
  reasonRequired: `Enter a reason of ${WAIVER_REASON_MIN} to ${WAIVER_REASON_MAX} characters, on one line.`,
});

const text = (value) => (typeof value === 'string' && value.trim() ? value.trim() : null);
const number = (value) => (typeof value === 'number' && Number.isFinite(value) ? value : null);
const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);
const isGuid = (value) => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value);

/** yyyy-MM-dd date-only values from the server (no time zone applies). */
function dateOnly(value) {
  const raw = text(value);
  if (!raw) return null;
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(raw);
  if (!match) return null;
  const month = Number(match[2]);
  const day = Number(match[3]);
  if (month < 1 || month > 12 || day < 1 || day > 31) return null;
  return `${match[1]}-${match[2]}-${match[3]}`;
}

/** "2026-12-01" or "2026-12" → "December 2026". Fixed English names, never device locale or time zone. */
function monthLabel(value) {
  const match = /^(\d{4})-(\d{2})/.exec(String(value || ''));
  if (!match) return null;
  const month = Number(match[2]);
  return month >= 1 && month <= 12 ? `${MONTH_NAMES[month - 1]} ${match[1]}` : null;
}

/** "2026-12-10" → "10 December 2026". */
function dayLabel(value) {
  const date = dateOnly(value);
  if (!date) return null;
  return `${Number(date.slice(8, 10))} ${monthLabel(date)}`;
}

function feeAmount(amount, currency) {
  return moneyLabel(amount, currency) || null;
}

function pickFeeItem(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.feeId) || !isGuid(raw.clinicId)) return null;
  const amount = number(raw.amount);
  const currency = text(raw.currency);
  const periodStart = dateOnly(raw.periodStart);
  const dueDate = dateOnly(raw.dueDate);
  const status = STORED_STATUSES.includes(raw.status) ? raw.status : null;
  if (amount == null || !currency || !periodStart || !dueDate || !status) return null;
  const displayStatus = DISPLAY_STATUSES.includes(raw.displayStatus) ? raw.displayStatus : status;
  return {
    feeId: raw.feeId,
    clinicId: raw.clinicId,
    clinicName: text(raw.clinicName),
    periodStart,
    periodEnd: dateOnly(raw.periodEnd),
    periodLabel: text(raw.periodLabel) || monthLabel(periodStart),
    amount,
    currency,
    dueDate,
    status,
    // Overdue only ever describes a stored Due fee.
    displayStatus: status === 'Due' ? displayStatus : status,
    isOverdue: status === 'Due' && raw.isOverdue === true,
    paidAt: utcIso(raw.paidAt),
    paidByName: text(raw.paidByName),
    waivedAt: utcIso(raw.waivedAt),
    waivedByName: text(raw.waivedByName),
    waiverReason: text(raw.waiverReason),
    paymentId: isGuid(raw.paymentId) ? raw.paymentId : null,
    receiptAvailable: status === 'Paid' && raw.receiptAvailable === true && isGuid(raw.paymentId),
    paymentInProgress: status === 'Due' && raw.paymentInProgress === true,
    canPay: status === 'Due' && raw.canPay === true,
    canWaive: status === 'Due' && raw.canWaive === true && raw.paymentInProgress !== true,
    paymentAttempts: count(raw.paymentAttempts),
  };
}

/** GET api/clinic-admin/clinics/{clinicId}/platform-fees. */
function pickClinicFees(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.clinicId) || !Array.isArray(raw.fees)) return null;
  const fees = raw.fees.map(pickFeeItem).filter((item) => item && item.clinicId === raw.clinicId);
  const current = pickFeeItem(raw.current);
  return {
    clinicId: raw.clinicId,
    clinicName: text(raw.clinicName),
    today: dateOnly(raw.today),
    currentMonth: dateOnly(raw.currentMonth),
    billingStartMonth: dateOnly(raw.billingStartMonth),
    current: current && current.clinicId === raw.clinicId ? current : null,
    fees,
    notice: text(raw.notice),
  };
}

/** One fee payment attempt. The amount is always the fee's stored amount. */
function pickFeeAttempt(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.paymentId) || !isGuid(raw.feeId)) return null;
  const amount = number(raw.amount);
  const currency = text(raw.currency);
  const status = ATTEMPT_STATUSES.includes(raw.status) ? raw.status : null;
  if (amount == null || !currency || !status) return null;
  const isTest = raw.isTest === true;
  return {
    paymentId: raw.paymentId,
    feeId: raw.feeId,
    clinicId: isGuid(raw.clinicId) ? raw.clinicId : null,
    method: canonicalMethod(raw.method),
    status,
    statusReason: text(raw.statusReason),
    amount,
    currency,
    attemptExpiresAt: utcIso(raw.attemptExpiresAt),
    // Only kept while Pending; the screen opens it once and never stores it.
    checkoutPath: status === 'Pending' ? text(raw.checkoutPath) : null,
    isTest,
    testLabel: isTest ? text(raw.testLabel) || TEST_PAYMENT_LABEL : null,
    feeStatus: STORED_STATUSES.includes(raw.feeStatus) ? raw.feeStatus : null,
    recordLost: raw.recordLost === true,
    reversalLabel: text(raw.reversalLabel),
    notice: text(raw.notice),
  };
}

/** What a fee attempt means for the screen. Paid only when the server says the fee is Paid. */
function describeFeeAttempt(attempt) {
  if (!attempt) return null;
  if (attempt.feeStatus === 'Paid' && attempt.status === 'Succeeded') {
    return { kind: 'success', title: MESSAGES.confirmed, confirmed: true, pending: false };
  }
  if (attempt.status === 'Pending') {
    return { kind: 'warning', title: attempt.notice || MESSAGES.pending, confirmed: false, pending: true };
  }
  if (attempt.status === 'RefundPending' || attempt.status === 'Reversed' || attempt.status === 'Refunded') {
    return { kind: 'warning', title: attempt.notice || MESSAGES.returned, confirmed: false, pending: false };
  }
  if (attempt.feeStatus === 'Waived') {
    return { kind: 'info', title: MESSAGES.waived, confirmed: false, pending: false };
  }
  return { kind: 'danger', title: attempt.notice || MESSAGES.failed, confirmed: false, pending: false };
}

const STATUS_TONES = Object.freeze({ Due: 'pending', Overdue: 'failed', Paid: 'success', Waived: 'neutral' });

function statusTone(item) {
  return STATUS_TONES[item?.displayStatus] || 'pending';
}

/** Detail rows for one fee: only fields that exist. The waiver reason is shown to the System Administrator. */
function feeRows(item, { admin = false } = {}) {
  if (!item) return [];
  return [
    admin ? ['Clinic', item.clinicName] : null,
    ['Billing period', item.periodLabel],
    ['Amount', feeAmount(item.amount, item.currency)],
    ['Due date', dayLabel(item.dueDate)],
    ['Status', item.displayStatus],
    ['Paid on', item.paidAt ? formatWhen(item.paidAt) : null],
    ['Paid by', item.paidByName],
    ['Waived on', item.waivedAt ? formatWhen(item.waivedAt) : null],
    admin ? ['Waived by', item.waivedByName] : null,
    admin ? ['Waiver reason', item.waiverReason] : null,
    admin && item.status === 'Due' && item.paymentAttempts > 0 ? ['Payment attempts', String(item.paymentAttempts)] : null,
  ].filter((row) => row && row[1] != null && row[1] !== '');
}

/** One line for a fee in a list. */
function feeSummary(item) {
  if (!item) return null;
  const parts = [feeAmount(item.amount, item.currency), `due ${dayLabel(item.dueDate)}`];
  if (item.paymentInProgress) parts.push('payment in progress');
  return parts.filter(Boolean).join(' · ');
}

/** Screen state for the clinic administrator fee screen. */
function describeClinicFeesState({ loading, error, fees, clinicId }) {
  if (loading && !fees) return { kind: 'loading' };
  if (error && !fees) {
    if (error.forbidden) return { kind: 'error', message: { kind: 'warning', title: MESSAGES.forbiddenClinic } };
    if (error.notFound) return { kind: 'error', message: { kind: 'warning', title: MESSAGES.notFound } };
    return { kind: 'error', message: { kind: error.kind || 'danger', title: error.title || MESSAGES.loadFailed } };
  }
  if (!fees || (clinicId && fees.clinicId !== clinicId)) return { kind: 'loading' };
  return { kind: 'ready', empty: fees.fees.length === 0 };
}

function pickScheduleItem(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.scheduleId)) return null;
  const amount = number(raw.amount);
  const effectiveMonth = dateOnly(raw.effectiveMonth);
  if (amount == null || !effectiveMonth) return null;
  return {
    scheduleId: raw.scheduleId,
    amount,
    currency: text(raw.currency) || FEE_CURRENCY,
    effectiveMonth,
    effectiveMonthLabel: text(raw.effectiveMonthLabel) || monthLabel(effectiveMonth),
    createdByName: text(raw.createdByName),
    createdAt: utcIso(raw.createdAt),
    state: SCHEDULE_STATES.includes(raw.state) ? raw.state : 'Past',
  };
}

/** GET api/admin/platform-fees/schedule. */
function pickSchedule(raw) {
  if (!raw || typeof raw !== 'object' || !Array.isArray(raw.history)) return null;
  const earliest = dateOnly(raw.earliestEffectiveMonth);
  const latest = dateOnly(raw.latestEffectiveMonth);
  if (!earliest || !latest) return null;
  return {
    currentMonth: dateOnly(raw.currentMonth),
    current: pickScheduleItem(raw.current),
    history: raw.history.map(pickScheduleItem).filter(Boolean),
    earliestEffectiveMonth: earliest,
    latestEffectiveMonth: latest,
    currency: text(raw.currency) || FEE_CURRENCY,
    maxAmount: number(raw.maxAmount) ?? 100000,
  };
}

/** GET api/admin/platform-fees. */
function pickAdminFees(raw) {
  if (!raw || typeof raw !== 'object' || !Array.isArray(raw.fees) || !Array.isArray(raw.clinics)) return null;
  return {
    today: dateOnly(raw.today),
    currentMonth: dateOnly(raw.currentMonth),
    clinics: raw.clinics
      .map((item) => (item && isGuid(item.clinicId) && text(item.clinicName)
        ? { clinicId: item.clinicId, clinicName: text(item.clinicName), billingStartMonth: dateOnly(item.billingStartMonth) }
        : null))
      .filter(Boolean),
    fees: raw.fees.map(pickFeeItem).filter(Boolean),
    counts: {
      Due: count(raw.dueCount),
      Overdue: count(raw.overdueCount),
      Paid: count(raw.paidCount),
      Waived: count(raw.waivedCount),
    },
  };
}

/** Months a new price may start in: earliest to latest, at most `limit`, as { value: 'yyyy-MM', label }. */
function monthChoices(earliest, latest, limit = 12) {
  const start = /^(\d{4})-(\d{2})/.exec(String(earliest || ''));
  const end = /^(\d{4})-(\d{2})/.exec(String(latest || ''));
  if (!start || !end) return [];
  let year = Number(start[1]);
  let month = Number(start[2]);
  const last = Number(end[1]) * 12 + Number(end[2]);
  const choices = [];
  while (year * 12 + month <= last && choices.length < limit) {
    const value = `${year}-${String(month).padStart(2, '0')}`;
    choices.push({ value, label: monthLabel(value) });
    month += 1;
    if (month > 12) {
      month = 1;
      year += 1;
    }
  }
  return choices;
}

/** Checks the price form before asking for confirmation. The server re-checks every rule (BR-087). */
function validatePriceForm({ amount, month }, schedule) {
  const errors = {};
  const raw = typeof amount === 'string' ? amount.trim() : '';
  const max = schedule?.maxAmount ?? 100000;
  let value = null;
  if (!raw) errors.amount = MESSAGES.amountRequired;
  else if (!/^\d{1,6}(\.\d{1,2})?$/.test(raw)) errors.amount = MESSAGES.amountRange(max);
  else {
    value = Number(raw);
    if (!(value > 0) || value > max) errors.amount = MESSAGES.amountRange(max);
  }
  const choices = schedule ? monthChoices(schedule.earliestEffectiveMonth, schedule.latestEffectiveMonth, 36) : [];
  if (!month || !choices.some((choice) => choice.value === month)) errors.effectiveMonth = MESSAGES.monthRequired;
  if (Object.keys(errors).length > 0) return { ok: false, errors };
  return {
    ok: true,
    payload: { amount: value, effectiveMonth: month },
    confirm: MESSAGES.configureConfirm(feeAmount(value, FEE_CURRENCY), monthLabel(month)),
  };
}

/** Checks a waiver reason: 3 to 500 characters on one line, as the server requires. */
function validateWaiverReason(reason) {
  const value = typeof reason === 'string' ? reason.trim() : '';
  // eslint-disable-next-line no-control-regex
  if (value.length < WAIVER_REASON_MIN || value.length > WAIVER_REASON_MAX || /[\u0000-\u001f\u007f]/.test(value)) {
    return { ok: false, error: MESSAGES.reasonRequired };
  }
  return { ok: true, reason: value };
}

function waiveConfirmText(item) {
  return MESSAGES.waiveConfirm(item?.clinicName || 'this clinic', item?.periodLabel || 'selected', feeAmount(item?.amount, item?.currency) || 'the fee');
}

/** Query string for the System Administrator overview filters; unknown values are dropped. */
function adminFeesQuery({ clinicId = null, period = null, status = null } = {}) {
  const parts = [];
  if (isGuid(clinicId)) parts.push(`clinicId=${encodeURIComponent(clinicId)}`);
  if (typeof period === 'string' && /^\d{4}-\d{2}$/.test(period)) parts.push(`period=${period}`);
  if (DISPLAY_STATUSES.includes(status)) parts.push(`status=${status}`);
  return parts.length ? `?${parts.join('&')}` : '';
}

/** Where the fixed payment return link lands for a fee payment opened from the fee screen. */
function feeReturnRoute(pending) {
  if (pending?.kind === 'fee' && isGuid(pending.clinicId)) return `/clinic/fees?clinicId=${pending.clinicId}`;
  return null;
}

/** The earliest price scheduled after this month, shown while no price is in effect yet. */
function nextScheduledPrice(schedule) {
  if (!schedule || !Array.isArray(schedule.history)) return null;
  const upcoming = schedule.history.filter((item) => item.state === 'Upcoming');
  if (upcoming.length === 0) return null;
  return upcoming.reduce((earliest, item) => (item.effectiveMonth < earliest.effectiveMonth ? item : earliest));
}

module.exports = {
  PLATFORM_FEE_MESSAGES: MESSAGES,
  DISPLAY_STATUSES,
  FEE_CURRENCY,
  WAIVER_REASON_MAX,
  adminFeesQuery,
  dateOnly,
  dayLabel,
  describeClinicFeesState,
  describeFeeAttempt,
  feeAmount,
  feeReturnRoute,
  feeRows,
  feeSummary,
  monthChoices,
  monthLabel,
  nextScheduledPrice,
  pickAdminFees,
  pickClinicFees,
  pickFeeAttempt,
  pickFeeItem,
  pickSchedule,
  statusTone,
  validatePriceForm,
  validateWaiverReason,
  waiveConfirmText,
};
