// FR-067 Dietitian Pricing. Pure helpers for the Consultation price screen. The rules match
// Professional/DietitianPricingService.cs (ConsultationPriceRules); the server checks them again.
// One price covers online and in-person consultations (BR-018). No currency conversion.

const CONSULTATION_CURRENCIES = Object.freeze([
  Object.freeze({ code: 'USD', label: 'US dollar (USD)', max: 1000, decimals: 2 }),
  Object.freeze({ code: 'LBP', label: 'Lebanese pound (LBP)', max: 100000000, decimals: 0 }),
]);

const DEPOSIT_PERCENT = 50;

function currencyRule(code) {
  const normalized = String(code || '').trim().toUpperCase();
  return CONSULTATION_CURRENCIES.find((item) => item.code === normalized) || null;
}

function formatWhole(value) {
  return Number(value).toLocaleString('en-US', { maximumFractionDigits: 0 });
}

/**
 * Formats an amount in its own currency: USD always with 2 decimals, LBP without decimals unless
 * the value has a fraction (a 50% deposit of an odd LBP price), never converted.
 */
function formatMoney(amount, currency) {
  if (amount == null || !currency) return null;
  const value = Number(amount);
  if (!Number.isFinite(value)) return null;
  const rule = currencyRule(currency);
  const code = String(currency).trim().toUpperCase();
  const minimum = rule ? rule.decimals : 2;
  const hasFraction = Math.round(value * 100) % 100 !== 0;
  const digits = hasFraction ? 2 : minimum;
  return `${value.toLocaleString('en-US', { minimumFractionDigits: digits, maximumFractionDigits: Math.max(digits, 2) })} ${code}`;
}

/** 50% deposit, rounded half away from zero to 2 decimals (same as AppointmentBookingService.DepositOf). */
function depositOf(amount) {
  const value = Number(amount);
  if (!Number.isFinite(value) || value <= 0) return null;
  const cents = Math.round(value * 100);
  return Math.round(cents / 2) / 100;
}

/**
 * Reads the typed amount. Spaces and thousands commas are ignored ("100,000" → 100000);
 * "." is the decimal point. Returns { ok, amount } or { ok: false, error }.
 */
function parsePriceText(text, currency) {
  const rule = currencyRule(currency);
  if (!rule) return { ok: false, field: 'consultationCurrency', error: 'Currency must be USD or LBP.' };

  const raw = String(text ?? '').trim();
  if (!raw) return { ok: false, field: 'consultationPrice', error: 'Enter a price.' };
  const cleaned = raw.replace(/[\s,]/g, '');
  if (/^-/.test(cleaned) && /^-\d+(\.\d+)?$/.test(cleaned)) {
    return { ok: false, field: 'consultationPrice', error: 'The price must be greater than zero.' };
  }
  if (!/^\d+(\.\d+)?$/.test(cleaned)) {
    return {
      ok: false,
      field: 'consultationPrice',
      error: rule.decimals === 0 ? 'Enter a whole number, for example 1500000.' : 'Enter a number, for example 50 or 49.99.',
    };
  }

  const fraction = cleaned.includes('.') ? cleaned.split('.')[1].replace(/0+$/, '') : '';
  const amount = Number(cleaned);
  if (!(amount > 0)) return { ok: false, field: 'consultationPrice', error: 'The price must be greater than zero.' };
  if (amount > rule.max) {
    return {
      ok: false,
      field: 'consultationPrice',
      error: `The price cannot be more than ${formatWhole(rule.max)} ${rule.code}.`,
    };
  }
  if (fraction.length > rule.decimals) {
    return {
      ok: false,
      field: 'consultationPrice',
      error:
        rule.decimals === 0
          ? `${rule.code} prices must be whole numbers.`
          : `${rule.code} prices can have at most ${rule.decimals} decimal places.`,
    };
  }
  return { ok: true, amount };
}

