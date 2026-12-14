// FR-069 Phase 6. Pure helpers for the mobile deposit payment flow. No I/O, no storage.
// Matches Controllers/PaymentAttemptsController.cs and Models/Payments/PaymentAttemptDtos.cs.
//
// The checkout link (checkoutPath) is a temporary bearer link: its token is in the URL fragment.
// It is only ever held in memory, joined to the configured API base URL exactly as returned,
// and never logged, stored or moved into a query string.

const { formatTimeOnly, formatWhen, moneyLabel } = require('./appointmentBookingUi');

const PAYMENT_METHOD_ORDER = Object.freeze(['Card', 'Whish', 'OMT']);
const TEST_PAYMENT_LABEL = 'Test payment – no money moved';
/** Fixed by the checkout page (wwwroot/js/simulated-checkout.js). Never taken from a response. */
const PAYMENT_RETURN_URL = 'smartnutrition://payments/return';
const CHECKOUT_PATH_PREFIX = '/api/payments/simulated/checkout/';

const MESSAGES = Object.freeze({
  paymentsUnavailable: "Online payment isn't available in this version of SmartNutrition.",
  methodsFailed: 'Payment methods could not be loaded. Try again.',
  providerUnavailable:
    'The payment service is not responding. Try again in a moment; your reservation is kept until it expires.',
  rateLimited: 'Too many payment requests. Wait a minute and try again.',
  pending:
    'Payment not confirmed yet. If you paid, SmartNutrition is still checking with the payment service.',
  checking: 'Checking your payment with SmartNutrition…',
  confirmedBooked: 'Deposit confirmed. Your appointment is booked.',
  confirmed: 'Deposit confirmed.',
  declined: 'The payment was declined. No deposit was taken. You can try again while the reservation is held.',
  cancelled: 'The payment was cancelled. You can try again while the reservation is held.',
  expiredAttempt: 'The payment was not completed in time.',
  holdExpired:
    'This reservation expired because the deposit was not paid within 30 minutes. Book the time again.',
  superseded: 'This payment attempt was replaced by a newer one.',
  switchMethod:
    'Choosing another method closes the open payment first. If that payment was already completed, it is kept and nothing new is started.',
  cancelAttemptConfirm:
    'Cancel this payment attempt? Nothing is charged. You can start a new payment while the reservation is held.',
  otherBeingReturned: (count) =>
    count === 1
      ? 'Another test payment for this appointment could not be used and is being returned.'
      : `${count} other test payments for this appointment could not be used and are being returned.`,
  checkoutLost:
    'This checkout is no longer available. Start a new payment while the reservation is held.',
  appointmentCancelled: 'The appointment was cancelled, so this payment attempt was closed.',
  failed: 'The payment did not go through. You can try again while the reservation is held.',
  refundPending: 'This payment could not be used for the appointment. It is being returned.',
  refundNotConfirmed: 'No refund has been confirmed yet.',
  manualCheck:
    'Your test payment is waiting for a manual check. No refund has been confirmed yet.',
  reversed: 'The test payment was returned.',
  refunded: 'This deposit was refunded.',
  unknown: 'The payment status could not be read. Check again.',
  attemptLimit:
    'This appointment has reached the limit of 10 payment attempts. Book the time again.',
  checkoutLinkInvalid: 'The payment page could not be opened. Try again.',
  popupBlocked:
    'The payment page could not open in a new tab. Allow pop-ups for SmartNutrition and try again.',
  webReturn:
    'Finish the test checkout in the other tab, then come back here. SmartNutrition checks the payment when you return.',
});

function textOrNull(value) {
  if (value == null) return null;
  const text = String(value).trim();
  return text ? text : null;
}

/** Card | Whish | OMT, or null for anything else. */
function canonicalMethod(value) {
  const text = textOrNull(value);
  if (!text) return null;
  return PAYMENT_METHOD_ORDER.find((item) => item.toLowerCase() === text.toLowerCase()) || null;
}

function methodLabel(method) {
  return canonicalMethod(method) || 'Unknown method';
}

