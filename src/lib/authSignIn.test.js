'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  isAuthenticationFailureStatus,
  isConnectionFailureResult,
  resolveClientApiBaseUrl,
} = require('./apiConfig');

const repoRoot = path.resolve(__dirname, '../..');

test('normalizeAuthEmail trims and lowercases consistently', () => {
  const source = fs.readFileSync(path.join(repoRoot, 'src/validation.js'), 'utf8');
  assert.match(source, /export function normalizeAuthEmail/);
  assert.match(source, /trim\(\)\.toLowerCase\(\)/);
  const signIn = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');
  const signUp = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  assert.match(signIn, /normalizeAuthEmail\(email\)/);
  assert.match(signUp, /normalizeAuthEmail\(email\)/);
});

test('login request uses /api/auth/signin against the configured Expo API URL', () => {
  const auth = fs.readFileSync(path.join(repoRoot, 'src/api/auth.js'), 'utf8');
  assert.match(auth, /request\('\/api\/auth\/signin'/);
  const resolved = resolveClientApiBaseUrl({
    envName: 'development',
    expoPublicApiUrl: 'http://192.168.10.45:5228',
    isDev: true,
    platform: 'ios',
  });
  assert.equal(resolved.ok, true);
  assert.equal(resolved.url, 'http://192.168.10.45:5228');
});

test('invalid credentials remain auth failures; config failures are not auth', () => {
  assert.equal(isAuthenticationFailureStatus(401), true);
  assert.equal(isAuthenticationFailureStatus(403), true);
  assert.equal(isAuthenticationFailureStatus(503), false);
  assert.equal(isAuthenticationFailureStatus(200), false);
  assert.equal(isConnectionFailureResult({ status: 0, networkError: 'down' }), true);
  assert.equal(isConnectionFailureResult({ status: 401, networkError: null }), false);

  const http = fs.readFileSync(path.join(repoRoot, 'src/api/http.js'), 'utf8');
  assert.match(http, /failureKind:\s*isAuthenticationFailureStatus\(status\) \? 'auth' : 'http'/);
  assert.match(http, /failureKind:\s*'connection'/);
  assert.match(http, /status === 503 \? 'warning'/);
});

test('signIn maps failures through authFailure, sends the project URL, preserves failureKind', () => {
  const auth = fs.readFileSync(path.join(repoRoot, 'src/api/auth.js'), 'utf8');
  assert.match(auth, /describeAuthHttpFailure\(status, body, \{ operation: 'sign-in' \}\)/);
  assert.match(auth, /body: withProject\(\{ email, password \}\)/);
  assert.match(auth, /networkFailure/);
  assert.match(auth, /\.\.\.failure/);
  // Behaviour of the wording itself is covered in authFailure.test.js.
  const { describeAuthHttpFailure } = require('./authFailure');
  assert.match(describeAuthHttpFailure(401, null).title, /Invalid email or password/);
});

test('startup script defaults Development and keeps Fr060Isolated explicit', () => {
  const script = fs.readFileSync(
    path.join(repoRoot, 'Scripts/start-smartnutrition-dev.ps1'),
    'utf8',
  );
  assert.match(script, /AspNetEnvironment/);
  assert.match(script, /Fr060Isolated/);
  assert.match(script, /ASPNETCORE_ENVIRONMENT = \$AspNetEnvironment/);
  assert.match(script, /dotnet exec/);
  assert.match(script, /Test-ApiAuthAlignment/);
  assert.match(script, /sharedRef/);
  assert.match(script, /\$AspNetEnvironment = 'Development'/);
  assert.match(script, /Refusing to write isolated Supabase URLs while starting Development/);
  assert.match(script, /GoogleSignInAvailable/);
});

test('sign-in screen still wires email/password after UI redesign', () => {
  const signIn = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');
  assert.match(signIn, /AuthPrimaryButton/);
  assert.match(signIn, /AuthTextField/);
  assert.match(signIn, /AUTH_COPY\.signIn/);
  assert.match(signIn, /AuthOAuthButtons/);
  assert.match(signIn, /AuthOAuthUnavailableNote/);
});

test('sign-up surfaces email confirmation when Auth returns 202 without a session', () => {
  const auth = fs.readFileSync(path.join(repoRoot, 'src/api/auth.js'), 'utf8');
  assert.match(auth, /requiresEmailConfirmation/);
  assert.match(auth, /status === 202/);
  const signUp = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  assert.match(signUp, /confirmEmailBody|requiresEmailConfirmation/);
  assert.match(signUp, /AUTH_ROUTES\.signIn/);
});

test('startup and env helpers keep isolated Auth distinct from shared Auth', () => {
  const {
    ISOLATED_SUPABASE_PROJECT_REF,
    SHARED_SUPABASE_PROJECT_REF,
    resolveDevAspNetEnvironment,
    resolveSupabasePublicEnvForStartup,
    isIsolatedSupabaseProjectUrl,
  } = require('../../Scripts/api-env');
  assert.equal(ISOLATED_SUPABASE_PROJECT_REF, 'oyfkgluxjnflnppkijyb');
  assert.equal(SHARED_SUPABASE_PROJECT_REF, 'punnhqbwgvprdjrvtwpf');
  assert.equal(resolveDevAspNetEnvironment({ hasFr060IsolatedAppsettings: true }), 'Development');
  assert.equal(
    resolveDevAspNetEnvironment({ explicit: 'Fr060Isolated', hasFr060IsolatedAppsettings: true }),
    'Fr060Isolated',
  );
  const isolated = resolveSupabasePublicEnvForStartup({
    aspNetEnvironment: 'Fr060Isolated',
    existingEnvText: 'EXPO_PUBLIC_SUPABASE_URL=https://punnhqbwgvprdjrvtwpf.supabase.co\n',
    fr060EnvText: 'EXPO_PUBLIC_SUPABASE_URL=https://oyfkgluxjnflnppkijyb.supabase.co\n',
  });
  assert.equal(isIsolatedSupabaseProjectUrl(isolated.supabaseUrl), true);
  const shared = resolveSupabasePublicEnvForStartup({
    aspNetEnvironment: 'Development',
    existingEnvText: 'EXPO_PUBLIC_SUPABASE_URL=https://oyfkgluxjnflnppkijyb.supabase.co\n',
  });
  assert.equal(shared.projectRef, SHARED_SUPABASE_PROJECT_REF);
});