/** Field errors for Save; empty object when the form can be sent. */
function validatePriceForm({ text, currency }) {
  const parsed = parsePriceText(text, currency);
  if (parsed.ok) return {};
  return { [parsed.field]: parsed.error };
}

function buildPricePayload({ text, currency }) {
  const parsed = parsePriceText(text, currency);
  if (!parsed.ok) return null;
  return { consultationPrice: parsed.amount, consultationCurrency: currencyRule(currency).code };
}

function buildClearPayload() {
  return { consultationPrice: null, consultationCurrency: null };
}

/** Live preview under the amount field; null while the amount is not valid. */
function describeDepositPreview({ text, currency }) {
  const parsed = parsePriceText(text, currency);
  if (!parsed.ok) return null;
  const code = currencyRule(currency).code;
  return {
    priceLabel: formatMoney(parsed.amount, code),
    depositLabel: formatMoney(depositOf(parsed.amount), code),
    line: `Deposit: ${formatMoney(depositOf(parsed.amount), code)} (${DEPOSIT_PERCENT}% of ${formatMoney(parsed.amount, code)})`,
  };
}

/** Normalises GET/PUT api/account/consultation-price. */
function pickPricing(body) {
  const price = body?.consultationPrice ?? body?.ConsultationPrice ?? null;
  const currencyRaw = body?.consultationCurrency ?? body?.ConsultationCurrency ?? null;
  const currency = currencyRaw ? String(currencyRaw).trim().toUpperCase() : null;
  const amount = price == null ? null : Number(price);
  const hasPrice = Boolean((body?.hasPrice ?? body?.HasPrice) && amount > 0 && currency);
  const deposit = body?.requiredDepositAmount ?? body?.RequiredDepositAmount ?? null;
  const status = String(body?.verificationStatus ?? body?.VerificationStatus ?? '');
  return {
    hasPrice,
    consultationPrice: hasPrice ? amount : null,
    consultationCurrency: hasPrice ? currency : null,
    requiredDepositAmount: hasPrice && deposit != null ? Number(deposit) : null,
    priceLabel: hasPrice ? formatMoney(amount, currency) : null,
    depositLabel: hasPrice && deposit != null ? formatMoney(Number(deposit), currency) : null,
    verificationStatus: status,
    visibleToUsers: Boolean(body?.visibleToUsers ?? body?.VisibleToUsers),
  };
}

/** Text for the amount field when the screen opens (no thousands separators, easy to edit). */
function priceInputText(pricing) {
  if (!pricing?.hasPrice) return '';
  const rule = currencyRule(pricing.consultationCurrency);
  const value = Number(pricing.consultationPrice);
  if (!rule) return String(value);
  return rule.decimals === 0 ? String(Math.round(value)) : String(value);
}

/** One status line about who can see the saved price. */
function describePricingStatus(pricing) {
  if (!pricing?.hasPrice) {
    return {
      kind: 'warning',
      title: 'No consultation price is set. Users cannot book with you until you add one.',
    };
  }
  if (pricing.verificationStatus !== 'Verified') {
    return {
      kind: 'warning',
      title: `Your price is saved. Users will see it, and can book, once your profile is verified.`,
    };
  }
  return { kind: 'success', title: `Users see ${pricing.priceLabel} on your profile.` };
}

const PRICING_NOTES = Object.freeze([
  'This one price applies to both online and in-person consultations.',
  `Users pay a ${DEPOSIT_PERCENT}% deposit of this price to confirm a booking.`,
  'Changing the price affects new bookings only. Existing appointments keep the price and deposit they were booked with.',
  'Clearing the price stops new bookings until you set a valid price again.',
]);

module.exports = {
  CONSULTATION_CURRENCIES,
  DEPOSIT_PERCENT,
  PRICING_NOTES,
  currencyRule,
  formatMoney,
  depositOf,
  parsePriceText,
  validatePriceForm,
  buildPricePayload,
  buildClearPayload,
  describeDepositPreview,
  pickPricing,
  priceInputText,
  describePricingStatus,
};
