const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  describeProviderReadiness,
  buildAuthorizeUrl,
  canShowOAuthButtons,
  resolveSupabaseProjectUrl,
  supabaseAuthCallbackUri,
  GOOGLE_UNAVAILABLE_REASONS,
  projectRefFromUrl,
} = require('./oauthProviders');

const repoRoot = path.resolve(__dirname, '../..');

const env = {
  EXPO_PUBLIC_API_URL: 'http://192.168.1.2:5228',
  EXPO_PUBLIC_SUPABASE_URL: 'https://example.supabase.co',
};

test('provider buttons stay unavailable without server readiness', () => {
  const readiness = describeProviderReadiness(env, null);
  assert.equal(readiness.configured, false);
  assert.equal(canShowOAuthButtons(readiness), false);
  assert.equal(readiness.google.available, false);
  assert.match(readiness.google.unavailableReason || '', /not available from the API right now/i);
});

test('shared project with the Google provider off explains the real cause', () => {
  const readiness = describeProviderReadiness(
    { EXPO_PUBLIC_API_URL: 'http://192.168.10.45:5228', EXPO_PUBLIC_SUPABASE_URL: 'https://punnhqbwgvprdjrvtwpf.supabase.co' },
    {
      manualLinkingPolicyReady: false,
      supabaseProjectUrl: 'https://punnhqbwgvprdjrvtwpf.supabase.co',
      google: { signInAvailable: false, linkAvailable: false, providerEnabled: false, unavailableReason: 'provider_disabled' },
    },
  );
  assert.equal(readiness.google.available, false);
  assert.equal(canShowOAuthButtons(readiness), false);
  const reason = readiness.google.unavailableReason;
  assert.match(reason, /not enabled for Supabase project punnhqbwgvprdjrvtwpf/);
  assert.match(reason, /Supabase Dashboard/);
  assert.match(reason, /Email and password still work/);
  // The old advice pointed at local flags, which cannot fix a disabled provider.
  assert.equal(/User Secrets|Fr060Isolated|GoogleEnabled=false;/.test(reason), false);
});

test('each server reason code maps to its own explanation', () => {
  const base = { EXPO_PUBLIC_API_URL: 'http://192.168.10.45:5228' };
  const reasonFor = (code) => describeProviderReadiness(base, {
    supabaseProjectUrl: 'https://punnhqbwgvprdjrvtwpf.supabase.co',
    google: { signInAvailable: false, linkAvailable: false, unavailableReason: code },
  }).google;
  assert.match(reasonFor(GOOGLE_UNAVAILABLE_REASONS.disabledByConfig).unavailableReason, /switched off on this API/);
  assert.match(reasonFor(GOOGLE_UNAVAILABLE_REASONS.providerStatusUnknown).unavailableReason, /could not be confirmed with Supabase project punnhqbwgvprdjrvtwpf/);
  assert.match(reasonFor(GOOGLE_UNAVAILABLE_REASONS.authNotConfigured).unavailableReason, /needs Supabase Auth settings/);
  assert.match(reasonFor(GOOGLE_UNAVAILABLE_REASONS.providerDisabled).linkUnavailableReason, /Google linking is not enabled/);
});

test('project ref is read only from supabase.co URLs', () => {
  assert.equal(projectRefFromUrl('https://punnhqbwgvprdjrvtwpf.supabase.co'), 'punnhqbwgvprdjrvtwpf');
  assert.equal(projectRefFromUrl('https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1'), 'oyfkgluxjnflnppkijyb');
  assert.equal(projectRefFromUrl('https://example.com'), null);
  assert.equal(projectRefFromUrl(null), null);
});

test('missing API URL yields a configuration diagnostic instead of a silent hide', () => {
  const readiness = describeProviderReadiness(
    { EXPO_PUBLIC_SUPABASE_URL: 'https://oyfkgluxjnflnppkijyb.supabase.co' },
    { google: { signInAvailable: true, linkAvailable: true }, manualLinkingPolicyReady: true },
  );
  assert.equal(readiness.google.available, false);
  assert.match(readiness.google.unavailableReason || '', /EXPO_PUBLIC_API_URL|start-smartnutrition-dev/i);
});

test('Google button is available when server certifies Google and env is complete', () => {
  const readiness = describeProviderReadiness(env, {
    manualLinkingPolicyReady: true,
    supabaseProjectUrl: 'https://oyfkgluxjnflnppkijyb.supabase.co',
    google: { signInAvailable: true, linkAvailable: true },
  });
  assert.equal(readiness.google.available, true);
  assert.equal(readiness.google.unavailableReason, null);
  assert.equal(canShowOAuthButtons(readiness), true);
});

test('provider readiness requires server-certified flags, not URL alone', () => {
  const readiness = describeProviderReadiness(env, {
    manualLinkingPolicyReady: true,
    google: { signInAvailable: true, linkAvailable: true },
  });
  assert.equal(readiness.google.available, true);
  assert.equal(readiness.apple, undefined);
  assert.equal(canShowOAuthButtons(readiness), true);
  assert.equal(canShowOAuthButtons(readiness, 'link'), true);
  assert.equal(readiness.redirectUri, 'smartnutrition://auth/callback');
});

