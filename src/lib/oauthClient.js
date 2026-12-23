import Constants from 'expo-constants';
import {
  exchangeOAuthCode,
  fetchOAuthReadiness,
  revokeSession,
  startOAuthLink,
} from '../api/auth';
import { describeOAuthCallbackFailure, oauthRedirectUri, parseOAuthCallback } from './oauthCallback';
import { beginLinkOAuthMaterial, beginOAuthRequest } from './oauthFlow';
import { assertLinkPreservesUserId, mapLinkFailure } from './oauthLinking';
import { claimPendingOAuth, clearPendingOAuth, savePendingOAuth } from './oauthPendingStore';
import { describeProviderReadiness } from './oauthProviders';

let cachedServerReadiness = null;
let readinessInFlight = null;

function readExpoEnv() {
  const extra = Constants.expoConfig?.extra ?? {};
  return {
    EXPO_PUBLIC_SUPABASE_URL:
      process.env.EXPO_PUBLIC_SUPABASE_URL || extra.supabaseUrl || null,
    EXPO_PUBLIC_SUPABASE_AUTH_ISSUER:
      process.env.EXPO_PUBLIC_SUPABASE_AUTH_ISSUER || extra.supabaseAuthIssuer || null,
    EXPO_PUBLIC_API_URL: process.env.EXPO_PUBLIC_API_URL || extra.apiUrl || null,
    EXPO_PUBLIC_OAUTH_GOOGLE_ENABLED: process.env.EXPO_PUBLIC_OAUTH_GOOGLE_ENABLED,
    apiUrl: process.env.EXPO_PUBLIC_API_URL || extra.apiUrl || null,
    supabaseUrl: process.env.EXPO_PUBLIC_SUPABASE_URL || extra.supabaseUrl || null,
    supabaseAuthIssuer:
      process.env.EXPO_PUBLIC_SUPABASE_AUTH_ISSUER || extra.supabaseAuthIssuer || null,
  };
}

export async function refreshOAuthReadiness({ force = false } = {}) {
  if (!force && cachedServerReadiness) {
    return describeProviderReadiness(readExpoEnv(), cachedServerReadiness);
  }
  if (!force && readinessInFlight) {
    await readinessInFlight;
    return describeProviderReadiness(readExpoEnv(), cachedServerReadiness);
  }

  readinessInFlight = (async () => {
    try {
      const result = await fetchOAuthReadiness();
      if (result.ok && result.readiness) {
        cachedServerReadiness = result.readiness;
      } else {
        cachedServerReadiness = {
          manualLinkingPolicyReady: false,
          google: { signInAvailable: false, linkAvailable: false },
        };
      }
    } catch {
      cachedServerReadiness = {
        manualLinkingPolicyReady: false,
        google: { signInAvailable: false, linkAvailable: false },
      };
    } finally {
      readinessInFlight = null;
    }
  })();

  await readinessInFlight;
  return describeProviderReadiness(readExpoEnv(), cachedServerReadiness);
}

export function getOAuthReadiness() {
  return describeProviderReadiness(readExpoEnv(), cachedServerReadiness);
}

async function loadWebBrowser() {
  return import('expo-web-browser');
}

async function openBrowser(authorizeUrl, redirectUri, openAuthSession) {
  if (openAuthSession) {
    return openAuthSession(authorizeUrl, redirectUri);
  }
  const WebBrowser = await loadWebBrowser();
  WebBrowser.maybeCompleteAuthSession?.();
  return WebBrowser.openAuthSessionAsync(authorizeUrl, redirectUri);
}

/**
 * Starts Google OAuth sign-in (not linking), opens the system browser,
 * exchanges the authorization code on the API, and returns a session.
 */
export async function runOAuthProvider({
  provider,
  mode = 'sign-in',
  expectedUserId = null,
  accessToken = null,
  openAuthSession = null,
}) {
  if (mode === 'link') {
    return runOAuthLink({
      provider,
      expectedUserId,
      accessToken,
      openAuthSession,
    });
  }

  const serverReadiness = cachedServerReadiness;
  const started = await beginOAuthRequest({
    provider,
    mode: 'sign-in',
    env: readExpoEnv(),
    serverReadiness,
  });

  if (!started.ok) {
    return {
      ok: false,
      kind: 'danger',
      title: started.title,
      cancelled: false,
      session: null,
    };
  }

  await savePendingOAuth({
    ...started.pending,
    state: started.state,
    codeVerifier: started.codeVerifier,
    redirectUri: started.redirectUri,
    provider: started.provider,
    mode: 'sign-in',
    expectedUserId: null,
  });

  let browserResult;
  try {
    browserResult = await openBrowser(started.authorizeUrl, started.redirectUri, openAuthSession);
  } catch {
    await clearPendingOAuth();
    return {
      ok: false,
      kind: 'danger',
      title: 'Could not open the sign-in browser. Install expo-web-browser and reload.',
      cancelled: false,
      session: null,
    };
  }

  if (browserResult?.type !== 'success' || !browserResult.url) {
    await clearPendingOAuth();
    return {
      ok: false,
      kind: 'warning',
      title: 'Sign-in was cancelled.',
      cancelled: true,
      session: null,
    };
  }

  return completeOAuthCallback(browserResult.url);
}

/**
 * FR-004: re-confirms the signed-in Google user before an account deletion
 * request. Same Supabase PKCE flow as sign-in; the authorize URL asks Google to
 * show the account chooser, and the exchanged session must belong to
 * expectedUserId (checked in completeOAuthCallback). The caller saves the
 * session; this never reads or stores a Google password.
 */
