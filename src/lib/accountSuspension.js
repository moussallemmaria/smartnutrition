// FR-077 Part 6C2A. Suspended accounts (BR-108). The server refuses every protected request of a suspended account with
// 403 and code "account_suspended", except GET /api/account/status, which reports the caller's own status. Only the
// server decides: the app shows the suspended screen only when that endpoint confirms Suspended, and a network or
// server failure is never read as a suspension. Who suspended the account is never read or shown.

const SUSPENDED_CODE = 'account_suspended';
const ACCOUNT_STATUS_PATH = '/api/account/status';
const SUSPENDED_ROUTE = '/account-suspended';

const MESSAGES = Object.freeze({
  suspendedTitle: 'Your account is suspended',
  suspendedBody:
    'A SmartNutrition administrator has suspended this account, so its features are not available right now. ' +
    'Your information is kept and nothing has been deleted.',
  suspendedGuidance:
    'If you think this is a mistake, contact the SmartNutrition team. You can check again at any time, or sign out.',
  activeTitle: 'Your account is active',
  activeBody: 'Your account is not suspended. You can continue using SmartNutrition.',
  unavailableTitle: "We couldn't check your account status",
  unavailableBody: 'Check your connection and try again. Nothing about your account has changed.',
  noProfileTitle: 'Your account is not suspended',
  noProfileBody: 'Your profile is not set up yet. Continue to finish setting it up.',
});

// A response is a suspension refusal only when the server says so: HTTP 403 with the exact code.
// Network failures (status 0), timeouts, other 403s and malformed bodies are not.
function isAccountSuspendedResponse(result) {
  return Boolean(result)
    && !result.networkError
    && result.status === 403
    && result.body !== null
    && typeof result.body === 'object'
    && result.body.code === SUSPENDED_CODE;
}

function validIsoDate(value) {
  if (typeof value !== 'string' || !value) return null;
  const time = Date.parse(value);
  return Number.isFinite(time) ? new Date(time).toISOString() : null;
}

// Reads the response of GET /api/account/status. Only accountStatus and suspendedAt are taken; anything else
// (for example who suspended the account) is ignored, so it can never reach the screen.
// state: 'active' | 'suspended' | 'noProfile' | 'signedOut' | 'unavailable'.
function interpretAccountStatus(result) {
  if (!result || result.networkError || !Number.isInteger(result.status) || result.status === 0) {
    return { state: 'unavailable', retryAfterSeconds: null };
  }
  if (result.status === 401) return { state: 'signedOut' };
  if (result.status === 404) return { state: 'noProfile' };
  if (result.status === 200 && result.body && typeof result.body === 'object') {
    const status = result.body.accountStatus ?? result.body.AccountStatus;
    if (status === 'Suspended') {
      return { state: 'suspended', suspendedAt: validIsoDate(result.body.suspendedAt ?? result.body.SuspendedAt) };
    }
    if (status === 'Active') return { state: 'active' };
  }
  // 503, 5xx, unexpected values or bodies: unknown, never suspended.
  return { state: 'unavailable', retryAfterSeconds: result.retryAfterSeconds ?? null };
}

function formatSuspendedAt(iso, locale) {
  if (!iso) return null;
  try {
    return new Date(iso).toLocaleDateString(locale || undefined, { year: 'numeric', month: 'long', day: 'numeric' });
  } catch {
    return iso.slice(0, 10);
  }
}

// What the suspended-account screen shows for a status.
function accountStatusView(status, { locale } = {}) {
  switch (status?.state) {
    case 'suspended': {
      const since = formatSuspendedAt(status.suspendedAt, locale);
      return {
        key: 'suspended',
        title: MESSAGES.suspendedTitle,
        statusLabel: since ? `Status: Suspended since ${since}` : 'Status: Suspended',
        body: MESSAGES.suspendedBody,
        guidance: MESSAGES.suspendedGuidance,
        kind: 'warning',
        canContinue: false,
      };
    }
    case 'active':
      return { key: 'active', title: MESSAGES.activeTitle, statusLabel: 'Status: Active', body: MESSAGES.activeBody, guidance: null, kind: 'success', canContinue: true };
    case 'noProfile':
      return { key: 'noProfile', title: MESSAGES.noProfileTitle, statusLabel: null, body: MESSAGES.noProfileBody, guidance: null, kind: 'success', canContinue: true };
    case 'signedOut':
      return { key: 'signedOut', title: null, statusLabel: null, body: null, guidance: null, kind: null, canContinue: false };
    default:
      return { key: 'unavailable', title: MESSAGES.unavailableTitle, statusLabel: null, body: MESSAGES.unavailableBody, guidance: null, kind: 'warning', canContinue: false };
  }
}

// Notifies the app (the root layout) that the server refused a request because the account is suspended.
// Listeners must not throw into the request path.
const listeners = new Set();

function onAccountSuspended(listener) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

function reportIfAccountSuspended(path, result) {
  if (path === ACCOUNT_STATUS_PATH || !isAccountSuspendedResponse(result)) return false;
  for (const listener of [...listeners]) {
    try {
      listener({ path });
    } catch {
      // Navigation problems must never break the request that was refused.
    }
  }
  return true;
}

// The root layout opens the suspended screen once, not again while it is already showing.
function shouldOpenSuspendedScreen(pathname) {
  const path = typeof pathname === 'string' ? pathname.split('?')[0].replace(/\/+$/, '') : '';
  return path !== SUSPENDED_ROUTE;
}

function __resetAccountSuspensionListenersForTests() {
  listeners.clear();
}

module.exports = {
  ACCOUNT_STATUS_PATH,
  MESSAGES,
  SUSPENDED_CODE,
  SUSPENDED_ROUTE,
  accountStatusView,
  interpretAccountStatus,
  isAccountSuspendedResponse,
  onAccountSuspended,
  reportIfAccountSuspended,
  shouldOpenSuspendedScreen,
  __resetAccountSuspensionListenersForTests,
};
