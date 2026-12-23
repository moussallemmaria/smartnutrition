// FR-004. Re-confirms who the user is before a deletion request is sent.
// Email/password accounts re-enter their password. Google-only accounts go
// through the existing Google OAuth (PKCE) flow again. Either way the server
// gets a freshly issued access token and still checks its iat itself
// (AccountDeletionController, 5-minute window); nothing here tells the server
// that confirmation succeeded. A Google password is never asked for or stored.

const NO_REQUEST = 'No deletion request was made.';

function providersOf(identities) {
  return new Set(
    (Array.isArray(identities) ? identities : [])
      .map((row) => String(row?.provider || '').toLowerCase())
      .filter(Boolean),
  );
}

// 'password' whenever the account has an email/password identity (or when the
// identities are unknown, which keeps the original behaviour); 'google' only
// for accounts whose sole known sign-in method is Google.
function deletionConfirmationMethod(identities) {
  const providers = providersOf(identities);
  if (providers.has('email')) return 'password';
  if (providers.has('google')) return 'google';
  return 'password';
}

// Reads the token subject only to compare accounts on this device. It is not
// an authorization decision: the server validates the token signature.
function tokenSubject(accessToken) {
  if (typeof accessToken !== 'string') return null;
  const parts = accessToken.split('.');
  if (parts.length < 2) return null;
  try {
    const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
    const padded = base64 + '='.repeat((4 - (base64.length % 4)) % 4);
    const json =
      typeof atob === 'function'
        ? decodeURIComponent(
            Array.from(atob(padded), (c) => `%${c.charCodeAt(0).toString(16).padStart(2, '0')}`).join(''),
          )
        : Buffer.from(padded, 'base64').toString('utf8');
    const sub = JSON.parse(json)?.sub;
    return typeof sub === 'string' && sub ? sub : null;
  } catch {
    return null;
  }
}

function sessionUserId(session) {
  return session?.user?.id || tokenSubject(session?.accessToken) || null;
}

function sameUser(a, b) {
  return Boolean(a && b) && String(a).toLowerCase() === String(b).toLowerCase();
}

/**
 * Re-authenticates, then (only then) sends the deletion request.
 * deps: { signIn, reauthenticateWithGoogle, revokeSession, saveSession, requestDeletion }
 * Returns { ok, requested, cancelled, notice, result }.
 */
async function confirmAndRequestDeletion({ method, email, password, expectedUserId, deps }) {
  const fail = (notice, extra = {}) => ({ ok: false, requested: false, cancelled: false, notice, ...extra });

  if (!expectedUserId) {
    return fail({ kind: 'danger', title: `Sign in again to confirm account deletion. ${NO_REQUEST}` });
  }

  let session = null;
  if (method === 'google') {
    let reauth;
    try {
      reauth = await deps.reauthenticateWithGoogle({ expectedUserId });
    } catch {
      reauth = null;
    }
    if (reauth?.cancelled) {
      return fail(
        { kind: 'warning', title: `Google confirmation was cancelled. ${NO_REQUEST}` },
        { cancelled: true },
      );
    }
    if (!reauth?.ok || !reauth.session) {
      const reason = reauth?.title ? `${reauth.title} ` : 'Google confirmation failed. ';
      return fail({ kind: 'danger', title: `${reason}${NO_REQUEST}` });
    }
    session = reauth.session;
  } else {
    if (!password) {
      return fail({ kind: 'warning', title: `Enter your password to confirm. ${NO_REQUEST}` });
    }
    const signedIn = await deps.signIn({ email, password });
    if (!signedIn?.ok || !signedIn.session) {
      return fail(
        signedIn?.ok || !signedIn
          ? { kind: 'warning', title: 'Sign in again to confirm account deletion.' }
          : signedIn,
      );
    }
    session = signedIn.session;
  }

  if (!sameUser(sessionUserId(session), expectedUserId)) {
    // Do not keep or use a session for another account.
    try {
      await deps.revokeSession?.({ accessToken: session.accessToken, refreshToken: session.refreshToken });
    } catch {
      // The original session on this device stays in place.
    }
    return fail({
      kind: 'danger',
      title: `That sign-in belongs to a different account. ${NO_REQUEST}`,
    });
  }

  await deps.saveSession(session);
  const result = await deps.requestDeletion(session.accessToken);
  return { ok: Boolean(result?.ok), requested: Boolean(result?.ok), cancelled: false, notice: null, result };
}

module.exports = {
  deletionConfirmationMethod,
  tokenSubject,
  sessionUserId,
  confirmAndRequestDeletion,
};
