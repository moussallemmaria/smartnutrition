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
  };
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
  push('Status', booking.status);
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

module.exports = {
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
};
