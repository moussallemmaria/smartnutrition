/**
 * OAuth deep-link / redirect callback parsing for SmartNutrition.
 * Tokens must never be accepted from ordinary navigation params without exchange.
 */

const { validateOAuthState } = require('./oauthPkce');

const OAUTH_CALLBACK_PATH = '/auth/callback';
const OAUTH_REDIRECT_SCHEME = 'smartnutrition';

function oauthRedirectUri() {
  return `${OAUTH_REDIRECT_SCHEME}://${OAUTH_CALLBACK_PATH.replace(/^\//, '')}`;
}

function parseQueryString(search) {
  const params = {};
  const text = String(search || '').replace(/^\?/, '').replace(/^#/, '');
  if (!text) return params;
  for (const part of text.split('&')) {
    if (!part) continue;
    const [rawKey, ...rest] = part.split('=');
    const key = decodeURIComponent(rawKey || '');
    const value = decodeURIComponent(rest.join('=') || '');
    if (key) params[key] = value;
  }
  return params;
}

function extractParamsFromUrl(url) {
  if (!url || typeof url !== 'string') return {};
  try {
    const hashIndex = url.indexOf('#');
    const queryIndex = url.indexOf('?');
    let search = '';
    if (queryIndex >= 0) {
      search = url.slice(queryIndex + 1, hashIndex >= 0 ? hashIndex : undefined);
    }
    const query = parseQueryString(search);
    const hash = hashIndex >= 0 ? parseQueryString(url.slice(hashIndex + 1)) : {};
    return { ...hash, ...query };
  } catch {
    return {};
  }
}

/**
 * Classify an OAuth callback URL.
 * Success returns an authorization `code` only — never treats access_token as success
 * for the PKCE code flow (tokens belong in the secure exchange response).
 */
function parseOAuthCallback(url, { expectedState } = {}) {
  if (url == null || url === '') {
    return Object.freeze({
      ok: false,
      kind: 'cancelled',
      reason: 'empty-callback',
      code: null,
      state: null,
      error: null,
      errorDescription: null,
    });
  }

  if (typeof url !== 'string') {
    return Object.freeze({
      ok: false,
      kind: 'malformed',
      reason: 'non-string-callback',
      code: null,
      state: null,
      error: null,
      errorDescription: null,
    });
  }

  const lower = url.toLowerCase();
  if (
    lower.includes('error=access_denied')
    || lower.includes('error=user_cancelled')
    || lower === 'cancel'
    || lower.endsWith('#')
  ) {
    const params = extractParamsFromUrl(url);
    if (params.error === 'access_denied' || params.error === 'user_cancelled' || url === 'cancel') {
      return Object.freeze({
        ok: false,
        kind: 'cancelled',
        reason: params.error || 'user-cancelled',
        code: null,
        state: params.state || null,
        error: params.error || 'access_denied',
        errorDescription: params.error_description || params.errorDescription || null,
      });
    }
  }

  const params = extractParamsFromUrl(url);
  if (params.error) {
    const cancelled = params.error === 'access_denied' || params.error === 'user_cancelled';
    return Object.freeze({
      ok: false,
      kind: cancelled ? 'cancelled' : 'provider-error',
      reason: params.error,
      code: null,
      state: params.state || null,
      error: params.error,
      errorDescription: params.error_description || params.errorDescription || null,
    });
  }

  // Reject implicit-flow token dumps in the URL (security).
  if (params.access_token || params.refresh_token) {
    return Object.freeze({
      ok: false,
      kind: 'malformed',
      reason: 'tokens-in-callback-rejected',
      code: null,
      state: params.state || null,
      error: 'invalid_callback',
      errorDescription: 'Authorization callbacks must not include tokens.',
    });
  }

  if (!params.code) {
    return Object.freeze({
      ok: false,
      kind: 'malformed',
      reason: 'missing-code',
      code: null,
      state: params.state || null,
      error: null,
      errorDescription: null,
    });
  }

  // Supabase provider PKCE redirects with `code` (and sometimes flow_id) but does
  // not echo a custom `state` query param. CSRF is covered by single-use pending
  // material in SecureStore. When a state *is* returned, it must still match.
  if (expectedState != null && params.state) {
    const stateCheck = validateOAuthState(expectedState, params.state);
    if (!stateCheck.ok) {
      return Object.freeze({
        ok: false,
        kind: 'state-invalid',
        reason: stateCheck.reason,
        code: null,
        state: params.state || null,
        error: 'state_mismatch',
        errorDescription: 'OAuth state validation failed.',
      });
    }
  }

  return Object.freeze({
    ok: true,
    kind: 'success',
    reason: null,
    code: params.code,
    state: params.state || null,
    error: null,
    errorDescription: null,
  });
}

function describeOAuthCallbackFailure(result) {
  if (!result || result.ok) return null;
  if (result.kind === 'cancelled') {
    return { kind: 'warning', title: 'Sign-in was cancelled.' };
  }
  if (result.kind === 'state-invalid') {
    return { kind: 'danger', title: 'Sign-in could not be verified. Try again.' };
  }
  if (result.kind === 'provider-error') {
    return {
      kind: 'danger',
      title: result.errorDescription || 'The identity provider returned an error.',
    };
  }
  return { kind: 'danger', title: 'Sign-in callback was incomplete. Try again.' };
}

module.exports = {
  OAUTH_CALLBACK_PATH,
  OAUTH_REDIRECT_SCHEME,
  oauthRedirectUri,
  parseOAuthCallback,
  describeOAuthCallbackFailure,
  extractParamsFromUrl,
};
