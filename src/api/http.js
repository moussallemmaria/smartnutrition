import { API_BASE_URL, API_CONFIG_ERROR } from '../config';
import {
  describeConnectionFailure,
  isAuthenticationFailureStatus,
  isConnectionFailureResult,
} from '../lib/apiConfig';
import { reportIfAccountSuspended } from '../lib/accountSuspension';

// Mobile LAN + Supabase pooler can need more than a few seconds on cold start.
// Sign-in still fails fast enough; Home sync previously timed out at 12s × 2.
const REQUEST_TIMEOUT_MS = 25000;
const RETRY_DELAY_MS = 400;

async function requestOnce(path, { method = 'GET', body, token, timeoutMs = REQUEST_TIMEOUT_MS } = {}) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  const headers = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (token) headers.Authorization = `Bearer ${token}`;
  // localtunnel.com interstitial bypass when using a *.loca.lt / *.localtunnel.me URL.
  if (API_BASE_URL && /loca\.lt|localtunnel\.me/i.test(API_BASE_URL)) {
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
    // FR-069: seconds to wait before retrying a 429 or 503, when the server says.
    const retryAfterHeader = response.headers?.get?.('Retry-After');
    const retryAfter = Number.parseInt(retryAfterHeader ?? '', 10);
    return {
      status: response.status,
      body: parsed,
      networkError: null,
      timedOut: false,
      retryAfterSeconds: Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : null,
    };
  } catch (error) {
    const timedOut = error?.name === 'AbortError';
    const described = describeConnectionFailure(API_BASE_URL, { timedOut });
    return {
      status: 0,
      body: null,
      networkError: `${described.title} ${described.hint}`,
      timedOut,
      failureKind: 'connection',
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
      networkError:
        API_CONFIG_ERROR ||
        'The server address is not configured. Run Scripts/start-smartnutrition-dev.ps1 (or set EXPO_PUBLIC_API_URL).',
      failureKind: 'connection',
      timedOut: false,
    };
  }

  const first = await requestOnce(path, options);
  // FR-069: payment actions pass retry: false so a failure is shown and only the user retries.
  if (options.retry === false || !shouldRetry(first)) return reported(path, first);
  await new Promise((resolve) => setTimeout(resolve, RETRY_DELAY_MS));
  return reported(path, await requestOnce(path, options));
}

// FR-077 Part 6C2A: a 403 with code account_suspended also tells the app to open the suspended-account screen.
// The caller still receives the same result, so every screen's own error handling is unchanged.
function reported(path, result) {
  reportIfAccountSuspended(path, result);
  return result;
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
    failureKind: isAuthenticationFailureStatus(status) ? 'auth' : 'http',
  };
}

export function networkFailure(networkError) {
  return {
    ok: false,
    kind: 'danger',
    title: networkError,
    fieldErrors: {},
    errors: [],
    failureKind: 'connection',
  };
}

export function classifyRequestFailure(result) {
  if (isConnectionFailureResult(result)) return 'connection';
  if (isAuthenticationFailureStatus(result?.status)) return 'auth';
  return 'http';
}
