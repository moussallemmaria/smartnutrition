const test = require('node:test');
const assert = require('node:assert/strict');
const {
  createPkcePair,
  createOAuthState,
  validateOAuthState,
  isValidPkceVerifier,
  sha256Base64Url,
} = require('./oauthPkce');

test('PKCE verifier and challenge are generated with S256', async () => {
  const pair = await createPkcePair({
    randomValues: (n) => Uint8Array.from({ length: n }, (_, i) => (i * 17 + 3) % 256),
  });
  assert.equal(pair.method, 'S256');
  assert.equal(isValidPkceVerifier(pair.verifier), true);
  assert.equal(pair.challenge, await sha256Base64Url(pair.verifier));
  assert.notEqual(pair.verifier, pair.challenge);
});

test('OAuth state validation rejects mismatch and short values', () => {
  const state = createOAuthState({
    randomValues: (n) => Uint8Array.from({ length: n }, () => 7),
  });
  assert.equal(validateOAuthState(state, state).ok, true);
  assert.equal(validateOAuthState(state, 'different-state-value-here').ok, false);
  assert.equal(validateOAuthState(state, 'short').reason, 'state-too-short');
  assert.equal(validateOAuthState(null, state).reason, 'missing-state');
});
