import { API_BASE_URL } from '../config';

// Localtunnel + Supabase round-trips can exceed 15s on a physical phone,
// especially when Home/Grocery fire several authenticated calls at once.
const REQUEST_TIMEOUT_MS = 45000;

async function requestOnce(path, { method = 'GET', body, token } = {}) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), REQUEST_TIMEOUT_MS);
  const headers = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (token) headers.Authorization = `Bearer ${token}`;
  // localtunnel.com interstitial bypass when using a *.loca.lt / *.localtunnel.me URL.
  if (/loca\.lt|localtunnel\.me/i.test(API_BASE_URL)) {
    headers['bypass-tunnel-reminder'] = 'true';
  }

  try {
    const response = await fetch(`${API_BASE_URL}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: controller.signal,
    });

    let parsed = null;
    try {
      parsed = await response.json();
    } catch {
      parsed = null;
    }
    return { status: response.status, body: parsed, networkError: null };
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

function shouldRetry(result) {
  return result.networkError != null || result.status === 502 || result.status === 408 || result.status === 503;
}

export async function request(path, options = {}) {
  if (!API_BASE_URL) {
    return {
      status: 0,
      body: null,
      networkError: 'The server address is not configured. Set EXPO_PUBLIC_API_URL in your .env file.',
    };
  }

  const first = await requestOnce(path, options);
  if (!shouldRetry(first)) return first;
  // One quiet retry covers flaky localtunnel drops without spamming the API.
  await new Promise((resolve) => setTimeout(resolve, 750));
  return requestOnce(path, options);
}

// Splits an RFC 7807 problem response into per-field messages and general messages.
// fields lists the form's field names; server keys are matched case-insensitively.
export function describeFailure(status, body, fallbackTitle, fields = []) {
  if (status === 429) {
    return { title: body?.title || 'Too many attempts. Try again later.', fieldErrors: {}, errors: [], kind: 'warning' };
  }

  const byLowerName = Object.fromEntries(fields.map((name) => [name.toLowerCase(), name]));
  const fieldErrors = {};
  const errors = [];
  if (body?.errors && typeof body.errors === 'object') {
    for (const [rawKey, messages] of Object.entries(body.errors)) {
      const key = rawKey.replace(/^\$\./, '').replace(/\[\d+\]$/, '').toLowerCase();
      const field = byLowerName[key];
      const list = [].concat(messages).filter(Boolean);
      if (field && !fieldErrors[field]) {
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
    kind: status === 503 ? 'warning' : 'danger',
  };
}

export function networkFailure(networkError) {
  return { ok: false, kind: 'danger', title: networkError, fieldErrors: {}, errors: [] };
}
