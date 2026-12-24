// FR-083 (proposed) Phase 1: the regular user's Premium subscription screen, without React, so it can be tested.
//
// Rules kept here:
// - Premium is shown only as the server reports it. A browser closing or the checkout page's own text is never
//   treated as payment; after the checkout the app only asks the backend to check with the provider.
// - The screen offers only the actions the server allows (canRenew, renewalCancelled); the server still decides.
// - No payment details are kept or shown: no provider reference, checkout link or payment id in the view.

const PRICE_FALLBACK = Object.freeze({ amount: 25, currency: 'USD' });

const MESSAGES = Object.freeze({
  loading: 'Loading your plan…',
  loadFailed: 'Your plan details could not be loaded. Try again.',
  unavailable: 'Subscriptions are temporarily unavailable. Try again later.',
  historyEmpty: 'No Premium periods yet.',
  checking: 'Checking your payment with SmartNutrition…',
  confirmed: 'Payment confirmed. Premium is on.',
  pending: 'Payment not confirmed yet. If you paid, SmartNutrition is still checking with the payment service.',
  failed: 'The payment did not go through. You have not been charged for Premium.',
  refunded:
    'The payment could not be used for Premium and is being returned. Your plan has not changed.',
  cancelled: 'Renewal cancelled. Premium stays on until the end date.',
  undone: 'Renewal is back on.',
  checkoutBlocked: 'The checkout could not be opened. Allow pop-ups for SmartNutrition and try again.',
  checkoutError: 'The checkout could not be opened. Try again.',
  simulated: 'Test payments only: no real money is charged.',
  paymentsUnavailable: "Buying Premium isn't available right now. Try again later.",
});

// Server codes (ProblemDetails title) to plain messages. Unknown codes fall back to a generic message.
const CODE_MESSAGES = Object.freeze({
  account_suspended: 'Your account is suspended, so Premium cannot be bought right now.',
  already_premium: 'You already have Premium.',
  already_cancelled: 'Renewal is already cancelled.',
  checkout_already_open:
    'A Premium checkout is already open. Finish it, or wait 15 minutes for it to close, then try again.',
  deletion_pending: 'Premium cannot be bought while your account deletion request is open.',
  no_active_subscription: 'You do not have an active Premium plan.',
  not_cancelled: 'Renewal is not cancelled.',
  only_regular_users_can_subscribe: 'Premium is for regular user accounts.',
  payment_not_found: 'That payment could not be found.',
  renewal_window_not_open: 'You can renew in the last 7 days before your Premium ends.',
  unsupported_method: 'That payment method is not available.',
  // FR-083: the account record is created by the first profile save, so this means profile setup is not done.
  user_not_found: 'Finish setting up your profile before buying Premium.',
});

function textOrNull(value) {
  return typeof value === 'string' && value.trim() ? value.trim() : null;
}

function dateOrNull(value) {
  const text = textOrNull(value);
  return text && /^\d{4}-\d{2}-\d{2}$/.test(text.slice(0, 10)) ? text.slice(0, 10) : null;
}

/** Shapes GET /api/account/subscription/premium. */
function pickOverview(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const price = Number(raw.price);
  const periods = (Array.isArray(raw.periods) ? raw.periods : [])
    .map((item) => ({
      startDate: dateOrNull(item?.startDate),
      endDate: dateOrNull(item?.endDate),
      source: item?.source === 'Granted' ? 'Granted' : 'Paid',
    }))
    .filter((item) => item.startDate && item.endDate);
  return {
    isPremium: raw.status === 'Premium',
    endDate: dateOrNull(raw.endDate),
    renewalCancelled: raw.renewalCancelled === true,
    canRenew: raw.canRenew === true,
    price: Number.isFinite(price) && price > 0 ? price : PRICE_FALLBACK.amount,
    currency: textOrNull(raw.currency) || PRICE_FALLBACK.currency,
    periods,
  };
}

/** Shapes the checkout response. Only what the app needs to open the checkout and check it afterwards. */
function pickCheckout(raw) {
  const paymentId = textOrNull(raw?.paymentId);
  const checkoutPath = textOrNull(raw?.checkoutPath);
  if (!paymentId || !checkoutPath) return null;
  return { paymentId, checkoutPath, isRenewal: raw.isRenewal === true };
}