test('provider readiness uses server project URL when Expo Supabase env is missing', () => {
  const readiness = describeProviderReadiness(
    { EXPO_PUBLIC_API_URL: 'http://192.168.1.2:5257' },
    {
      manualLinkingPolicyReady: true,
      supabaseProjectUrl: 'https://oyfkgluxjnflnppkijyb.supabase.co',
      google: { signInAvailable: true, linkAvailable: true },
    },
  );
  assert.equal(readiness.projectUrl, 'https://oyfkgluxjnflnppkijyb.supabase.co');
  assert.equal(readiness.google.available, true);
  assert.equal(canShowOAuthButtons(readiness), true);
});

test('authorize URL includes PKCE challenge and never embeds tokens', () => {
  const url = buildAuthorizeUrl({
    projectUrl: 'https://example.supabase.co',
    provider: 'google',
    redirectUri: 'smartnutrition://auth/callback',
    codeChallenge: 'challenge',
    state: 'state-value',
  });
  assert.match(url, /provider=google/);
  assert.match(url, /code_challenge=challenge/);
  assert.match(url, /code_challenge_method=S256/);
  assert.equal(/access_token|refresh_token|service_role/i.test(url), false);
});

test('Apple provider is rejected by authorize URL builder', () => {
  assert.equal(
    buildAuthorizeUrl({
      projectUrl: 'https://example.supabase.co',
      provider: 'apple',
      redirectUri: 'smartnutrition://auth/callback',
      codeChallenge: 'challenge',
      state: 'state-value',
    }),
    null,
  );
});

test('Google authorize uses Supabase redirect_to app deep link, not Google redirect_uri', () => {
  const labProject = 'https://oyfkgluxjnflnppkijyb.supabase.co';
  const url = buildAuthorizeUrl({
    projectUrl: labProject,
    provider: 'google',
    redirectUri: 'smartnutrition://auth/callback',
    codeChallenge: 'challenge',
    state: 'state-value-long-enough',
  });
  const parsed = new URL(url);
  assert.equal(parsed.origin + parsed.pathname, `${labProject}/auth/v1/authorize`);
  assert.equal(parsed.searchParams.get('redirect_to'), 'smartnutrition://auth/callback');
  assert.equal(parsed.searchParams.has('redirect_uri'), false);
  assert.equal(
    supabaseAuthCallbackUri(labProject),
    'https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/callback',
  );
});

test('OAuthLab example and env templates use the authoritative lab project ref', () => {
  const labRef = 'oyfkgluxjnflnppkijyb';
  const obsolete = 'oyfklugxjnflnppkjiyb';
  const example = fs.readFileSync(path.join(repoRoot, 'appsettings.OAuthLab.example.json'), 'utf8');
  const envExample = fs.readFileSync(path.join(repoRoot, '.env.oauthlab.example'), 'utf8');
  assert.match(example, new RegExp(labRef));
  assert.match(envExample, new RegExp(labRef));
  assert.equal(example.includes(obsolete), false);
  assert.equal(envExample.includes(obsolete), false);
  assert.match(example, /smartnutrition:\/\/auth\/callback/);
  assert.equal(/AppleEnabled/.test(example), false);
});

test('project URL can be derived from auth issuer', () => {
  assert.equal(
    resolveSupabaseProjectUrl({
      EXPO_PUBLIC_SUPABASE_AUTH_ISSUER: 'https://example.supabase.co/auth/v1',
    }),
    'https://example.supabase.co',
  );
});

test('auth screens wire gated Google OAuth buttons and callback route exists', () => {
  const signIn = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');
  const signUp = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  const callback = fs.readFileSync(path.join(repoRoot, 'src/app/auth/callback.js'), 'utf8');
  const buttons = fs.readFileSync(path.join(repoRoot, 'src/components/AuthOAuthButtons.js'), 'utf8');
  assert.match(signIn, /AuthOAuthButtons/);
  assert.match(signUp, /AuthOAuthButtons/);
  assert.match(signIn, /refreshOAuthReadiness/);
  assert.match(callback, /completeOAuthCallback/);
  assert.match(callback, /saveSession/);
  assert.match(buttons, /linkAvailable/);
  assert.equal(/onApplePress|Continue with Apple/.test(buttons), false);
  assert.equal(/service_role|sb_secret/i.test(signIn), false);
});

test('email password auth API remains intact', () => {
  const auth = fs.readFileSync(path.join(repoRoot, 'src/api/auth.js'), 'utf8');
  assert.match(auth, /\/api\/auth\/signin/);
  assert.match(auth, /\/api\/auth\/signup/);
  assert.match(auth, /refreshToken/);
  assert.match(auth, /\/api\/auth\/oauth\/exchange/);
  assert.match(auth, /\/api\/auth\/oauth\/link\/start/);
  assert.match(auth, /\/api\/auth\/oauth\/readiness/);
  assert.match(auth, /\/api\/auth\/refresh/);
  assert.equal(/oauth\/id-token/.test(auth), false);
});
