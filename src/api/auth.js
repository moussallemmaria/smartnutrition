import { describeFailure, networkFailure, request } from './http';

// Matches Controllers/AuthController.cs and Models/Auth/AuthDtos.cs.
// Tokens returned by the API are never logged. The caller stores the session in secure storage.

const FIELDS = ['fullName', 'email', 'password', 'confirmPassword'];

function toSession(body) {
  const accessToken = body?.accessToken ?? body?.AccessToken;
  if (!accessToken) return null;
  const user = body.user ?? body.User;
  return {
    accessToken,
    expiresIn: body.expiresIn ?? body.ExpiresIn,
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
      session: toSession(body?.session),
    };
  }

  return { ok: false, ...describeFailure(status, body, 'Sign up could not be completed.', FIELDS) };
}

export async function signIn({ email, password }) {
  const { status, body, networkError } = await request('/api/auth/signin', {
    method: 'POST',
    body: { email, password },
  });

  if (networkError) return networkFailure(networkError);

  if (status === 200) {
    const session = toSession(body);
    if (session) return { ok: true, session };
    return {
      ok: false,
      kind: 'danger',
      title: 'Sign in returned no session token. Reload the app and try again.',
      fieldErrors: {},
      errors: [],
    };
  }

  return {
    ok: false,
    ...describeFailure(status, body, `Sign in could not be completed (HTTP ${status}).`, FIELDS),
  };
}
