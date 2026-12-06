const test = require('node:test');
const assert = require('node:assert/strict');
const {
  normalizeIdentities,
  countUsableAuthMethods,
  canUnlinkIdentity,
  mapLinkFailure,
  assertLinkPreservesUserId,
  linkingRequiresAuthenticatedUser,
} = require('./oauthLinking');

const identities = [
  { id: '1', provider: 'email', identity_data: { email: 'a@example.com' } },
  { identity_id: '2', provider: 'google', identity_data: { email: 'a@example.com' } },
];

test('normalize and count usable auth methods', () => {
  const rows = normalizeIdentities(identities);
  assert.equal(rows.length, 2);
  assert.equal(countUsableAuthMethods(rows), 2);
  assert.equal(countUsableAuthMethods([{ provider: 'google', id: 'g' }]), 1);
});

test('cannot unlink the only usable authentication method', () => {
  const onlyGoogle = normalizeIdentities([{ id: 'g1', provider: 'google' }]);
  assert.equal(canUnlinkIdentity(onlyGoogle, 'g1').ok, false);
  assert.equal(canUnlinkIdentity(onlyGoogle, 'g1').reason, 'only-usable-method');

  const both = normalizeIdentities(identities);
  assert.equal(canUnlinkIdentity(both, '2').ok, true);
});

test('legacy Apple identities still count as a usable method for unlink safety', () => {
  const legacyAppleOnly = normalizeIdentities([{ id: 'a1', provider: 'apple' }]);
  assert.equal(countUsableAuthMethods(legacyAppleOnly), 1);
  assert.equal(canUnlinkIdentity(legacyAppleOnly, 'a1').reason, 'only-usable-method');

  const applePlusEmail = normalizeIdentities([
    { id: 'a1', provider: 'apple' },
    { id: 'e1', provider: 'email' },
  ]);
  assert.equal(countUsableAuthMethods(applePlusEmail), 2);
  assert.equal(canUnlinkIdentity(applePlusEmail, 'a1').ok, true);
});

test('identity already linked elsewhere is detected without merge', () => {
  const mapped = mapLinkFailure('identity_already_exists', 'Identity is already linked');
  assert.equal(mapped.kind, 'identity-elsewhere');
  assert.equal(mapped.mergeAttempted, false);
});

test('link flow refuses user id changes and never merges', () => {
  assert.equal(assertLinkPreservesUserId('aaa', 'aaa').ok, true);
  const changed = assertLinkPreservesUserId('aaa', 'bbb');
  assert.equal(changed.ok, false);
  assert.equal(changed.reason, 'user-id-changed');
  assert.equal(changed.mergeAttempted, false);
});

test('linking requires an authenticated session user', () => {
  assert.equal(linkingRequiresAuthenticatedUser(null), false);
  assert.equal(linkingRequiresAuthenticatedUser({ accessToken: 'x', user: { id: '1' } }), true);
});
