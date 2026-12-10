import { describeFailure, networkFailure, request } from './http';

// Matches Controllers/AuthController.cs and Models/Auth/AuthDtos.cs.
// Tokens returned by the API are never logged. The caller stores the session in secure storage.

const FIELDS = ['fullName', 'email', 'password', 'confirmPassword'];

export function toSession(body) {
  const accessToken = body?.accessToken ?? body?.AccessToken;
  if (!accessToken) return null;
  const user = body.user ?? body.User;
  const expiresAtRaw = body?.expiresAt ?? body?.ExpiresAt;
  let expiresAt = null;
  if (typeof expiresAtRaw === 'number') expiresAt = expiresAtRaw;
  else if (typeof expiresAtRaw === 'string' && expiresAtRaw) {
    const parsed = Date.parse(expiresAtRaw);
    if (Number.isFinite(parsed)) expiresAt = parsed;
  }

  return {
    accessToken,
    refreshToken: body?.refreshToken ?? body?.RefreshToken ?? null,
    expiresIn: body?.expiresIn ?? body?.ExpiresIn,
    expiresAt,
    user: {
      id: user?.id ?? user?.Id,
      email: user?.email ?? user?.Email ?? null,
      fullName: user?.fullName ?? user?.FullName ?? null,
    },
  };
}

export async function signUp({ fullName, email, password, confirmPassword }) {
  const { status, body, networkError } = await request('/api/auth/signup', {
    method: 'POST',
    body: { fullName, email, password, confirmPassword },
  });

  if (networkError) return networkFailure(networkError);

  if (status === 201 || status === 202) {
    return {
      ok: true,
      requiresEmailConfirmation: status === 202 || body?.requiresEmailConfirmation === true,
      title: body?.message || 'Account created.',
      session: toSession(body?.session ?? body?.Session),
    };
  }

  return { ok: false, ...describeFailure(status, body, 'Sign up could not be completed.', FIELDS) };
}

export async function signIn({ email, password }) {
  const { status, body, networkError } = await request('/api/auth/signin', {
    method: 'POST',
    body: { email, password },
  });

  if (networkError) {
    return { ...networkFailure(networkError), status: 0 };
  }

  if (status === 200) {
    const session = toSession(body);
    if (session) return { ok: true, session };
    return {
      ok: false,
      kind: 'danger',
      title: 'Sign in returned no session token. Reload the app and try again.',
      fieldErrors: {},
      errors: [],
      failureKind: 'http',
      status,
    };
  }

  // Keep invalid-credentials messaging for 401; keep email-confirmation distinct (403);
  // surface 503/config as warning, not "wrong password".
  const failure = describeFailure(
    status,
    body,
    status === 401
      ? 'Invalid email or password.'
      : status === 403
        ? 'Confirm your email address before signing in.'
        : `Sign in could not be completed (HTTP ${status}).`,
    FIELDS,
  );
  return {
    ok: false,
    status,
    ...failure,
    kind: status === 403 || status === 503 ? 'warning' : failure.kind,
  };
}

export async function refreshSession(refreshToken) {
  const { status, body, networkError } = await request('/api/auth/refresh', {
    method: 'POST',
    body: { refreshToken },
  });

  if (networkError) return networkFailure(networkError);

  if (status === 200) {
    const session = toSession(body);
    if (session) return { ok: true, session };
  }

  return {
    ok: false,
    kind: 'danger',
    title: 'Your session could not be renewed. Sign in again.',
    fieldErrors: {},
    errors: [],
  };
}

export async function revokeSession({ accessToken, refreshToken = null, scope = 'local' } = {}) {
  if (!accessToken) {
    return { ok: false, remoteRevoked: false, missingAccessToken: true };
  }

  const { status, body, networkError } = await request('/api/auth/signout', {
    method: 'POST',
    body: {
      accessToken,
      refreshToken: refreshToken || undefined,
      scope,
    },
  });
  if (networkError) {
    return { ok: false, remoteRevoked: false, networkError };
  }

  const remoteRevoked = Boolean(
    (status === 200 || status === 204)
      && (body?.remoteRevoked ?? body?.RemoteRevoked ?? status === 204),
  );
  return {
    ok: status === 200 || status === 204,
    remoteRevoked,
  };
}

export async function fetchOAuthReadiness() {
  const { status, body, networkError } = await request('/api/auth/oauth/readiness');
  if (networkError) return networkFailure(networkError);
  if (status === 200 && body) {
    return { ok: true, readiness: body };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'OAuth readiness could not be loaded.', []),
  };
}

export async function startOAuthLink({
  token,
  provider,
  codeChallenge,
  codeChallengeMethod = 'S256',
  redirectUri,
}) {
  const { status, body, networkError } = await request('/api/auth/oauth/link/start', {
    method: 'POST',
    token,
    body: {
      provider,
      codeChallenge,
      codeChallengeMethod,
      redirectUri,
    },
  });

  if (networkError) return networkFailure(networkError);

  if (status === 200) {
    const authorizeUrl = body?.authorizeUrl ?? body?.AuthorizeUrl;
    if (authorizeUrl) {
      return {
        ok: true,
        authorizeUrl,
        provider: body?.provider ?? body?.Provider ?? provider,
        redirectUri: body?.redirectUri ?? body?.RedirectUri ?? redirectUri,
      };
    }
  }

  return {
    ok: false,
    status,
    ...describeFailure(status, body, 'Identity linking could not be started.', []),
  };
}

export async function exchangeOAuthCode({ code, codeVerifier, redirectUri }) {
  const { status, body, networkError } = await request('/api/auth/oauth/exchange', {
    method: 'POST',
    body: { code, codeVerifier, redirectUri },
  });

  if (networkError) return networkFailure(networkError);

  if (status === 200) {
    const session = toSession(body);
    if (session) return { ok: true, session };
  }

  return {
    ok: false,
    status,
    ...describeFailure(status, body, 'Provider sign-in could not be completed.', []),
  };
}

export async function fetchAuthIdentities(token) {
  const { status, body, networkError } = await request('/api/auth/identities', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401 || status === 403) {
    return { ok: false, unauthorized: true, ...describeFailure(status, body, 'Sign in again.', []) };
  }
  if (status === 200) {
    return {
      ok: true,
      identities: body?.identities ?? body?.Identities ?? [],
      userId: body?.userId ?? body?.UserId ?? null,
      email: body?.email ?? body?.Email ?? null,
    };
  }
  return { ok: false, ...describeFailure(status, body, 'Linked sign-in methods could not be loaded.', []) };
}

export async function unlinkAuthIdentity(token, identityId) {
  const { status, body, networkError } = await request(
    `/api/auth/identities/${encodeURIComponent(identityId)}`,
    { method: 'DELETE', token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401 || status === 403) {
    return { ok: false, unauthorized: true, ...describeFailure(status, body, 'Sign in again.', []) };
  }
  if (status === 204 || status === 200) return { ok: true };
  return { ok: false, ...describeFailure(status, body, 'That sign-in method could not be unlinked.', []) };
}
