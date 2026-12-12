/**
 * Password sign-in / sign-up failure wording (pure, testable in Node).
 *
 * "Invalid email or password" is used only when the server says the credentials were refused
 * (HTTP 401, code invalid_credentials). Server, configuration and Supabase-project problems get
 * their own messages so a setup mistake is never reported as a wrong password.
 */

const { resolveSupabaseProjectUrl } = require('./oauthProviders');

const INVALID_CREDENTIALS_TITLE =
  'Invalid email or password. If you created this account with Google, use Continue with Google.';

const MESSAGES = Object.freeze({
  invalid_credentials: { kind: 'danger', title: INVALID_CREDENTIALS_TITLE },
  email_not_confirmed: { kind: 'warning', title: 'Confirm your email address before signing in.' },
  account_disabled: { kind: 'warning', title: 'This account is disabled and cannot sign in.' },
  supabase_project_mismatch: {
    kind: 'warning',
    title:
      'This app and the server are set up for different Supabase projects, so sign-in was stopped. ' +
      'Restart the app and the API with the same environment.',
  },
  auth_server_misconfigured: {
    kind: 'warning',
    title:
      'Sign-in is not set up correctly on the server. This is not a problem with your email or password.',
  },
  auth_not_configured: { kind: 'warning', title: 'Sign-in is not configured on the server.' },
  auth_unavailable: {
    kind: 'warning',
    title: 'Sign-in could not reach the authentication service. Try again shortly.',
  },
  rate_limited: { kind: 'warning', title: 'Too many attempts. Try again later.' },
  auth_rejected: { kind: 'danger', title: 'Sign in could not be completed.' },
});

/** The Supabase project URL this app build targets, or null when not configured. */
function expectedSupabaseProjectUrl(env = {}) {
  return resolveSupabaseProjectUrl(env);
}

function problemCode(body) {
  const code = body?.code ?? body?.Code;
  return typeof code === 'string' && code ? code : null;
}

/**
 * Maps a failed /api/auth/signin (or signup) HTTP response to { title, kind, reason }.
 * `reason` is the server code when present, otherwise derived from the status.
 */
function describeAuthHttpFailure(status, body, { operation = 'sign-in' } = {}) {
  const code = problemCode(body);
  const serverTitle = typeof body?.title === 'string' && body.title ? body.title : null;
  if (code && MESSAGES[code]) {
    // Prefer the server's wording (it may be more specific), but keep our kind.
    return { reason: code, kind: MESSAGES[code].kind, title: serverTitle || MESSAGES[code].title };
  }

  if (status === 401 && operation === 'sign-in') {
    return { reason: 'invalid_credentials', kind: 'danger', title: serverTitle || INVALID_CREDENTIALS_TITLE };
  }
  if (status === 403) {
    return {
      reason: 'forbidden',
      kind: 'warning',
      title: serverTitle || MESSAGES.email_not_confirmed.title,
    };
  }
  if (status === 409) {
    return { reason: 'conflict', kind: 'warning', title: serverTitle || MESSAGES.supabase_project_mismatch.title };
  }
  if (status === 429) return { reason: 'rate_limited', kind: 'warning', title: serverTitle || MESSAGES.rate_limited.title };
  if (status >= 500) {
    return {
      reason: 'server_error',
      kind: 'warning',
      title:
        serverTitle ||
        `The server could not complete ${operation === 'sign-up' ? 'sign up' : 'sign in'} (HTTP ${status}). ` +
          'This is not a problem with your email or password.',
    };
  }
  if (status === 404) {
    return {
      reason: 'not_found',
      kind: 'warning',
      title: 'The app reached a server without the sign-in endpoint. Check EXPO_PUBLIC_API_URL.',
    };
  }
  return {
    reason: 'rejected',
    kind: 'danger',
    title: serverTitle || `${operation === 'sign-up' ? 'Sign up' : 'Sign in'} could not be completed (HTTP ${status}).`,
  };
}

module.exports = {
  INVALID_CREDENTIALS_TITLE,
  expectedSupabaseProjectUrl,
  describeAuthHttpFailure,
};