/**
 * GET /api/account/payments/methods. Only methods the server returned as enabled are kept;
 * availability is never assumed on the device.
 */
function pickPaymentMethods(body) {
  const unavailable = (message) => ({
    available: false,
    message: textOrNull(message) || MESSAGES.paymentsUnavailable,
    methods: [],
  });
  if (!body || typeof body !== 'object') return unavailable(null);
  const raw = body.methods ?? body.Methods;
  const seen = new Set();
  const methods = (Array.isArray(raw) ? raw : [])
    .map((item) => {
      const method = canonicalMethod(item?.method ?? item?.Method);
      if (!method || seen.has(method)) return null;
      seen.add(method);
      const isTest = item?.isTest === true || item?.IsTest === true;
      return {
        method,
        label: methodLabel(method),
        isTest,
        testLabel: isTest ? textOrNull(item?.testLabel ?? item?.TestLabel) || TEST_PAYMENT_LABEL : null,
      };
    })
    .filter(Boolean)
    .sort((a, b) => PAYMENT_METHOD_ORDER.indexOf(a.method) - PAYMENT_METHOD_ORDER.indexOf(b.method));
  const available = (body.available === true || body.Available === true) && methods.length > 0;
  if (!available) return unavailable(body.message ?? body.Message);
  return { available: true, message: null, methods };
}

/** The server sends UTC; a value without an offset is read as UTC, never as device time. */
function utcIso(value) {
  const text = textOrNull(value);
  if (!text) return null;
  const withZone = /([zZ]|[+-]\d{2}:?\d{2})$/.test(text) ? text : `${text}Z`;
  const ms = Date.parse(withZone);
  return Number.isFinite(ms) ? new Date(ms).toISOString() : null;
}

/** One payment attempt response. The amount and currency are always the server's frozen deposit. */
function pickPaymentAttempt(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const paymentId = textOrNull(raw.paymentId ?? raw.PaymentId);
  if (!paymentId) return null;
  const method = canonicalMethod(raw.method ?? raw.Method);
  const amount = raw.amount ?? raw.Amount ?? null;
  const currency = textOrNull(raw.currency ?? raw.Currency);
  const expiresAt = utcIso(raw.attemptExpiresAt ?? raw.AttemptExpiresAt);
  const isTest = raw.isTest === true || raw.IsTest === true;
  return {
    paymentId,
    appointmentId: textOrNull(raw.appointmentId ?? raw.AppointmentId),
    method,
    methodLabel: methodLabel(method),
    status: textOrNull(raw.status ?? raw.Status) || 'Unknown',
    statusReason: textOrNull(raw.statusReason ?? raw.StatusReason),
    amount,
    currency,
    amountLabel: moneyLabel(amount, currency),
    attemptExpiresAt: expiresAt,
    attemptExpiresAtLabel: formatTimeOnly(expiresAt),
    attemptExpiresAtFullLabel: formatWhen(expiresAt),
    // In memory only. Present only on start or resume.
    checkoutPath: textOrNull(raw.checkoutPath ?? raw.CheckoutPath),
    isTest,
    testLabel: isTest ? textOrNull(raw.testLabel ?? raw.TestLabel) || TEST_PAYMENT_LABEL : null,
    appointmentStatus: textOrNull(raw.appointmentStatus ?? raw.AppointmentStatus),
    recordLost: raw.recordLost === true || raw.RecordLost === true,
    reversalLabel: textOrNull(raw.reversalLabel ?? raw.ReversalLabel),
    notice: textOrNull(raw.notice ?? raw.Notice),
    otherPaymentsBeingReturned: nonNegativeCount(raw.otherPaymentsBeingReturned ?? raw.OtherPaymentsBeingReturned),
  };
}

function nonNegativeCount(value) {
  const number = Number(value);
  return Number.isInteger(number) && number > 0 ? number : 0;
}

/**
 * Whether the user may switch to `method` while `attempt` is open (BR-059): only another enabled method,
 * only while the appointment still awaits its deposit and only for a Pending attempt.
 */
