/**
 * OAuth provider readiness and UI contracts.
 * Buttons must not appear functional when providers are unavailable.
 * Readiness is driven by server-certified flags — never by Supabase URL alone.
 * Supported social provider: Google only (Apple Sign-In removed from product scope).
 */

const { oauthRedirectUri } = require('./oauthCallback');

const OAUTH_PROVIDERS = Object.freeze({
  google: Object.freeze({
    id: 'google',
    label: 'Continue with Google',
    linkLabel: 'Link Google',
  }),
});

function trimUrl(value) {
  if (value == null) return null;
  const text = String(value).trim().replace(/\/+$/, '');
  return text || null;
}

function resolveSupabaseProjectUrl(env = {}) {
  const explicit = trimUrl(env.EXPO_PUBLIC_SUPABASE_URL || env.supabaseUrl);
  if (explicit && /^https:\/\//i.test(explicit)) return explicit;

  const issuer = trimUrl(env.EXPO_PUBLIC_SUPABASE_AUTH_ISSUER || env.supabaseAuthIssuer);
  if (issuer && /^https:\/\//i.test(issuer)) {
    return issuer.replace(/\/auth\/v1$/i, '');
  }
  return null;
}

/**
 * Redirect URI Google Cloud must authorize for Supabase-hosted Google OAuth.
 * The mobile app never sends this to Google directly — Supabase does after
 * /auth/v1/authorize. Do not confuse with the app deep link (redirect_to).
 */
function supabaseAuthCallbackUri(projectUrl) {
  const base = trimUrl(projectUrl);
  if (!base || !/^https:\/\//i.test(base)) return null;
  return `${base}/auth/v1/callback`;
}

function envFlagTrue(value) {
  if (value == null || value === '') return null;
  const text = String(value).trim().toLowerCase();
  if (['1', 'true', 'yes', 'on'].includes(text)) return true;
  if (['0', 'false', 'no', 'off'].includes(text)) return false;
  return null;
}

/**
 * Merge server readiness with optional local build flags.
 * Server flags are authoritative for provider + manual-linking policy.
 * Local EXPO_PUBLIC_OAUTH_GOOGLE_ENABLED=false can force-hide buttons in a build.
 */
function projectUrlFromServer(server) {
  if (!server || typeof server !== 'object') return null;
  return trimUrl(
    server.supabaseProjectUrl ||
      server.SupabaseProjectUrl ||
      server.supabaseUrl ||
      server.SupabaseUrl ||
      null,
  );
}

function describeProviderReadiness(env = {}, serverReadiness = null) {
  const server = serverReadiness && typeof serverReadiness === 'object' ? serverReadiness : null;
  // Prefer Expo env, but fall back to server issuer-derived project URL so Google
  // stays visible when start scripts rewrite .env without Supabase keys.
  const projectUrl = resolveSupabaseProjectUrl(env) || projectUrlFromServer(server);
  const redirectUri = oauthRedirectUri();
  const apiReady = Boolean(trimUrl(env.EXPO_PUBLIC_API_URL || env.apiUrl));

  const policyReady = Boolean(server?.manualLinkingPolicyReady ?? server?.ManualLinkingPolicyReady);
  const googleServerSignIn = Boolean(
    server?.google?.signInAvailable ?? server?.Google?.SignInAvailable ?? server?.Google?.signInAvailable,
  );
  const googleServerLink = Boolean(
    server?.google?.linkAvailable ?? server?.Google?.LinkAvailable ?? server?.Google?.linkAvailable,
  );

  const googleLocal = envFlagTrue(env.EXPO_PUBLIC_OAUTH_GOOGLE_ENABLED);

  const googleSignIn = googleServerSignIn && googleLocal !== false && apiReady && Boolean(projectUrl);
  const googleLink = googleServerLink && googleLocal !== false && apiReady && policyReady;

  return Object.freeze({
    configured: googleSignIn || googleLink,
    projectUrl,
    redirectUri,
    apiReady,
    policyReady,
    manualLinkingAssumedEnabled: policyReady,
    google: Object.freeze({
      id: 'google',
      available: googleSignIn,
      linkAvailable: googleLink,
      unavailableReason: googleSignIn
        ? null
        : 'Google sign-in is not enabled for this environment yet.',
    }),
  });
}

function buildAuthorizeUrl({
  projectUrl,
  provider,
  redirectUri,
  codeChallenge,
  state,
}) {
  const base = trimUrl(projectUrl);
  if (!base) return null;
  if (provider !== 'google') return null;
  if (!redirectUri || !codeChallenge || !state) return null;

  // Opens Supabase authorize — NOT Google directly.
  // redirect_to = final app deep link after Supabase finishes provider OAuth.
  // Google's redirect_uri is always {project}/auth/v1/callback (set by Supabase).
  const url = new URL(`${base}/auth/v1/authorize`);
  url.searchParams.set('provider', provider);
  url.searchParams.set('redirect_to', redirectUri);
  url.searchParams.set('code_challenge', codeChallenge);
  url.searchParams.set('code_challenge_method', 'S256');
  url.searchParams.set('state', state);
  return url.toString();
}

function canShowOAuthButtons(readiness, mode = 'sign-in') {
  if (!readiness) return false;
  if (mode === 'link') {
    return Boolean(readiness.google?.linkAvailable);
  }
  return Boolean(readiness.google?.available);
}

module.exports = {
  OAUTH_PROVIDERS,
  resolveSupabaseProjectUrl,
  supabaseAuthCallbackUri,
  describeProviderReadiness,
  buildAuthorizeUrl,
  canShowOAuthButtons,
};
