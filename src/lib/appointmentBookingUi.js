/**
 * FR-063 booking helpers + FR-064 appointment type/detail display shaping.
 */

function asArray(value) {
  return Array.isArray(value) ? value : [];
}

function textOrNull(value) {
  if (value == null) return null;
  const text = String(value).trim();
  return text ? text : null;
}

function formatWhen(value) {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  try {
    return date.toLocaleString(undefined, {
      weekday: 'short',
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  } catch {
    return date.toISOString();
  }
}

function formatDateOnly(value) {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  try {
    return date.toLocaleDateString(undefined, {
      weekday: 'short',
      month: 'short',
      day: 'numeric',
      year: 'numeric',
    });
  } catch {
    return null;
  }
}

function formatTimeOnly(value) {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  try {
    return date.toLocaleTimeString(undefined, {
      hour: '2-digit',
      minute: '2-digit',
    });
  } catch {
    return null;
  }
}

function moneyLabel(amount, currency) {
  if (amount == null || !currency) return null;
  const n = Number(amount);
  if (!Number.isFinite(n)) return null;
  return `${n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ${String(currency).toUpperCase()}`;
}

/** Canonical persisted modes: Online | InPerson. */
function normalizeAppointmentMode(mode) {
  const value = textOrNull(mode);
  if (!value) return null;
  if (/^online$/i.test(value)) return 'Online';
  if (/^in[-_]?person$/i.test(value)) return 'InPerson';
  return null;
}

function modeLabel(mode) {
  const normalized = normalizeAppointmentMode(mode) || textOrNull(mode);
  if (normalized === 'InPerson') return 'In person';
  if (normalized === 'Online') return 'Online';
  return normalized || 'Appointment type unavailable';
}

function offeredAppointmentModes({ offersOnline, offersInPerson } = {}) {
  const modes = [];
  if (offersOnline === true) modes.push('Online');
  if (offersInPerson === true) modes.push('InPerson');
  return modes;
}

function pickBookableSlot(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const availabilityId = raw.availabilityId ?? raw.AvailabilityId;
  const startsAt = raw.startsAt ?? raw.StartsAt;
  const endsAt = raw.endsAt ?? raw.EndsAt;
  if (!availabilityId || !startsAt || !endsAt) return null;
  const appointmentMode =
    normalizeAppointmentMode(raw.appointmentMode ?? raw.AppointmentMode) || 'Online';
  return {
    availabilityId: String(availabilityId),
    startsAt,
    endsAt,
    startsAtLabel: formatWhen(startsAt),
    endsAtLabel: formatWhen(endsAt),
    dateLabel: formatDateOnly(startsAt),
    startTimeLabel: formatTimeOnly(startsAt),
    endTimeLabel: formatTimeOnly(endsAt),
    windowMode: textOrNull(raw.windowMode ?? raw.WindowMode) || 'Online',
    appointmentMode,
    appointmentModeLabel: modeLabel(appointmentMode),
    windowLabel: `${formatWhen(startsAt) || startsAt} → ${formatWhen(endsAt) || endsAt}`,
  };
}

function pickBookableList(body) {
  const items = asArray(body?.items ?? body?.Items)
    .map(pickBookableSlot)
    .filter(Boolean);
  const currency = textOrNull(body?.consultationCurrency ?? body?.ConsultationCurrency);
  const price = body?.consultationPrice ?? body?.ConsultationPrice;
  const deposit = body?.requiredDepositAmount ?? body?.RequiredDepositAmount;
  const offersOnline =
    body?.offersOnline === true || body?.OffersOnline === true;
  const offersInPerson =
    body?.offersInPerson === true || body?.OffersInPerson === true;
  const offeredModes = offeredAppointmentModes({ offersOnline, offersInPerson });
  return {
    dietitianId: body?.dietitianId ?? body?.DietitianId ?? null,
    mode: normalizeAppointmentMode(body?.mode ?? body?.Mode) || 'Online',
    offersOnline,
    offersInPerson,
    offeredModes,
    clinicAddress: textOrNull(body?.clinicAddress ?? body?.ClinicAddress),
    consultationPrice: price ?? null,
    consultationCurrency: currency,
    requiredDepositAmount: deposit ?? null,
    priceLabel: moneyLabel(price, currency),
    depositLabel: moneyLabel(deposit, currency),
    items,
  };
}

function pickBooking(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const appointmentId = raw.appointmentId ?? raw.AppointmentId;
  if (!appointmentId) return null;
  const currency = textOrNull(raw.consultationCurrency ?? raw.ConsultationCurrency);
  const price = raw.consultationPriceSnapshot ?? raw.ConsultationPriceSnapshot;
  const deposit = raw.requiredDepositAmount ?? raw.RequiredDepositAmount;
  const status = textOrNull(raw.status ?? raw.Status) || 'PendingDeposit';
  const clientUserId = raw.clientUserId ?? raw.ClientUserId ?? null;
  const startsAt = raw.startsAt ?? raw.StartsAt;
  const endsAt = raw.endsAt ?? raw.EndsAt;
  const mode = normalizeAppointmentMode(raw.mode ?? raw.Mode);
  const clinicAddress = textOrNull(raw.clinicAddress ?? raw.ClinicAddress);
  const consultationDetail =
    textOrNull(raw.consultationDetail ?? raw.ConsultationDetail) ||
    buildConsultationDetail(mode, clinicAddress);
  return {
    appointmentId: String(appointmentId),
    dietitianId: String(raw.dietitianId ?? raw.DietitianId ?? ''),
    dietitianDisplayName: textOrNull(raw.dietitianDisplayName ?? raw.DietitianDisplayName),
    clientUserId: clientUserId ? String(clientUserId) : null,
    clientDisplayName: textOrNull(raw.clientDisplayName ?? raw.ClientDisplayName),
    startsAt,
    endsAt,
    startsAtLabel: formatWhen(startsAt),
    endsAtLabel: formatWhen(endsAt),
    dateLabel: formatDateOnly(startsAt),
    startTimeLabel: formatTimeOnly(startsAt),
    endTimeLabel: formatTimeOnly(endsAt),
    mode: mode || textOrNull(raw.mode ?? raw.Mode),
    modeLabel: modeLabel(mode || raw.mode || raw.Mode),
    status,
    consultationPriceSnapshot: price ?? null,
    consultationCurrency: currency,
    requiredDepositAmount: deposit ?? null,
    priceLabel: moneyLabel(price, currency),
    depositLabel: moneyLabel(deposit, currency),
    paymentId: raw.paymentId ?? raw.PaymentId ?? null,
    paymentStatus: textOrNull(raw.paymentStatus ?? raw.PaymentStatus),
    paymentMethod: textOrNull(raw.paymentMethod ?? raw.PaymentMethod),
    isolatedTestDeposit:
      raw.isolatedTestDeposit === true || raw.IsolatedTestDeposit === true,
    clinicAddress: mode === 'InPerson' ? clinicAddress : null,
    consultationDetail,
    windowLabel: `${formatWhen(startsAt) || ''} → ${formatWhen(endsAt) || ''}`.trim(),
    // FR-065
    statusLabel: statusLabel(status),
    rescheduledFromAppointmentId: idOrNull(
      raw.rescheduledFromAppointmentId ?? raw.RescheduledFromAppointmentId,
    ),
    rescheduledToAppointmentId: idOrNull(
      raw.rescheduledToAppointmentId ?? raw.RescheduledToAppointmentId,
    ),
    canCancel: raw.canCancel === true || raw.CanCancel === true,
    canReschedule: raw.canReschedule === true || raw.CanReschedule === true,
    cancellationCutoffAt: raw.cancellationCutoffAt ?? raw.CancellationCutoffAt ?? null,
    cancellationCutoffLabel: formatWhen(raw.cancellationCutoffAt ?? raw.CancellationCutoffAt),
    depositOutcome: textOrNull(raw.depositOutcome ?? raw.DepositOutcome),
    // FR-068
    holdExpiresAt: raw.holdExpiresAt ?? raw.HoldExpiresAt ?? null,
    holdExpiresAtLabel: formatTimeOnly(raw.holdExpiresAt ?? raw.HoldExpiresAt),
    holdExpired: raw.holdExpired === true || raw.HoldExpired === true,
  };
}

function idOrNull(value) {
  return value ? String(value) : null;
}

/** FR-065 display label. Keeps the stored status words except the unpaid hold. */
function statusLabel(status) {
  const value = textOrNull(status);
  if (!value) return 'Unknown';
  if (value === 'PendingDeposit') return 'Awaiting deposit';
  return value;
}

/**
 * FR-065 actions for the detail screen. The server decides eligibility (canCancel /
 * canReschedule); the status check here only stops a stale or malformed flag from showing
 * an action on a closed appointment.
 */
function appointmentActions(booking, { role = 'user' } = {}) {
  const none = { canCancel: false, canReschedule: false, canPay: false };
  if (!booking) return none;
  const isDietitian = role === 'dietitian';
  const status = booking.status;
  const open = status === 'PendingDeposit' || status === 'Booked';
  return {
    canCancel:
      open && booking.canCancel === true && (!isDietitian || status === 'Booked'),
    canReschedule:
      !isDietitian &&
      status === 'Booked' &&
      booking.canReschedule === true &&
      !booking.rescheduledFromAppointmentId,
    canPay: !isDietitian && status === 'PendingDeposit' && !isHoldExpired(booking),
  };
}

/** FR-065 confirmation dialog content. Never claims money was or will be returned. */
function cancellationConfirmation(booking, { role = 'user' } = {}) {
  const when = [booking?.dateLabel, booking?.startTimeLabel].filter(Boolean).join(' · ');
  const deposit = booking?.depositLabel ? ` of ${booking.depositLabel}` : '';
  if (role === 'dietitian') {
    return {
      title: 'Cancel this appointment?',
      message:
        `${when ? `${when}\n\n` : ''}The client's deposit${deposit} will be recorded as refunded in SmartNutrition. ` +
        'Payments are in test mode, so the app does not return any money.',
      confirmLabel: 'Cancel appointment',
      dismissLabel: 'Keep appointment',
    };
  }
  if (booking?.status === 'PendingDeposit') {
    return {
      title: 'Cancel this booking?',
      message: `${when ? `${when}\n\n` : ''}No deposit has been paid for this booking. The time will be released.`,
      confirmLabel: 'Cancel booking',
      dismissLabel: 'Keep booking',
    };
  }
  return {
    title: 'Cancel this appointment?',
    message:
      `${when ? `${when}\n\n` : ''}Your deposit${deposit} is non-refundable when you cancel. ` +
      'It will not be returned.',
    confirmLabel: 'Cancel appointment',
    dismissLabel: 'Keep appointment',
  };
}

/** FR-065 deposit and policy note for the detail screen, or null. */
function depositPolicyNote(booking, { role = 'user' } = {}) {
  if (!booking) return null;
  switch (booking.depositOutcome) {
    case 'Retained':
      return role === 'dietitian'
        ? 'The client cancelled. Deposits are non-refundable when the client cancels.'
        : 'You cancelled. Deposits are non-refundable when you cancel, so it was not returned.';
    case 'RefundRecorded':
      return role === 'dietitian'
        ? "You cancelled, so the client's deposit is recorded as refunded. Payments are in test mode: this is a record only, and the app did not return any money."
        : 'The dietitian cancelled, so the deposit is recorded as refunded. Payments are in test mode: this is a record only, and the app did not return any money.';
    case 'TransferredToReplacement':
      return 'This appointment was rescheduled. The deposit moved to the replacement appointment. No new charge was made.';
    case 'TransferredFromOriginal':
      return 'The deposit was carried over from the original appointment. No new charge was made.';
    default:
      break;
  }
  if (role !== 'dietitian' && booking.status === 'Booked') {
    if (booking.canCancel && booking.cancellationCutoffLabel) {
      return `You can cancel until ${booking.cancellationCutoffLabel}. The deposit is non-refundable if you cancel.`;
    }
    if (!booking.canCancel) {
      return 'Cancellation closes 24 hours before the appointment starts.';
    }
  }
  return null;
}

/** FR-065 original ↔ replacement links for the detail screen. */
function rescheduleLinks(booking) {
  const links = [];
  if (booking?.rescheduledFromAppointmentId) {
    links.push({
      kind: 'original',
      label: 'View original appointment',
      appointmentId: booking.rescheduledFromAppointmentId,
    });
  }
  if (booking?.rescheduledToAppointmentId) {
    links.push({
      kind: 'replacement',
      label: 'View replacement appointment',
      appointmentId: booking.rescheduledToAppointmentId,
    });
  }
  return links;
}

/** FR-065 path to choose a new time with the same dietitian. */
function rescheduleRoute(booking) {
  if (!booking?.appointmentId || !booking?.dietitianId) return null;
  const params = [
    `dietitianId=${encodeURIComponent(booking.dietitianId)}`,
    `rescheduleAppointmentId=${encodeURIComponent(booking.appointmentId)}`,
  ];
  if (booking.mode) params.push(`mode=${encodeURIComponent(booking.mode)}`);
  return `/appointments/book?${params.join('&')}`;
}

function buildConsultationDetail(mode, clinicAddress) {
  if (mode === 'Online') return 'Online consultation';
  if (mode === 'InPerson') {
    return clinicAddress
      ? `In-person consultation · ${clinicAddress}`
      : 'In-person consultation';
  }
  return null;
}

function pickBookingList(body) {
  const items = asArray(body?.items ?? body?.Items)
    .map(pickBooking)
    .filter(Boolean);
  return { items };
}

/** Applicable FR-064 detail rows for list/detail screens (skip empty). */
function appointmentDetailRows(booking, { role = 'user' } = {}) {
  if (!booking) return [];
  const rows = [];
  const push = (label, value) => {
    if (value == null || value === '') return;
    rows.push({ label, value: String(value) });
  };

  if (role === 'dietitian') {
    push('Client', booking.clientDisplayName || (booking.clientUserId ? 'Client' : null));
  } else {
    push('Dietitian', booking.dietitianDisplayName);
  }
  // Type is shown as the primary badge on detail; keep date/time/status fields here.
  push('Date', booking.dateLabel);
  if (booking.startTimeLabel || booking.endTimeLabel) {
    push(
      'Time',
      [booking.startTimeLabel, booking.endTimeLabel].filter(Boolean).join(' – '),
    );
  }
  push('Status', statusLabel(booking.status));
  push('Consultation', booking.priceLabel);
  push('Deposit', booking.depositLabel);
  if (booking.paymentStatus) {
    const payment = [
      booking.paymentStatus,
      booking.paymentMethod,
      booking.isolatedTestDeposit ? 'isolated test' : null,
    ]
      .filter(Boolean)
      .join(' · ');
    push('Payment', payment);
  }
  push('Details', booking.consultationDetail);
  if (booking.mode === 'InPerson') {
    push('Clinic address', booking.clinicAddress);
  }
  return rows;
}

function describeBookableState({ loading, error, items, mode }) {
  if (loading) return { kind: 'loading', title: 'Loading availability…', items: [] };
  if (error) return { kind: 'error', title: error.title || 'Availability could not be loaded.', items: [] };
  const list = asArray(items);
  if (list.length === 0) {
    return {
      kind: 'empty',
      title: `No bookable ${modeLabel(mode).toLowerCase()} times are available.`,
      hint: 'Occupied or incompatible windows are hidden. Try another appointment type, or check back after the dietitian adds free availability.',
      items: [],
    };
  }
  return { kind: 'ready', title: null, items: list };
}

function describeAppointmentsListState({ loading, error, items, role = 'user' }) {
  if (loading) return { kind: 'loading', title: 'Loading appointments…', items: [] };
  if (error) {
    return {
      kind: 'error',
      title: error.title || 'Appointments could not be loaded.',
      items: [],
    };
  }
  const list = asArray(items);
  if (list.length === 0) {
    return {
      kind: 'empty',
      title:
        role === 'dietitian'
          ? 'No appointments yet. Bookings from Regular Users appear here after they reserve a time.'
          : 'No appointments yet. Book from a dietitian profile.',
      items: [],
    };
  }
  return { kind: 'ready', title: null, items: list };
}

function paymentMethods() {
  return [
    { value: 'Card', label: 'Card' },
    { value: 'Whish', label: 'Whish' },
    { value: 'OMT', label: 'OMT' },
  ];
}

function validateBookingStart({ mode, availabilityId }) {
  const errors = {};
  if (!['Online', 'InPerson'].includes(mode)) errors.mode = 'Choose Online or In person.';
  if (!availabilityId) errors.availabilityId = 'Choose an available time.';
  return errors;
}

/**
 * FR-063 duplicate protection (corrected 2026-12-12). One id per visit to the booking screen:
 * a double tap in the same visit reuses it, a later attempt on the same slot does not.
 */
function newBookingAttemptId(now = Date.now(), random = Math.random) {
  const part = () => Math.floor(random() * 0x100000000).toString(36);
  return `${now.toString(36)}${part()}${part()}`;
}

function bookingIdempotencyKey({ dietitianId, availabilityId, mode, attemptId }) {
  return `${dietitianId}:${availabilityId}:${mode}:${attemptId}`;
}

/**
 * Pay screen: only an unpaid hold (PendingDeposit) can be paid. Any other status is shown
 * as information with no deposit to pay, so an old or closed appointment is never presented
 * as a payment.
 */
function depositPaymentView(booking, now = Date.now()) {
  if (!booking) return { canPay: false, kind: null, title: null };
  if (booking.status === 'PendingDeposit') {
    // FR-068: an expired hold can no longer be paid; the time must be booked again.
    if (isHoldExpired(booking, now)) {
      return { canPay: false, kind: 'warning', title: HOLD_EXPIRED_MESSAGE, expired: true };
    }
    return { canPay: true, kind: null, title: null };
  }
  if (booking.status === 'Booked') {
    return { canPay: false, kind: 'success', title: 'The deposit for this appointment is already paid.' };
  }
  return {
    canPay: false,
    kind: 'warning',
    title: `This appointment is ${statusLabel(booking.status).toLowerCase()}. There is no deposit to pay.`,
  };
}

/** FR-068 (BR-052): an unpaid booking holds its time for 30 minutes, or until it starts if sooner. */
const HOLD_MINUTES = 30;
const HOLD_EXPIRED_MESSAGE =
  'This reservation expired because the deposit was not paid within 30 minutes. Book the time again.';

function holdEndMs(booking) {
  const ends = Date.parse(booking?.holdExpiresAt ?? '');
  return Number.isFinite(ends) ? ends : null;
}

/** True for an unpaid hold that has ended (server flag, or its end time has passed on this device). */
function isHoldExpired(booking, now = Date.now()) {
  if (!booking || booking.status !== 'PendingDeposit') return false;
  if (booking.holdExpired === true) return true;
  const ends = holdEndMs(booking);
  return ends != null && now >= ends;
}

/**
 * FR-068 hold notice for an unpaid booking, or null for any other status. The server's
 * holdExpiresAt is authoritative; the minutes shown here only count down to it.
 */
function holdView(booking, now = Date.now()) {
  if (!booking || booking.status !== 'PendingDeposit') return null;
  if (isHoldExpired(booking, now)) {
    return { expired: true, kind: 'warning', minutesLeft: 0, title: HOLD_EXPIRED_MESSAGE };
  }
  const ends = holdEndMs(booking);
  if (ends == null) return null;
  const minutesLeft = Math.max(1, Math.ceil((ends - now) / 60000));
  const until = booking.holdExpiresAtLabel ? ` (until ${booking.holdExpiresAtLabel})` : '';
  return {
    expired: false,
    kind: 'warning',
    minutesLeft,
    title:
      `Pay the deposit within ${minutesLeft} minute${minutesLeft === 1 ? '' : 's'}${until} to confirm. ` +
      'After that the time is released for other clients.',
  };
}

/** FR-068 (BR-051): shown once the deposit is recorded and the appointment is confirmed. */
function depositConfirmationMessage(booking) {
  const deposit = booking?.depositLabel ? ` of ${booking.depositLabel}` : '';
  return (
    `Appointment confirmed. Your deposit${deposit} was recorded as a test payment. ` +
    'No real money was charged.'
  );
}

/** FR-068 list line for an unpaid booking, or null. */
function holdListLabel(booking, now = Date.now()) {
  const view = holdView(booking, now);
  if (!view) return null;
  if (view.expired) return 'Reservation expired: deposit not paid in time';
  return `Pay the deposit within ${view.minutesLeft} min to confirm`;
}

module.exports = {
  HOLD_MINUTES,
  HOLD_EXPIRED_MESSAGE,
  isHoldExpired,
  holdView,
  holdListLabel,
  depositConfirmationMessage,
  newBookingAttemptId,
  bookingIdempotencyKey,
  depositPaymentView,
  pickBookableList,
  pickBookableSlot,
  pickBooking,
  pickBookingList,
  describeBookableState,
  describeAppointmentsListState,
  appointmentDetailRows,
  offeredAppointmentModes,
  normalizeAppointmentMode,
  paymentMethods,
  validateBookingStart,
  modeLabel,
  formatWhen,
  formatDateOnly,
  formatTimeOnly,
  moneyLabel,
  buildConsultationDetail,
  statusLabel,
  appointmentActions,
  cancellationConfirmation,
  depositPolicyNote,
  rescheduleLinks,
  rescheduleRoute,
};
