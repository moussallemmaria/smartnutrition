/**
 * Manual identity-linking rules for SmartNutrition.
 * Never merge accounts, transfer data, or change Supabase user IDs.
 */

/** Providers that count as a usable sign-in method (includes legacy apple for unlink safety). */
const LINKABLE_PROVIDERS = Object.freeze(['google', 'email']);
const USABLE_AUTH_PROVIDERS = Object.freeze(['google', 'email', 'apple']);

function normalizeIdentity(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const id = raw.id ?? raw.identity_id ?? raw.identityId ?? null;
  const provider = String(raw.provider || '').toLowerCase();
  if (!id || !provider) return null;
  return Object.freeze({
    id: String(id),
    provider,
    identityId: String(raw.identity_id ?? raw.identityId ?? id),
    email: raw.email ?? raw.identity_data?.email ?? raw.identityData?.email ?? null,
    createdAt: raw.created_at ?? raw.createdAt ?? null,
  });
}

function normalizeIdentities(list) {
  if (!Array.isArray(list)) return [];
  return list.map(normalizeIdentity).filter(Boolean);
}

function providersPresent(identities) {
  return new Set(normalizeIdentities(identities).map((row) => row.provider));
}

/**
 * Usable auth methods: email/password and/or OAuth providers.
 * Email counts if an email identity exists OR the account has email+password
 * (Supabase may list provider "email").
 */
function countUsableAuthMethods(identities, { hasPassword = false } = {}) {
  const providers = providersPresent(identities);
  let count = 0;
  if (providers.has('email') || hasPassword) count += 1;
  if (providers.has('google')) count += 1;
  // Count legacy Apple identities so unlink still requires another method.
  if (providers.has('apple')) count += 1;
  return count;
}

function canUnlinkIdentity(identities, identityId, options = {}) {
  const rows = normalizeIdentities(identities);
  const target = rows.find((row) => row.identityId === identityId || row.id === identityId);
  if (!target) {
    return Object.freeze({ ok: false, reason: 'identity-not-found' });
  }
  const usable = countUsableAuthMethods(rows, options);
  if (usable <= 1) {
    return Object.freeze({ ok: false, reason: 'only-usable-method' });
  }
  return Object.freeze({ ok: true, reason: null, identity: target });
}

function mapLinkFailure(errorCode, message) {
  const code = String(errorCode || '').toLowerCase();
  const text = String(message || '').toLowerCase();

  if (
    code.includes('identity_already_exists')
    || code.includes('user_already_exists')
    || text.includes('already been linked')
    || text.includes('already linked')
    || text.includes('identity is already linked')
  ) {
    return Object.freeze({
      kind: 'identity-elsewhere',
      title: 'That Google account is already linked to a different SmartNutrition user.',
      mergeAttempted: false,
    });
  }

  if (code.includes('manual_linking') || text.includes('manual linking')) {
    return Object.freeze({
      kind: 'manual-linking-disabled',
      title: 'Manual identity linking is not enabled on the Auth project yet.',
      mergeAttempted: false,
    });
  }

  if (code.includes('cancel') || text.includes('cancel')) {
    return Object.freeze({
      kind: 'cancelled',
      title: 'Linking was cancelled.',
      mergeAttempted: false,
    });
  }

  return Object.freeze({
    kind: 'failed',
    title: 'Identity linking could not be completed.',
    mergeAttempted: false,
  });
}

/**
 * After a link OAuth exchange, ensure the session user id did not change.
 * If it did, treat as a failed link and refuse any data merge.
 */
function assertLinkPreservesUserId(expectedUserId, sessionUserId) {
  const expected = String(expectedUserId || '').toLowerCase();
  const actual = String(sessionUserId || '').toLowerCase();
  if (!expected || !actual) {
    return Object.freeze({
      ok: false,
      reason: 'missing-user-id',
      mergeAttempted: false,
    });
  }
  if (expected !== actual) {
    return Object.freeze({
      ok: false,
      reason: 'user-id-changed',
      mergeAttempted: false,
      title:
        'Linking would have signed you into a different account. No data was merged. Stay on your original account.',
    });
  }
  return Object.freeze({ ok: true, reason: null, mergeAttempted: false });
}

function linkingRequiresAuthenticatedUser(session) {
  return Boolean(session?.accessToken && session?.user?.id);
}

module.exports = {
  LINKABLE_PROVIDERS,
  USABLE_AUTH_PROVIDERS,
  normalizeIdentity,
  normalizeIdentities,
  providersPresent,
  countUsableAuthMethods,
  canUnlinkIdentity,
  mapLinkFailure,
  assertLinkPreservesUserId,
  linkingRequiresAuthenticatedUser,
};