export async function runOAuthReauthentication({
  provider = 'google',
  expectedUserId,
  openAuthSession = null,
}) {
  if (!expectedUserId) {
    return { ok: false, kind: 'danger', title: 'Sign in again first.', cancelled: false, session: null };
  }

  const started = await beginOAuthRequest({
    provider,
    mode: 'sign-in',
    env: readExpoEnv(),
    serverReadiness: cachedServerReadiness,
    prompt: 'select_account',
  });

  if (!started.ok) {
    return { ok: false, kind: 'danger', title: started.title, cancelled: false, session: null };
  }

  await savePendingOAuth({
    ...started.pending,
    state: started.state,
    codeVerifier: started.codeVerifier,
    redirectUri: started.redirectUri,
    provider: started.provider,
    mode: 'reauth',
    expectedUserId,
  });

  let browserResult;
  try {
    browserResult = await openBrowser(started.authorizeUrl, started.redirectUri, openAuthSession);
  } catch {
    await clearPendingOAuth();
    return {
      ok: false,
      kind: 'danger',
      title: 'Could not open the Google sign-in browser.',
      cancelled: false,
      session: null,
    };
  }

  if (browserResult?.type !== 'success' || !browserResult.url) {
    await clearPendingOAuth();
    return { ok: false, kind: 'warning', title: 'Google confirmation was cancelled.', cancelled: true, session: null };
  }

  return completeOAuthCallback(browserResult.url);
}

/**
 * Authenticated manual Google identity linking via Supabase
 * GET /user/identities/authorize (proxied by POST /api/auth/oauth/link/start).
 */
export async function runOAuthLink({
  provider,
  expectedUserId,
  accessToken,
  openAuthSession = null,
}) {
  if (!accessToken || !expectedUserId) {
    return {
      ok: false,
      kind: 'danger',
      title: 'Sign in before linking Google.',
      cancelled: false,
      session: null,
    };
  }

  const material = await beginLinkOAuthMaterial({
    provider,
    expectedUserId,
    env: readExpoEnv(),
    serverReadiness: cachedServerReadiness,
  });

  if (!material.ok) {
    return {
      ok: false,
      kind: 'danger',
      title: material.title,
      cancelled: false,
      session: null,
    };
  }

  const started = await startOAuthLink({
    token: accessToken,
    provider: material.provider,
    codeChallenge: material.codeChallenge,
    codeChallengeMethod: 'S256',
    redirectUri: material.redirectUri,
  });

  if (!started.ok || !started.authorizeUrl) {
    const mapped = mapLinkFailure(started.title, started.title);
    return {
      ok: false,
      kind: 'danger',
      title: mapped.title || started.title || 'Identity linking could not be started.',
      cancelled: false,
      session: null,
      linkFailure: mapped,
    };
  }

  await savePendingOAuth({
    ...material.pending,
    state: material.state,
    codeVerifier: material.codeVerifier,
    redirectUri: material.redirectUri,
    provider: material.provider,
    mode: 'link',
    expectedUserId: material.expectedUserId,
  });

  let browserResult;
  try {
    browserResult = await openBrowser(started.authorizeUrl, material.redirectUri, openAuthSession);
  } catch {
    await clearPendingOAuth();
    return {
      ok: false,
      kind: 'danger',
      title: 'Could not open the linking browser. Install expo-web-browser and reload.',
      cancelled: false,
      session: null,
    };
  }

  if (browserResult?.type !== 'success' || !browserResult.url) {
    await clearPendingOAuth();
    return {
      ok: false,
      kind: 'warning',
      title: 'Linking was cancelled.',
      cancelled: true,
      session: null,
    };
  }

  return completeOAuthCallback(browserResult.url);
}

export async function completeOAuthCallback(url) {
  const pending = await claimPendingOAuth();
  if (!pending?.codeVerifier || !pending?.state) {
    return {
      ok: false,
      kind: 'danger',
      title: 'Sign-in expired. Try again.',
      cancelled: false,
      session: null,
      alreadyHandled: true,
    };
  }

  const parsed = parseOAuthCallback(url, { expectedState: pending.state });
  if (!parsed.ok) {
    const described = describeOAuthCallbackFailure(parsed);
    return {
      ok: false,
      kind: described?.kind || 'danger',
      title: described?.title || 'Sign-in could not be completed.',
      cancelled: parsed.kind === 'cancelled',
      session: null,
      errorCode: parsed.error,
    };
  }

  const exchanged = await exchangeOAuthCode({
    code: parsed.code,
    codeVerifier: pending.codeVerifier,
    redirectUri: pending.redirectUri || oauthRedirectUri(),
  });

  if (!exchanged.ok || !exchanged.session) {
    const mapped = mapLinkFailure(exchanged.title, exchanged.title);
    return {
      ok: false,
      kind: 'danger',
      title: mapped.title || exchanged.title || 'Provider sign-in could not be completed.',
      cancelled: false,
      session: null,
      linkFailure: mapped,
      conflict: exchanged.status === 409,
    };
  }

  // FR-004 re-authentication uses the same same-account guard as linking.
  if ((pending.mode === 'link' || pending.mode === 'reauth') && pending.expectedUserId) {
    const preserved = assertLinkPreservesUserId(pending.expectedUserId, exchanged.session.user?.id);
    if (!preserved.ok) {
      // Do not save the foreign session. Best-effort revoke it. Keep original local session.
      try {
        await revokeSession({
          accessToken: exchanged.session.accessToken,
          refreshToken: exchanged.session.refreshToken,
        });
      } catch {
        // Local original session remains.
      }
      return {
        ok: false,
        kind: 'danger',
        title: preserved.title || 'Linking was refused to protect your account.',
        cancelled: false,
        session: null,
        mergeAttempted: false,
        foreignSessionRevoked: true,
      };
    }
  }

  return {
    ok: true,
    kind: 'success',
    title: null,
    cancelled: false,
    session: exchanged.session,
    mode: pending.mode,
  };
}