function pickConfirmation(raw) {
  return {
    paymentStatus: textOrNull(raw?.paymentStatus) || 'Pending',
    isPremium: raw?.subscriptionStatus === 'Active',
    endDate: dateOrNull(raw?.endDate),
  };
}

function formatDate(isoDate) {
  if (!isoDate) return '';
  const [year, month, day] = isoDate.split('-').map(Number);
  const names = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  return `${day} ${names[month - 1]} ${year}`;
}

function priceLabel(overview) {
  const amount = overview?.price ?? PRICE_FALLBACK.amount;
  const currency = overview?.currency ?? PRICE_FALLBACK.currency;
  return `${currency} ${amount.toFixed(2)} / month`;
}

// Newest first; the server's Paid/Granted provenance is kept as a label.
function describeHistory(overview) {
  const periods = [...(overview?.periods ?? [])].sort((a, b) => (a.startDate < b.startDate ? 1 : -1));
  return periods.map((period) => ({
    key: `${period.startDate}-${period.endDate}-${period.source}`,
    range: `${formatDate(period.startDate)} – ${formatDate(period.endDate)}`,
    sourceLabel: period.source === 'Granted' ? 'Granted by SmartNutrition' : 'Paid',
    source: period.source,
  }));
}

// The current period is the one that ends on the plan's end date (renewals add a new period after it).
function currentPeriod(overview) {
  if (!overview?.isPremium || !overview.endDate) return null;
  const matching = overview.periods.filter((period) => period.endDate === overview.endDate);
  return matching.sort((a, b) => (a.startDate < b.startDate ? 1 : -1))[0] ?? null;
}

/**
 * What the screen shows. state: { loading, error, overview }.
 * kind: loading | error | ready. actions: upgrade | renew | cancel | undo (the server re-checks each one).
 */
function describeScreen({ loading, error, overview }) {
  if (loading && !overview) return { kind: 'loading', title: MESSAGES.loading };
  if (error && !overview) {
    return { kind: 'error', title: error.unavailable ? MESSAGES.unavailable : error.title || MESSAGES.loadFailed };
  }
  if (!overview) return { kind: 'error', title: MESSAGES.loadFailed };

  const history = describeHistory(overview);
  const period = currentPeriod(overview);
  const lastEnd = overview.periods.map((item) => item.endDate).sort().at(-1) ?? null;
  const expired = !overview.isPremium && lastEnd !== null;

  let statusLabel;
  if (overview.isPremium) {
    statusLabel = overview.renewalCancelled ? 'Active, renewal cancelled' : 'Active';
  } else {
    statusLabel = expired ? 'Expired' : 'Not subscribed';
  }

  const actions = [];
  if (!overview.isPremium) actions.push('upgrade');
  if (overview.isPremium && overview.canRenew) actions.push('renew');
  if (overview.isPremium && !overview.renewalCancelled) actions.push('cancel');
  if (overview.isPremium && overview.renewalCancelled) actions.push('undo');

  const notes = [];
  if (overview.isPremium && overview.renewalCancelled) {
    notes.push(`Premium stays on until ${formatDate(overview.endDate)} and will not renew.`);
  }
  if (overview.isPremium && !overview.canRenew) {
    notes.push('Renewal opens in the last 7 days before your Premium ends.');
  }
  if (overview.isPremium && overview.canRenew) {
    notes.push('You can renew now. The new month starts the day after your current end date.');
  }
  if (expired) notes.push(`Your Premium ended on ${formatDate(lastEnd)}.`);

  return {
    kind: 'ready',
    planLabel: overview.isPremium ? 'Premium' : 'Free',
    statusLabel,
    expired,
    startDate: period ? formatDate(period.startDate) : null,
    endDate: overview.isPremium ? formatDate(overview.endDate) : null,
    renewalCancelled: overview.isPremium && overview.renewalCancelled,
    canRenew: overview.isPremium && overview.canRenew,
    priceLabel: priceLabel(overview),
    actions,
    notes,
    history,
    historyEmpty: history.length === 0 ? MESSAGES.historyEmpty : null,
  };
}

/** A failed request as one plain message. result: the API client's failure object. */
function describeActionFailure(result) {
  if (!result) return MESSAGES.checkoutError;
  if (result.unavailable) return MESSAGES.unavailable;
  if (result.code && CODE_MESSAGES[result.code]) return CODE_MESSAGES[result.code];
  return result.title || 'That did not work. Try again.';
}

