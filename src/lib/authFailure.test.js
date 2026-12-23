'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const {
  INVALID_CREDENTIALS_TITLE,
  describeAuthHttpFailure,
  expectedSupabaseProjectUrl,
} = require('./authFailure');

// Only a credential refusal may say "Invalid email or password".
const INVALID = /Invalid email or password/;

test('401 invalid_credentials keeps the wrong-password message with the Google hint', () => {
  for (const body of [{ code: 'invalid_credentials', title: INVALID_CREDENTIALS_TITLE }, null, {}]) {
    const result = describeAuthHttpFailure(401, body);
    assert.equal(result.reason, 'invalid_credentials');
    assert.equal(result.kind, 'danger');
    assert.match(result.title, INVALID);
    assert.match(result.title, /Continue with Google/);
  }
});

test('server, configuration and project problems are never reported as a wrong password', () => {
  const cases = [
    [409, { code: 'supabase_project_mismatch', title: 'different Supabase projects' }, 'supabase_project_mismatch'],
    [409, null, 'conflict'],
    [503, { code: 'auth_server_misconfigured', title: 'not set up correctly' }, 'auth_server_misconfigured'],
    [503, { code: 'auth_unavailable' }, 'auth_unavailable'],
    [503, { code: 'auth_not_configured' }, 'auth_not_configured'],
    [503, null, 'server_error'],
    [500, null, 'server_error'],
    [502, { title: 'Bad gateway' }, 'server_error'],
    [404, null, 'not_found'],
    [429, null, 'rate_limited'],
    [403, { code: 'account_disabled', title: 'This account is disabled and cannot sign in.' }, 'account_disabled'],
    [403, { code: 'email_not_confirmed' }, 'email_not_confirmed'],
    [400, { code: 'auth_rejected', title: 'Sign in could not be completed.' }, 'auth_rejected'],
  ];
  for (const [status, body, reason] of cases) {
    const result = describeAuthHttpFailure(status, body);
    assert.equal(result.reason, reason, `${status} ${JSON.stringify(body)}`);
    assert.doesNotMatch(result.title, INVALID, `${status} ${reason}`);
  }
});

test('5xx says it is not a credentials problem; project mismatch says to restart both sides', () => {
  assert.match(describeAuthHttpFailure(503, null).title, /not a problem with your email or password/);
  assert.match(describeAuthHttpFailure(409, null).title, /different Supabase projects/);
  assert.equal(describeAuthHttpFailure(503, null).kind, 'warning');
});

test('server wording wins when the server sends a title', () => {
  assert.equal(
    describeAuthHttpFailure(403, { code: 'email_not_confirmed', title: 'Confirm it please.' }).title,
    'Confirm it please.',
  );
});

test('sign-up never uses the sign-in credential message', () => {
  const result = describeAuthHttpFailure(401, null, { operation: 'sign-up' });
  assert.doesNotMatch(result.title, INVALID);
  assert.match(describeAuthHttpFailure(500, null, { operation: 'sign-up' }).title, /sign up/);
});

test('expected project URL comes from the build environment, https only', () => {
  assert.equal(
    expectedSupabaseProjectUrl({ EXPO_PUBLIC_SUPABASE_URL: 'https://oyfkgluxjnflnppkijyb.supabase.co/' }),
    'https://oyfkgluxjnflnppkijyb.supabase.co',
  );
  assert.equal(
    expectedSupabaseProjectUrl({ supabaseAuthIssuer: 'https://abc.supabase.co/auth/v1' }),
    'https://abc.supabase.co',
  );
  assert.equal(expectedSupabaseProjectUrl({ EXPO_PUBLIC_SUPABASE_URL: 'http://insecure.example' }), null);
  assert.equal(expectedSupabaseProjectUrl({}), null);
});
