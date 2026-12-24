// FR-083 (proposed) Phase 2: platform-admin Premium grant and cancel, without React, so it can be tested.
//
// Matches Controllers/PremiumSubscriptionController.cs (AdminSubscriptionController):
//   GET  /api/admin/users/{userId}/subscription                  -> plan, status, dates, renewal, Paid/Granted history
//   POST /api/admin/users/{userId}/subscription/grant   { reason }  -> { status: 'Active', endDate } (one month, D7)
//   POST /api/admin/users/{userId}/subscription/cancel  { reason }  -> { status: 'Cancelled', endDate: null } (no refund)
// The server takes the administrator from the access token, checks the stored Admin role, refuses the
// administrator's own account and non-regular accounts, and writes the audit entry. The app only mirrors those
// rules so it does not offer an action the server will refuse.

const REASON_MAX = 500;

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// eslint-disable-next-line no-control-regex
const CONTROL = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/;

const MESSAGES = Object.freeze({
  forbidden: 'Only a System Administrator can manage subscriptions.',
  reasonRequired: 'Enter a reason. It is kept in the audit log.',
  reasonTooLong: `Keep the reason to ${REASON_MAX} characters or fewer.`,
  reasonInvalid: 'The reason contains characters that cannot be saved.',
  ownAccount: 'You cannot change the subscription of your own account.',
  regularOnly: 'Premium is only for regular user accounts.',
  unavailable: 'Subscriptions are temporarily unavailable. Try again later.',
  connection: 'SmartNutrition could not be reached. Check the connection and try again.',
  failed: 'That did not work. Try again.',
  noRefund: 'Cancelling ends Premium immediately. No payment is refunded.',
  oneMonth: 'Granting adds exactly one month of Premium, after any current Premium period.',
  loading: 'Loading the subscription…',
  loadFailed: 'The subscription could not be loaded.',
  historyEmpty: 'No Premium periods yet.',
});

const STATUS_LABELS = Object.freeze({
  Free: 'Free, never subscribed',
  Active: 'Premium, active',
  RenewalCancelled: 'Premium, renewal cancelled by the user',
  Cancelled: 'Cancelled by an administrator',
  Expired: 'Expired',
});

const CODE_MESSAGES = Object.freeze({
  cannot_act_on_own_account: MESSAGES.ownAccount,
  only_regular_users_can_subscribe: MESSAGES.regularOnly,
  platform_admin_required: MESSAGES.forbidden,
  reason_required: MESSAGES.reasonRequired,
  no_active_subscription: 'This user has no active Premium to cancel.',
  user_not_found: 'This account no longer exists.',
  deletion_pending: 'This account has an open deletion request.',
  audit_refused: 'The change was not saved because the audit entry could not be written.',
});

/** Checks the reason the way the server does (required, trimmed, at most 500 characters). */
function validateReason(text) {
  const value = typeof text === 'string' ? text.trim() : '';
  if (!value) return { ok: false, error: MESSAGES.reasonRequired };
  if (value.length > REASON_MAX) return { ok: false, error: MESSAGES.reasonTooLong };
  if (CONTROL.test(value)) return { ok: false, error: MESSAGES.reasonInvalid };
  return { ok: true, value };
}

/** Whether the Subscription action is offered for a directory row: regular users other than yourself. */
function canManageSubscription(user, currentUserId) {
  if (!user || typeof user.userId !== 'string' || !GUID.test(user.userId)) return false;
  if (user.role !== 'User') return false;
  if (currentUserId && user.userId.toLowerCase() === String(currentUserId).toLowerCase()) return false;
  return true;
}

/** The request path, or null for anything but a valid id and view (GET), grant or cancel. */
function adminSubscriptionPath(userId, action) {
  if (typeof userId !== 'string' || !GUID.test(userId)) return null;
  if (action === 'view') return `/api/admin/users/${userId}/subscription`;
  if (action !== 'grant' && action !== 'cancel') return null;
  return `/api/admin/users/${userId}/subscription/${action}`;
}