function canSwitchMethod(attempt, methods, method) {
  if (!attempt || attempt.status !== 'Pending' || attempt.appointmentStatus !== 'PendingDeposit') return false;
  if (!methods?.available || !method || method === attempt.method) return false;
  return methods.methods.some((item) => item.method === method);
}

/** Note shown next to the attempt when other payments of the appointment are being returned (BR-060). */
function otherPaymentsNote(attempt) {
  const count = attempt?.otherPaymentsBeingReturned || 0;
  return count > 0 ? MESSAGES.otherBeingReturned(count) : null;
}

/** The attempt without its checkout link, for anything kept after the browser opens. */
function withoutCheckoutLink(attempt) {
  if (!attempt) return attempt;
  const { checkoutPath: _dropped, ...rest } = attempt;
  return { ...rest, checkoutPath: null };
}

/**
 * Joins the returned relative checkout path to the configured API base URL, exactly as returned.
 * Anything that is not the simulated checkout path with its fragment token is refused (null).
 */
function checkoutUrl(apiBaseUrl, checkoutPath) {
  const base = textOrNull(apiBaseUrl)?.replace(/\/+$/, '');
  if (!base || !/^https?:\/\/[^\s?#]+$/i.test(base)) return null;
  if (typeof checkoutPath !== 'string' || !checkoutPath.startsWith(CHECKOUT_PATH_PREFIX)) return null;
  const hash = checkoutPath.indexOf('#');
  if (hash < 0) return null;
  const reference = checkoutPath.slice(CHECKOUT_PATH_PREFIX.length, hash);
  const fragment = checkoutPath.slice(hash);
  if (!/^[A-Za-z0-9_-]+$/.test(reference)) return null;
  if (!/^#token=[A-Za-z0-9_-]+$/.test(fragment)) return null;
  return `${base}${checkoutPath}`;
}

/** Display state for one attempt. Only a server-verified Succeeded status is ever shown as paid. */
function describeAttempt(attempt) {
  if (!attempt) return null;
  const base = {
    confirmed: false,
    canVerify: false,
    canResume: false,
    canRetry: false,
    detail: null,
  };
  const appointmentOpen = attempt.appointmentStatus === 'PendingDeposit';
  switch (attempt.status) {
    case 'Pending':
      return {
        ...base,
        state: 'pending',
        kind: 'warning',
        title: MESSAGES.pending,
        detail: attempt.attemptExpiresAtLabel
          ? `This payment attempt is open until ${attempt.attemptExpiresAtLabel}.`
          : null,
        canVerify: true,
        canResume: appointmentOpen,
      };
    case 'Succeeded':
      return {
        ...base,
        state: 'succeeded',
        kind: 'success',
        title: attempt.appointmentStatus === 'Booked' ? MESSAGES.confirmedBooked : MESSAGES.confirmed,
        confirmed: true,
      };
    case 'Failed': {
      const byReason = {
        Declined: ['declined', MESSAGES.declined],
        Abandoned: ['cancelled', MESSAGES.cancelled],
        Expired: ['expired', appointmentOpen ? MESSAGES.expiredAttempt : MESSAGES.holdExpired],
        Superseded: ['superseded', MESSAGES.superseded],
        ProviderRecordLost: ['checkoutLost', MESSAGES.checkoutLost],
        AppointmentCancelled: ['appointmentCancelled', MESSAGES.appointmentCancelled],
      };
      const [reason, title] = byReason[attempt.statusReason] || ['failed', attempt.notice || MESSAGES.failed];
      return {
        ...base,
        state: 'failed',
        reason,
        kind: 'warning',
        title,
        canRetry: appointmentOpen,
      };
    }
    case 'RefundPending':
      if (attempt.recordLost) {
        // Never described as refunded or reversed: nothing has been confirmed.
        return {
          ...base,
          state: 'manualCheck',
          kind: 'warning',
          title: attempt.notice || MESSAGES.manualCheck,
        };
      }
      return {
        ...base,
        state: 'refundPending',
        kind: 'warning',
        title: attempt.notice || MESSAGES.refundPending,
        detail: MESSAGES.refundNotConfirmed,
        canVerify: true,
      };
    case 'Reversed':
      return {
        ...base,
        state: 'reversed',
        kind: 'success',
        title: attempt.notice || MESSAGES.reversed,
        detail: attempt.reversalLabel,
      };
    case 'Refunded':
      return { ...base, state: 'refunded', kind: 'success', title: MESSAGES.refunded };
    default:
      return { ...base, state: 'unknown', kind: 'warning', title: MESSAGES.unknown, canVerify: true };
  }
}

/** Rows shown for an attempt: deposit, method, attempt expiry, status. */
function attemptDetailRows(attempt) {
  if (!attempt) return [];
  const rows = [
    { label: 'Deposit', value: attempt.amountLabel || '—' },
    { label: 'Method', value: attempt.methodLabel },
  ];
  if (attempt.status === 'Pending' && attempt.attemptExpiresAtFullLabel) {
    rows.push({ label: 'Pay before', value: attempt.attemptExpiresAtFullLabel });
  }
  rows.push({ label: 'Payment status', value: paymentStatusLabel(attempt) });
  return rows;
}

function paymentStatusLabel(attempt) {
  switch (attempt?.status) {
    case 'Pending':
      return 'Not confirmed yet';
    case 'Succeeded':
      return 'Confirmed';
    case 'Failed':
      return 'Not completed';
    case 'RefundPending':
      return attempt.recordLost ? 'Waiting for a manual check' : 'Being returned';
    case 'Reversed':
      return 'Returned';
    case 'Refunded':
      return 'Refunded';
    default:
      return 'Unknown';
  }
}

/**
 * A failed API call, for display. Flags tell the screen what else to do
 * (reload the appointment, offer booking again, wait before retrying).
 */
function describeRequestFailure(result) {
  if (!result || result.ok) return null;
  const title = textOrNull(result.title);
  if (result.unavailable) {
    return {
      kind: 'warning',
      title: title || MESSAGES.providerUnavailable,
      retryable: true,
      retryAfterSeconds: result.retryAfterSeconds ?? null,
    };
  }
  if (result.rateLimited) {
    return {
      kind: 'warning',
      title: MESSAGES.rateLimited,
      retryable: true,
      retryAfterSeconds: result.retryAfterSeconds ?? null,
    };
  }
  if (result.conflict) {
    const text = (title || '').toLowerCase();
    return {
      kind: 'warning',
      title: title || 'The payment could not be started.',
      holdExpired: text.includes('reservation expired') || text.includes('not paid within 30 minutes'),
      attemptLimit: text.includes('limit of 10 payment attempts'),
      alreadyConfirmed: text.includes('already confirmed'),
      previousStillOpen: text.includes('still being processed'),
      reloadAppointment: true,
    };
  }
  if (result.invalid) {
    // The method or online payment became unavailable: the methods list is read again.
    return { kind: 'warning', title: title || MESSAGES.paymentsUnavailable, reloadMethods: true };
  }
  return { kind: result.kind || 'danger', title: title || 'The payment request failed. Try again.', retryable: true };
}

/** Where the fixed return link lands: back to the open pay screen, or the appointments list. */
function paymentReturnRoute({ pending, canGoBack }) {
  if (canGoBack) return { action: 'back', route: null };
  if (pending?.appointmentId && /^[A-Za-z0-9-]+$/.test(pending.appointmentId)) {
    return { action: 'replace', route: `/appointments/pay?appointmentId=${pending.appointmentId}` };
  }
  return { action: 'replace', route: '/appointments' };
}

module.exports = {
  PAYMENT_METHOD_ORDER,
  TEST_PAYMENT_LABEL,
  PAYMENT_RETURN_URL,
  CHECKOUT_PATH_PREFIX,
  PAYMENT_MESSAGES: MESSAGES,
  canonicalMethod,
  methodLabel,
  pickPaymentMethods,
  pickPaymentAttempt,
  canSwitchMethod,
  otherPaymentsNote,
  withoutCheckoutLink,
  checkoutUrl,
  describeAttempt,
  attemptDetailRows,
  paymentStatusLabel,
  describeRequestFailure,
  paymentReturnRoute,
  utcIso,
};
