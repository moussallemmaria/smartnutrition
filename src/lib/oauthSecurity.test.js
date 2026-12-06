/**
 * Security regression tests for OAuth remediation.
 * Asserts corrected behavior (authenticated linking, logout Bearer, readiness gates).
 */

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const { parseOAuthCallback } = require('./oauthCallback');
const { validateOAuthState, createPkcePair, defaultRandomValues } = require('./oauthPkce');
const { buildAuthorizeUrl, describeProviderReadiness, canShowOAuthButtons } = require('./oauthProviders');
const {
  assertLinkPreservesUserId,
  canUnlinkIdentity,
  linkingRequiresAuthenticatedUser,
} = require('./oauthLinking');
const { beginOAuthRequest, beginLinkOAuthMaterial } = require('./oauthFlow');

const repoRoot = path.join(__dirname, '..', '..');

const serverReady = {
  manualLinkingPolicyReady: true,
  google: { signInAvailable: true, linkAvailable: true },
};


const envReady = {
  EXPO_PUBLIC_SUPABASE_URL: 'https://example.supabase.co',
  EXPO_PUBLIC_API_URL: 'https://api.example.com',
};

test('sign-in authorize URL stays on public /authorize; link material does not build it', async () => {
  const url = buildAuthorizeUrl({
    projectUrl: 'https://example.supabase.co',
    provider: 'google',
    redirectUri: 'smartnutrition://auth/callback',
    codeChallenge: 'challenge-value',
    state: 'state-value-long-enough-xx',
  });
  assert.ok(url.includes('/auth/v1/authorize'));
  assert.equal(url.includes('/user/identities'), false);

  const blocked = await beginOAuthRequest({
    provider: 'google',
    mode: 'link',
    expectedUserId: 'u1',
    env: envReady,
    serverReadiness: serverReady,
  });
  assert.equal(blocked.ok, false);
  assert.equal(blocked.reason, 'use-link-start');
});

test('authenticated link path uses identities authorize API on backend and client', () => {
  const client = fs.readFileSync(path.join(repoRoot, 'src/lib/oauthClient.js'), 'utf8');
  const service = fs.readFileSync(path.join(repoRoot, 'Auth/SupabaseAuthService.cs'), 'utf8');
  const authApi = fs.readFileSync(path.join(repoRoot, 'src/api/auth.js'), 'utf8');
  assert.match(client, /startOAuthLink/);
  assert.match(client, /claimPendingOAuth/);
  assert.match(client, /revokeSession/);
  assert.match(authApi, /\/api\/auth\/oauth\/link\/start/);
  assert.equal(/\/api\/auth\/oauth\/id-token/.test(authApi), false);
  assert.match(service, /user\/identities\/authorize/);
  assert.match(service, /StartLinkIdentityAsync/);
  assert.match(service, /skip_http_redirect/);
  assert.equal(/grant_type=id_token/.test(service), false);
});


test('oauth/exchange request contract has no client-supplied user id', () => {
  const dtos = fs.readFileSync(path.join(repoRoot, 'Models/Auth/AuthDtos.cs'), 'utf8');
  const exchangeBlock = dtos.slice(
    dtos.indexOf('class OAuthExchangeRequest'),
    dtos.indexOf('class OAuthExchangeRequest') + 800,
  );
  assert.match(exchangeBlock, /Code/);
  assert.match(exchangeBlock, /CodeVerifier/);
  assert.doesNotMatch(exchangeBlock, /UserId|user_id/);
});

test('provider readiness ignores project URL alone', () => {
  const urlOnly = describeProviderReadiness(envReady, null);
  assert.equal(urlOnly.google.available, false);
  assert.equal(urlOnly.apple, undefined);
  assert.equal(canShowOAuthButtons(urlOnly), false);

  const ready = describeProviderReadiness(envReady, serverReady);
  assert.equal(ready.google.available, true);
  assert.equal(ready.google.linkAvailable, true);
  assert.equal(ready.policyReady, true);
});