function isoDate(value) {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}/.test(value) ? value.slice(0, 10) : null;
}

/** Grant: { status: 'Active', endDate }. Cancel: { status: 'Cancelled', endDate: null }. Anything else is ignored. */
function pickAdminChange(body) {
  if (body?.status === 'Active') {
    const endDate = isoDate(body.endDate);
    return endDate ? { status: 'Active', endDate } : null;
  }
  if (body?.status === 'Cancelled') return { status: 'Cancelled', endDate: null };
  return null;
}

/** Shapes GET .../subscription. Only plan fields; unknown statuses read as Free, malformed periods are dropped. */
function pickAdminView(body) {
  if (!body || typeof body !== 'object') return null;
  return {
    plan: body.plan === 'Premium' ? 'Premium' : 'Free',
    status: STATUS_LABELS[body.status] ? body.status : 'Free',
    startDate: isoDate(body.startDate),
    endDate: isoDate(body.endDate),
    renewalCancelled: body.renewalCancelled === true,
    canRenew: body.canRenew === true,
    periods: (Array.isArray(body.periods) ? body.periods : [])
      .map((item) => {
        const endDate = isoDate(item?.endDate);
        const endedBeforeStart = item?.endedBeforeStart === true;
        // Older responses had no effective end: the scheduled end is the effective end then.
        const effective = endedBeforeStart ? null : isoDate(item?.effectiveEndDate) ?? endDate;
        return {
          startDate: isoDate(item?.startDate),
          endDate,
          effectiveEndDate: effective,
          endedEarly: !endedBeforeStart && item?.endedEarly === true && effective !== null,
          endedBeforeStart,
          source: item?.source === 'Granted' ? 'Granted' : 'Paid',
        };
      })
      .filter((item) => item.startDate && item.endDate),
  };
}

/**
 * What the screen shows for the loaded view. Actions follow the server's state: grant is always offered for a
 * viewable user (it adds a month after any current one); cancel only while Premium is on.
 */
function describeAdminView(view) {
  if (!view) return null;
  const premium = view.plan === 'Premium';
  const rows = [
    ['Plan', view.plan],
    ['Status', STATUS_LABELS[view.status]],
  ];
  if (view.startDate) rows.push([premium ? 'Premium since' : 'Last started', formatDate(view.startDate)]);
  if (view.endDate) rows.push([premium ? 'Premium until' : 'Last ended', formatDate(view.endDate)]);
  if (premium) rows.push(['Renewal available now', view.canRenew ? 'Yes' : 'No']);
  const history = [...view.periods]
    .sort((a, b) => (a.startDate < b.startDate ? 1 : -1))
    .map((period) => {
      let range;
      let note = null;
      if (period.endedBeforeStart) {
        range = `From ${formatDate(period.startDate)}`;
        note = `Ended before it started (was scheduled to ${formatDate(period.endDate)})`;
      } else if (period.endedEarly) {
        range = `${formatDate(period.startDate)} – ${formatDate(period.effectiveEndDate)}`;
        note = `Ended early (was scheduled to ${formatDate(period.endDate)})`;
      } else {
        range = `${formatDate(period.startDate)} – ${formatDate(period.effectiveEndDate ?? period.endDate)}`;
      }
      return {
        key: `${period.startDate}-${period.endDate}-${period.source}`,
        range,
        note,
        source: period.source,
        sourceLabel: period.source === 'Granted' ? 'Granted' : 'Paid',
      };
    });
  return {
    rows,
    history,
    historyEmpty: history.length ? null : MESSAGES.historyEmpty,
    actions: premium ? ['grant', 'cancel'] : ['grant'],
  };
}

function formatDate(isoDate) {
  if (!isoDate) return '';
  const [year, month, day] = isoDate.split('-').map(Number);
  const names = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  return `${day} ${names[month - 1]} ${year}`;
}