/** Where the "Set up profile" button goes when checkout needs profile setup first; null otherwise. */
const PROFILE_SETUP_FOR_PREMIUM_ROUTE = '/profile/edit?returnTo=premium';
function profileSetupAction(result) {
  return result?.code === 'user_not_found' ? { title: 'Set up profile', route: PROFILE_SETUP_FOR_PREMIUM_ROUTE } : null;
}

// FR-083: Free-limit notices on feature screens (AI assistant, food photo, weekly report) link to the existing
// Premium screen. Only wording and a link: the feature stays refused until the server reports Premium.
const PREMIUM_SCREEN_ROUTE = '/profile/subscription';
const PREMIUM_UPGRADE_ACTION = Object.freeze({ title: 'Get Premium', route: PREMIUM_SCREEN_ROUTE });
// Server texts written before FR-083 still end with this sentence; the app no longer shows it.
const OUTDATED_PURCHASE_NOTE = /\s*Premium can['\u2019]t be bought in the app yet\.?/g;
function withCurrentPremiumWording(text) {
  if (typeof text !== 'string') return text;
  const cleaned = text.replace(OUTDATED_PURCHASE_NOTE, '').trim();
  return cleaned || null;
}

// FR-083 M6 / D5 / D6 / D7: shown on the Premium screen before checkout. The price comes from the server
// (fallback USD 25). Wording only; no refund is promised beyond the payment policy.
function purchaseDisclosures(overview) {
  const amount = overview?.price ?? PRICE_FALLBACK.amount;
  const currency = overview?.currency ?? PRICE_FALLBACK.currency;
  const price = Number.isInteger(amount) ? String(amount) : amount.toFixed(2);
  return [
    `Premium costs ${currency} ${price} per month.`,
    'Renewal is manual. You are never charged automatically.',
    'You can cancel renewal at any time and keep Premium until your paid period ends.',
    'Cancelling does not issue a refund automatically. Any refund follows the applicable payment policy.',
  ];
}

// FR-083 M5: in-app reminder while the server says renewal is open (canRenew: the 7-day window). No local date
// rule: when the server stops offering renewal (renewed, ended, or not yet in the window), the reminder goes away.
// Not shown after the user cancelled renewal; they can still renew from the Premium screen (C1).
const RENEWAL_REMINDER_ROUTE = '/profile/subscription';
function describeRenewalReminder(overview) {
  if (!overview?.isPremium || !overview.canRenew || overview.renewalCancelled || !overview.endDate) return null;
  return {
    title: 'Renew Premium',
    body: `Your Premium ends on ${formatDate(overview.endDate)}. Renewal is manual, so you won't be charged automatically.`,
    actionLabel: 'Renew',
    href: RENEWAL_REMINDER_ROUTE,
  };
}

/** What a backend check after the checkout means. Only the server's paymentStatus counts. */
function describeConfirmation(confirmation) {
  switch (confirmation?.paymentStatus) {
    case 'Succeeded':
      return { kind: 'success', title: MESSAGES.confirmed, done: true };
    case 'Failed':
      return { kind: 'error', title: MESSAGES.failed, done: true };
    case 'RefundPending':
    case 'Reversed':
      return { kind: 'warning', title: MESSAGES.refunded, done: true };
    default:
      return { kind: 'info', title: MESSAGES.pending, done: false };
  }
}

/**
 * The note shown instead of the payment methods. The methods list is shared with appointment deposits, so its
 * own "unavailable" text talks about online payment in general; the Premium screen always uses Premium wording.
 * Returns null when at least one method can be chosen.
 */
function paymentMethodsNote(methods) {
  return methods?.available === true && Array.isArray(methods.methods) && methods.methods.length > 0
    ? null
    : MESSAGES.paymentsUnavailable;
}

module.exports = {
  PREMIUM_MESSAGES: MESSAGES,
  paymentMethodsNote,
  CODE_MESSAGES,
  pickOverview,
  pickCheckout,
  pickConfirmation,
  formatDate,
  priceLabel,
  describeHistory,
  describeScreen,
  describeActionFailure,
  profileSetupAction,
  purchaseDisclosures,
  describeRenewalReminder,
  RENEWAL_REMINDER_ROUTE,
  PREMIUM_SCREEN_ROUTE,
  PREMIUM_UPGRADE_ACTION,
  withCurrentPremiumWording,
  PROFILE_SETUP_FOR_PREMIUM_ROUTE,
  describeConfirmation,
};
