const test = require('node:test');
const assert = require('node:assert/strict');
const {
  parseOAuthCallback,
  describeOAuthCallbackFailure,
  oauthRedirectUri,
} = require('./oauthCallback');

test('oauth redirect uses smartnutrition scheme', () => {
  assert.equal(oauthRedirectUri(), 'smartnutrition://auth/callback');
});

test('callback success returns authorization code only', () => {
  const result = parseOAuthCallback('smartnutrition://auth/callback?code=abc123&state=state-value-long-enough', {
    expectedState: 'state-value-long-enough',
  });
  assert.equal(result.ok, true);
  assert.equal(result.code, 'abc123');
  assert.equal(result.kind, 'success');
});

test('Supabase PKCE callback with code and no state succeeds when pending state exists', () => {
  // Supabase does not echo custom state on redirect_to; pending SecureStore is CSRF.
  const result = parseOAuthCallback('smartnutrition://auth/callback?code=supabase-auth-code', {
    expectedState: 'pending-state-value-long',
  });
  assert.equal(result.ok, true);
  assert.equal(result.code, 'supabase-auth-code');
  assert.equal(describeOAuthCallbackFailure(result), null);
});

test('callback cancels on access_denied', () => {
  const result = parseOAuthCallback(
    'smartnutrition://auth/callback?error=access_denied&error_description=User%20cancelled',
  );
  assert.equal(result.ok, false);
  assert.equal(result.kind, 'cancelled');
  assert.equal(describeOAuthCallbackFailure(result).kind, 'warning');
});

test('callback rejects tokens in the URL', () => {
  const result = parseOAuthCallback(
    'smartnutrition://auth/callback#access_token=secret&refresh_token=also-secret&state=state-value-long-enough',
    { expectedState: 'state-value-long-enough' },
  );
  assert.equal(result.ok, false);
  assert.equal(result.kind, 'malformed');
  assert.equal(result.reason, 'tokens-in-callback-rejected');
});

test('callback rejects state mismatch when state is present', () => {
  const result = parseOAuthCallback('smartnutrition://auth/callback?code=abc&state=wrong-state-value-xx', {
    expectedState: 'expected-state-value-xx',
  });
  assert.equal(result.ok, false);
  assert.equal(result.kind, 'state-invalid');
  assert.equal(describeOAuthCallbackFailure(result).title, 'Sign-in could not be verified. Try again.');
});

test('empty callback is cancelled', () => {
  assert.equal(parseOAuthCallback('').kind, 'cancelled');
  assert.equal(parseOAuthCallback(null).kind, 'cancelled');
});
