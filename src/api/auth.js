import { API_BASE_URL } from '../config';

// Matches Controllers/AuthController.cs and Models/Auth/AuthDtos.cs.
// Tokens returned by the API are not logged or stored.

const REQUEST_TIMEOUT_MS = 15000;

const FIELD_KEYS = {
  fullname: 'fullName',
  email: 'email',
  password: 'password',
  confirmpassword: 'confirmPassword',
};

async function post(path, payload) {
  if (!API_BASE_URL) {
    return {
      status: 0,
      body: null,
      networkError: 'The server address is not configured. Set EXPO_PUBLIC_API_URL in your .env file.',
    };
  }

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), REQUEST_TIMEOUT_MS);

  try {
    const response = await fetch(`${API_BASE_URL}${path}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(payload),
      signal: controller.signal,
    });

    let body = null;
    try {
      body = await response.json();
    } catch {
      body = null;
    }
    return { status: response.status, body, networkError: null };
  } catch {
    return {
      status: 0,
      body: null,
      networkError: `Could not reach the server at ${API_BASE_URL}. Check that the backend is running and that your phone is on the same network.`,
    };
  } finally {
    clearTimeout(timer);
  }
}

// Splits an RFC 7807 problem response into per-field messages and general messages.
function describeFailure(status, body, fallbackTitle) {
  if (status === 429) {
    return { title: body?.title || 'Too many attempts. Try again later.', fieldErrors: {}, errors: [], kind: 'warning' };
  }

  const fieldErrors = {};
  const errors = [];
  if (body?.errors && typeof body.errors === 'object') {
    for (const [rawKey, messages] of Object.entries(body.errors)) {
      const field = FIELD_KEYS[rawKey.replace(/^\$\./, '').toLowerCase()];
      const list = [].concat(messages).filter(Boolean);
      if (field) {
        fieldErrors[field] = list[0];
      } else {
        errors.push(...list);
      }
    }
  }

  return {
    title: body?.title || fallbackTitle,
    fieldErrors,
    errors,
    kind: 'danger',
  };
}

export async function signUp({ fullName, email, password, confirmPassword }) {
  const { status, body, networkError } = await post('/api/auth/signup', {
    fullName,
    email,
    password,
    confirmPassword,
  });

  if (networkError) {
    return { ok: false, kind: 'danger', title: networkError, fieldErrors: {}, errors: [] };
  }

  if (status === 201 || status === 202) {
    return {
      ok: true,
      requiresEmailConfirmation: status === 202 || body?.requiresEmailConfirmation === true,
      title: body?.message || 'Account created.',
    };
  }

  return { ok: false, ...describeFailure(status, body, 'Sign up could not be completed.') };
}

export async function signIn({ email, password }) {
  const { status, body, networkError } = await post('/api/auth/signin', { email, password });

  if (networkError) {
    return { ok: false, kind: 'danger', title: networkError, fieldErrors: {}, errors: [] };
  }

  if (status === 200) {
    const user = body?.user;
    return { ok: true, title: `Signed in as ${user?.fullName || user?.email || 'your account'}.` };
  }

  return { ok: false, ...describeFailure(status, body, 'Sign in could not be completed.') };
}