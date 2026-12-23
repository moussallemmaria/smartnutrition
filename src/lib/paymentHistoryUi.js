// FR-070. Pure helpers for payment history, details and receipts. No I/O, no storage.
// Matches Controllers/PaymentHistoryController.cs and Models/Payments/PaymentHistoryDtos.cs.
//
// Only listed fields are copied from a response, so nothing unexpected can reach the screen. The server never
// stores card numbers, CVVs, expiry dates, wallet PINs or logins (BR-061), so none can appear here.

const { formatWhen, moneyLabel } = require('./appointmentBookingUi');

const TONES = Object.freeze(['success', 'pending', 'failed', 'refund']);
const ROLES = Object.freeze(['User', 'Dietitian', 'ClinicAdmin']);

const MESSAGES = Object.freeze({
  empty: 'No payments yet. Deposits you pay for appointments appear here.',
  emptyProfessional: 'No payments for your appointments yet.',
  loadFailed: 'Payments could not be loaded. Try again.',
  notFound: 'This payment was not found.',
  forbidden: 'Payment records are available to users, dietitians and clinic administrators.',
  noReceipt: 'A confirmation is available only for a completed payment.',
  testNotice: 'Test payment – no money moved.',
  safety: 'Card numbers, CVVs, expiry dates, wallet PINs and logins are never stored, so they never appear here.',
});

const text = (value) => (typeof value === 'string' && value.trim() ? value.trim() : null);
const number = (value) => (typeof value === 'number' && Number.isFinite(value) ? value : null);
const isGuid = (value) => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value);

function pickAppointment(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.appointmentId)) return null;
  return {
    appointmentId: raw.appointmentId,
    startsAt: text(raw.startsAt),
    endsAt: text(raw.endsAt),
    mode: text(raw.mode),
    status: text(raw.status),
    dietitianName: text(raw.dietitianName),
    clientName: text(raw.clientName),
    consultationPrice: number(raw.consultationPrice),
    consultationCurrency: text(raw.consultationCurrency),
    requiredDepositAmount: number(raw.requiredDepositAmount),
  };
}

const FEE_STATUSES = Object.freeze(['Due', 'Paid', 'Waived']);

/** FR-075: the monthly fee a Clinic Platform Fee payment was for. */
function pickPlatformFee(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.feeId)) return null;
  const periodLabel = text(raw.periodLabel);
  if (!periodLabel) return null;
  return {
    feeId: raw.feeId,
    periodLabel,
    dueDate: text(raw.dueDate),
    feeStatus: FEE_STATUSES.includes(raw.feeStatus) ? raw.feeStatus : null,
    clinicName: text(raw.clinicName),
  };
}

function pickPaymentItem(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.paymentId)) return null;
  const amount = number(raw.amount);
  const currency = text(raw.currency);
  const status = text(raw.status);
  if (amount == null || !currency || !status) return null;
  return {
    paymentId: raw.paymentId,
    amount,
    currency,
    method: text(raw.method),
    purpose: text(raw.purpose),
    purposeLabel: text(raw.purposeLabel),
    status,
    statusReason: text(raw.statusReason),
    statusLabel: text(raw.statusLabel) || status,
    statusTone: TONES.includes(raw.statusTone) ? raw.statusTone : 'pending',
    createdAt: text(raw.createdAt),
    verifiedAt: text(raw.verifiedAt),
    isTest: raw.isTest === true,
    receiptAvailable: raw.receiptAvailable === true && status === 'Succeeded',
    reference: text(raw.reference),
    appointment: pickAppointment(raw.appointment),
    platformFee: pickPlatformFee(raw.platformFee),
  };
}

function pickHistoryPage(raw) {
  if (!raw || typeof raw !== 'object' || !Array.isArray(raw.items)) return null;
  return {
    viewerRole: ROLES.includes(raw.viewerRole) ? raw.viewerRole : 'User',
    items: raw.items.map(pickPaymentItem).filter(Boolean),
    offset: Number.isInteger(raw.offset) && raw.offset >= 0 ? raw.offset : 0,
    limit: Number.isInteger(raw.limit) && raw.limit > 0 ? raw.limit : 20,
    hasMore: raw.hasMore === true,
  };
}

function pickPaymentDetail(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const payment = pickPaymentItem(raw.payment);
  if (!payment) return null;
  return {
    viewerRole: ROLES.includes(raw.viewerRole) ? raw.viewerRole : 'User',
    payment,
    explanation: text(raw.explanation),
    updatedAt: text(raw.updatedAt),
  };
}

function pickReceipt(raw) {
  if (!raw || typeof raw !== 'object' || !isGuid(raw.paymentId)) return null;
  const amount = number(raw.amount);
  const currency = text(raw.currency);
  if (amount == null || !currency || raw.status !== 'Succeeded') return null;
  return {
    receiptNumber: text(raw.receiptNumber),
    paymentId: raw.paymentId,
    title: text(raw.title) || 'Payment confirmation',
    paidBy: text(raw.paidBy),
    amount,
    currency,
    method: text(raw.method),
    purposeLabel: text(raw.purposeLabel),
    status: raw.status,
    paidAt: text(raw.paidAt),
    reference: text(raw.reference),
    isTest: raw.isTest === true,
    testNotice: raw.isTest === true ? text(raw.testNotice) || MESSAGES.testNotice : null,
    appointment: pickAppointment(raw.appointment),
    platformFee: pickPlatformFee(raw.platformFee),
    remainingAmount: number(raw.remainingAmount),
  };
}

