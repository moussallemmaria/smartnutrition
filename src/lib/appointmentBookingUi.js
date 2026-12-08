/**
 * FR-063 pure shaping helpers for appointment booking UI.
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

function moneyLabel(amount, currency) {
  if (amount == null || !currency) return null;
  const n = Number(amount);
  if (!Number.isFinite(n)) return null;
  return `${n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ${String(currency).toUpperCase()}`;
}

function modeLabel(mode) {
  const value = textOrNull(mode);
  if (value === 'InPerson') return 'In person';
  return value || 'Online';
}

function pickBookableSlot(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const availabilityId = raw.availabilityId ?? raw.AvailabilityId;
  const startsAt = raw.startsAt ?? raw.StartsAt;
  const endsAt = raw.endsAt ?? raw.EndsAt;
  if (!availabilityId || !startsAt || !endsAt) return null;
  return {
    availabilityId: String(availabilityId),
    startsAt,
    endsAt,
    startsAtLabel: formatWhen(startsAt),
    endsAtLabel: formatWhen(endsAt),
    windowMode: textOrNull(raw.windowMode ?? raw.WindowMode) || 'Online',
    appointmentMode: textOrNull(raw.appointmentMode ?? raw.AppointmentMode) || 'Online',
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
  return {
    dietitianId: body?.dietitianId ?? body?.DietitianId ?? null,
    mode: textOrNull(body?.mode ?? body?.Mode) || 'Online',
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
  return {
    appointmentId: String(appointmentId),
    dietitianId: String(raw.dietitianId ?? raw.DietitianId ?? ''),
    dietitianDisplayName: textOrNull(raw.dietitianDisplayName ?? raw.DietitianDisplayName),
    startsAt: raw.startsAt ?? raw.StartsAt,
    endsAt: raw.endsAt ?? raw.EndsAt,
    startsAtLabel: formatWhen(raw.startsAt ?? raw.StartsAt),
    endsAtLabel: formatWhen(raw.endsAt ?? raw.EndsAt),
    mode: textOrNull(raw.mode ?? raw.Mode) || 'Online',
    modeLabel: modeLabel(raw.mode ?? raw.Mode),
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
    windowLabel: `${formatWhen(raw.startsAt ?? raw.StartsAt) || ''} → ${formatWhen(raw.endsAt ?? raw.EndsAt) || ''}`,
  };
}

function pickBookingList(body) {
  const items = asArray(body?.items ?? body?.Items)
    .map(pickBooking)
    .filter(Boolean);
  return { items };
}

function describeBookableState({ loading, error, items, mode }) {
  if (loading) return { kind: 'loading', title: 'Loading availability…', items: [] };
  if (error) return { kind: 'error', title: error.title || 'Availability could not be loaded.', items: [] };
  const list = asArray(items);
  if (list.length === 0) {
    return {
      kind: 'empty',
      title: `No open ${modeLabel(mode).toLowerCase()} times are available.`,
      hint: 'Try another appointment type, or check back after the dietitian adds availability.',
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
  paymentMethods,
  validateBookingStart,
  modeLabel,
  formatWhen,
  moneyLabel,
};