function problemCode(body) {
  return typeof body?.title === 'string' && /^[a-z_]+$/.test(body.title) ? body.title : null;
}

/**
 * Turns the raw request result into what the screen shows.
 * Returns { kind, title, unauthorized?, forbidden?, change? } where change = { action, endDate, source }.
 */
function describeAdminSubscriptionResult(result, action) {
  const { status, body, networkError } = result || {};
  if (networkError || !Number.isInteger(status) || status === 0) {
    return { kind: 'danger', title: MESSAGES.connection };
  }
  if (status === 401) return { kind: 'warning', title: 'Your session has ended. Sign in again.', unauthorized: true };
  if (status === 503) return { kind: 'warning', title: MESSAGES.unavailable };
  if (status === 429) return { kind: 'warning', title: 'Too many requests. Wait a minute and try again.' };
  const code = problemCode(body);
  if (status === 200 && action !== 'view') {
    const change = pickAdminChange(body);
    if (!change) return { kind: 'danger', title: MESSAGES.failed };
    return action === 'grant'
      ? {
          kind: 'success',
          title: `Premium granted. It now ends on ${formatDate(change.endDate)}.`,
          change: { action, endDate: change.endDate, source: 'Granted' },
          refresh: true,
        }
      : {
          kind: 'success',
          title: 'Premium cancelled. It ended immediately. No refund was issued.',
          change: { action, endDate: null, source: null },
          refresh: true,
        };
  }
  if (status === 403 && (code === 'platform_admin_required' || !code)) {
    return { kind: 'warning', title: MESSAGES.forbidden, forbidden: true };
  }
  if (code && CODE_MESSAGES[code]) return { kind: 'warning', title: CODE_MESSAGES[code] };
  return { kind: 'danger', title: (typeof body?.title === 'string' && body.title) || MESSAGES.failed };
}

/**
 * The loaded view as a screen state: loading, forbidden (not a platform administrator), refused (own account,
 * not a regular user, missing account), error, or ready. Only the server's answer decides; route values never do.
 */
function describeViewState({ loading, result }) {
  if (loading && !result) return { kind: 'loading', title: MESSAGES.loading };
  if (!result) return { kind: 'loading', title: MESSAGES.loading };
  if (result.ok) return { kind: 'ready', view: describeAdminView(result.value) };
  if (result.unauthorized) return { kind: 'unauthorized' };
  if (result.forbidden) return { kind: 'forbidden', title: MESSAGES.forbidden };
  if (result.refused) return { kind: 'refused', title: result.title };
  if (result.unavailable) return { kind: 'error', title: MESSAGES.unavailable, retry: true };
  return { kind: 'error', title: result.title || MESSAGES.loadFailed, retry: true };
}

/** Turns the raw GET result into { ok, value } or a classified failure for describeViewState. */
function readViewResult(result) {
  const { status, body } = result || {};
  if (status === 200) {
    const value = pickAdminView(body);
    return value ? { ok: true, value } : { ok: false, title: MESSAGES.loadFailed };
  }
  const outcome = describeAdminSubscriptionResult(result, 'view');
  if (outcome.unauthorized) return { ok: false, unauthorized: true };
  if (outcome.forbidden) return { ok: false, forbidden: true };
  if (status === 503) return { ok: false, unavailable: true };
  const code = problemCode(body);
  if (status === 403 || status === 404 || code === 'user_not_found') return { ok: false, refused: true, title: outcome.title };
  return { ok: false, title: outcome.title };
}

module.exports = {
  ADMIN_SUBSCRIPTION_MESSAGES: MESSAGES,
  REASON_MAX,
  validateReason,
  canManageSubscription,
  adminSubscriptionPath,
  pickAdminChange,
  pickAdminView,
  describeAdminView,
  describeAdminSubscriptionResult,
  describeViewState,
  readViewResult,
  formatDate,
};
