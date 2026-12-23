/**
 * Client OAuth start helpers (PKCE + authorize URL).
 * Sign-in uses public /auth/v1/authorize.
 * Linking must use authenticated /user/identities/authorize via the API.
 */

const { createOAuthState, createPkcePair, isValidPkceVerifier } = require('./oauthPkce');
const { oauthRedirectUri } = require('./oauthCallback');
const { buildAuthorizeUrl, describeProviderReadiness } = require('./oauthProviders');

const PENDING_OAUTH_KEY = 'smartnutrition.oauth.pending.v1';

function createPendingOAuthPayload({ provider, mode, expectedUserId }) {
  return Object.freeze({
    provider,
    mode: mode === 'link' ? 'link' : 'sign-in',
    expectedUserId: expectedUserId || null,
    createdAt: Date.now(),
  });
}

async function beginOAuthRequest({
  provider,
  mode = 'sign-in',
  expectedUserId = null,
  env = {},
  serverReadiness = null,
  prompt = null,
}) {
  const readiness = describeProviderReadiness(env, serverReadiness);
  if (provider !== 'google') {
    return Object.freeze({ ok: false, reason: 'unknown-provider', title: 'Unknown sign-in provider.' });
  }

  if (mode === 'link') {
    return Object.freeze({
      ok: false,
      reason: 'use-link-start',
      title: 'Identity linking must use the authenticated link-start API.',
    });
  }

  if (!readiness[provider]?.available) {
    return Object.freeze({
      ok: false,
      reason: 'provider-unavailable',
      title: readiness[provider]?.unavailableReason || 'This provider is unavailable.',
    });
  }

  if (!readiness.projectUrl) {
    return Object.freeze({
      ok: false,
      reason: 'not-configured',
      title: 'Provider sign-in is not configured.',
    });
  }

  let pkce;
  try {
    pkce = await createPkcePair();
  } catch {
    return Object.freeze({ ok: false, reason: 'pkce-failed', title: 'Could not start secure sign-in.' });
  }

  if (!isValidPkceVerifier(pkce.verifier)) {
    return Object.freeze({ ok: false, reason: 'pkce-failed', title: 'Could not start secure sign-in.' });
  }

  const state = createOAuthState();
  const redirectUri = oauthRedirectUri();
  const authorizeUrl = buildAuthorizeUrl({
    projectUrl: readiness.projectUrl,
    provider,
    redirectUri,
    codeChallenge: pkce.challenge,
    state,
    prompt,
  });

  if (!authorizeUrl) {
    return Object.freeze({ ok: false, reason: 'authorize-url', title: 'Could not start provider sign-in.' });
  }

  return Object.freeze({
    ok: true,
    provider,
    mode: 'sign-in',
    expectedUserId: null,
    redirectUri,
    state,
    codeVerifier: pkce.verifier,
    codeChallenge: pkce.challenge,
    authorizeUrl,
    pending: createPendingOAuthPayload({ provider, mode: 'sign-in', expectedUserId: null }),
  });
}

async function beginLinkOAuthMaterial({ provider, expectedUserId, env = {}, serverReadiness = null }) {
  const readiness = describeProviderReadiness(env, serverReadiness);
  if (provider !== 'google') {
    return Object.freeze({ ok: false, reason: 'unknown-provider', title: 'Unknown sign-in provider.' });
  }

  if (!expectedUserId) {
    return Object.freeze({
      ok: false,
      reason: 'link-requires-user',
      title: 'Sign in before linking Google.',
    });
  }

  if (!readiness[provider]?.linkAvailable) {
    return Object.freeze({
      ok: false,
      reason: 'link-unavailable',
      title:
        'Manual identity linking is not enabled for this environment yet. Ask an admin to configure Supabase Manual Linking and disable automatic email linking.',
    });
  }

  let pkce;
  try {
    pkce = await createPkcePair();
  } catch {
    return Object.freeze({ ok: false, reason: 'pkce-failed', title: 'Could not start secure linking.' });
  }

  if (!isValidPkceVerifier(pkce.verifier)) {
    return Object.freeze({ ok: false, reason: 'pkce-failed', title: 'Could not start secure linking.' });
  }

  const state = createOAuthState();
  const redirectUri = readiness.redirectUri || oauthRedirectUri();

  return Object.freeze({
    ok: true,
    provider,
    mode: 'link',
    expectedUserId,
    redirectUri,
    state,
    codeVerifier: pkce.verifier,
    codeChallenge: pkce.challenge,
    pending: createPendingOAuthPayload({ provider, mode: 'link', expectedUserId }),
  });
}

module.exports = {
  PENDING_OAUTH_KEY,
  createPendingOAuthPayload,
  beginOAuthRequest,
  beginLinkOAuthMaterial,
};