const MODE_LABELS = Object.freeze({ Online: 'Online', InPerson: 'In person' });

/** One card in the history list. */
function historyRow(item, viewerRole) {
  const professional = viewerRole === 'Dietitian' || viewerRole === 'ClinicAdmin';
  const who = professional ? item.appointment?.clientName : item.appointment?.dietitianName;
  return {
    key: item.paymentId,
    title: moneyLabel(item.amount, item.currency) || `${item.amount} ${item.currency}`,
    statusLabel: item.statusLabel,
    tone: item.statusTone,
    lines: [
      [item.purposeLabel, item.method].filter(Boolean).join(' · '),
      formatWhen(item.createdAt) ? `Started ${formatWhen(item.createdAt)}` : null,
      item.appointment
        ? [who ? (professional ? `Client: ${who}` : `With ${who}`) : null, formatWhen(item.appointment.startsAt)]
            .filter(Boolean)
            .join(' · ')
        : null,
      item.platformFee ? `Platform fee for ${item.platformFee.periodLabel}` : null,
      item.isTest ? MESSAGES.testNotice : null,
    ].filter(Boolean),
    receiptAvailable: item.receiptAvailable,
  };
}

function describeHistoryState({ loading, error, page }) {
  if (loading && !page) return { kind: 'loading' };
  if (error && !page) return { kind: 'error', title: error.title || MESSAGES.loadFailed };
  const items = page?.items || [];
  if (items.length === 0) {
    const professional = page?.viewerRole === 'Dietitian' || page?.viewerRole === 'ClinicAdmin';
    return { kind: 'empty', title: professional ? MESSAGES.emptyProfessional : MESSAGES.empty };
  }
  return { kind: 'ready', rows: items.map((item) => historyRow(item, page.viewerRole)), hasMore: page.hasMore };
}

/** Rows for the details screen: only fields that exist. */
function detailRows(payment, viewerRole) {
  const professional = viewerRole === 'Dietitian' || viewerRole === 'ClinicAdmin';
  const appointment = payment.appointment;
  return [
    ['Amount', moneyLabel(payment.amount, payment.currency)],
    ['Status', payment.statusLabel],
    ['Method', payment.method],
    ['For', payment.purposeLabel],
    ['Started', formatWhen(payment.createdAt)],
    ['Confirmed with the provider', formatWhen(payment.verifiedAt)],
    ['Payment reference', professional ? null : payment.reference],
    ['Billing period', payment.platformFee?.periodLabel],
    ['Fee status', payment.platformFee?.feeStatus],
    ['Appointment', appointment ? formatWhen(appointment.startsAt) : null],
    ['Type', appointment ? MODE_LABELS[appointment.mode] || appointment.mode : null],
    ['Appointment status', appointment?.status],
    [professional ? 'Client' : 'Dietitian', professional ? appointment?.clientName : appointment?.dietitianName],
  ].filter(([, value]) => value != null && value !== '');
}

/** Rows for the receipt card. */
function receiptRows(receipt) {
  const appointment = receipt.appointment;
  return [
    ['Receipt number', receipt.receiptNumber],
    ['Paid by', receipt.paidBy],
    ['Amount paid', moneyLabel(receipt.amount, receipt.currency)],
    ['Method', receipt.method],
    ['For', receipt.purposeLabel],
    ['Paid on', formatWhen(receipt.paidAt)],
    ['Payment reference', receipt.reference],
    ['Clinic', receipt.platformFee?.clinicName],
    ['Billing period', receipt.platformFee?.periodLabel],
    ['Appointment', appointment ? formatWhen(appointment.startsAt) : null],
    ['Type', appointment ? MODE_LABELS[appointment.mode] || appointment.mode : null],
    ['Dietitian', appointment?.dietitianName],
    ['Client', appointment?.clientName],
    ['Consultation price', appointment ? moneyLabel(appointment.consultationPrice, appointment.consultationCurrency) : null],
    ['Remaining at the visit', receipt.remainingAmount != null ? moneyLabel(receipt.remainingAmount, receipt.currency) : null],
  ].filter(([, value]) => value != null && value !== '');
}

/** Plain text of a receipt, for sharing or printing. Only the rows above, never anything else. */
function receiptText(receipt) {
  const lines = ['SmartNutrition', receipt.title || 'Payment confirmation'];
  if (receipt.testNotice) lines.push(receipt.testNotice);
  lines.push('');
  for (const [label, value] of receiptRows(receipt)) lines.push(`${label}: ${value}`);
  return lines.join('\n');
}

/** Whether the appointment screen can be opened for this viewer (clinic administrators have no such screen). */
function canOpenAppointment(item, viewerRole) {
  return Boolean(item?.appointment?.appointmentId) && viewerRole !== 'ClinicAdmin';
}

module.exports = {
  PAYMENT_HISTORY_MESSAGES: MESSAGES,
  pickHistoryPage,
  pickPaymentItem,
  pickPaymentDetail,
  pickReceipt,
  historyRow,
  describeHistoryState,
  detailRows,
  receiptRows,
  receiptText,
  canOpenAppointment,
};