test('link material requires policy-ready server flags and expected user', async () => {
  const missingUser = await beginLinkOAuthMaterial({
    provider: 'google',
    expectedUserId: null,
    env: envReady,
    serverReadiness: serverReady,
  });
  assert.equal(missingUser.ok, false);

  const noPolicy = await beginLinkOAuthMaterial({
    provider: 'google',
    expectedUserId: 'u1',
    env: envReady,
    serverReadiness: {
      manualLinkingPolicyReady: false,
      google: { signInAvailable: true, linkAvailable: false },
    },
  });
  assert.equal(noPolicy.ok, false);
  assert.equal(noPolicy.reason, 'link-unavailable');

  const ok = await beginLinkOAuthMaterial({
    provider: 'google',
    expectedUserId: 'u1',
    env: envReady,
    serverReadiness: serverReady,
  });
  assert.equal(ok.ok, true);
  assert.equal(ok.mode, 'link');
  assert.ok(ok.codeChallenge);
});

test('assertLinkPreservesUserId rejects any id change without merge', () => {
  const changed = assertLinkPreservesUserId(
    'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee',
    'ffffffff-1111-4222-8333-444444444444',
  );
  assert.equal(changed.ok, false);
  assert.equal(changed.mergeAttempted, false);
});

test('linkingRequiresAuthenticatedUser demands access token and user id', () => {
  assert.equal(linkingRequiresAuthenticatedUser(null), false);
  assert.equal(
    linkingRequiresAuthenticatedUser({ accessToken: 'x', user: { id: 'u1' } }),
    true,
  );
});

test('callback rejects token dumps and state mismatch', () => {
  const tokens = parseOAuthCallback(
    'smartnutrition://auth/callback?code=abc&access_token=leak&state=state-value-long-enough',
    { expectedState: 'state-value-long-enough' },
  );
  assert.equal(tokens.reason, 'tokens-in-callback-rejected');
  assert.equal(
    validateOAuthState('abcdefghijklmnop', 'ABCDEFGHIJKLMNOP').ok,
    false,
  );
});

test('PKCE refuses Math.random fallback and uses secure randomness', async () => {
  const source = fs.readFileSync(path.join(repoRoot, 'src/lib/oauthPkce.js'), 'utf8');
  assert.equal(/Math\.random\s*\(/.test(source), false);
  assert.match(source, /Secure randomness is unavailable/);
  const pair = await createPkcePair({
    randomValues: (n) => Uint8Array.from({ length: n }, (_, i) => (i * 17) % 256),
  });
  assert.equal(pair.method, 'S256');
  const bytes = defaultRandomValues(16);
  assert.equal(bytes.length, 16);
});

test('cannot unlink the only usable auth method', () => {
  const only = [{ id: '1', provider: 'email' }];
  assert.equal(canUnlinkIdentity(only, '1').reason, 'only-usable-method');
});

test('sign-out service attaches Bearer access token', () => {
  const service = fs.readFileSync(path.join(repoRoot, 'Auth/SupabaseAuthService.cs'), 'utf8');
  const marker = 'public async Task<SignOutOutcome> SignOutAsync';
  const signOutStart = service.indexOf(marker);
  assert.ok(signOutStart >= 0);
  const signOutEnd = service.indexOf('public async Task<(AuthIdentitiesResponse?', signOutStart);
  const block = service.slice(signOutStart, signOutEnd);
  assert.match(block, /AuthenticationHeaderValue\("Bearer"/);
  assert.match(block, /RemoteRevoked = true/);
  assert.match(block, /RemoteRevoked = false/);
});

test('auth callback route strips token-like query keys and handles alreadyHandled', () => {
  const callback = fs.readFileSync(path.join(repoRoot, 'src/app/auth/callback.js'), 'utf8');
  assert.match(callback, /\/token\/i\.test\(key\)/);
  assert.match(callback, /alreadyHandled/);
});

test('expo-web-browser plugin is registered via app.json and spread by app.config.js', () => {
  const appJson = JSON.parse(fs.readFileSync(path.join(repoRoot, 'app.json'), 'utf8'));
  const appConfig = fs.readFileSync(path.join(repoRoot, 'app.config.js'), 'utf8');
  assert.ok(appJson.expo.plugins.includes('expo-web-browser'));
  assert.match(appConfig, /\.\.\.appJson\.expo/);
});
