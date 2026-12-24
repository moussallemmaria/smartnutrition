import { invalidateUserData } from '../lib/apiCache';
import { pickCheckout, pickConfirmation, pickOverview } from '../lib/premiumSubscriptionUi';
import { describeFailure, networkFailure, request } from './http';

// FR-083 (proposed). Matches Controllers/PremiumSubscriptionController.cs (api/account/subscription).
// Never sends a user id, amount, currency or any card or wallet detail: only the payment method.
// Payment and plan POSTs are not retried automatically (retry: false); the user decides when to retry.
const BASE = '/api/account/subscription';

function failure(status, body, fallback, extra = {}) {
  return {
    ok: false,
    ...describeFailure(status, body, fallback),
    // ProblemDetails title carries the server's short code (for example checkout_already_open).
    code: typeof body?.title === 'string' && /^[a-z_]+$/.test(body.title) ? body.title : null,
    ...extra,
  };
}

function mapResponse({ status, body, networkError }, fallback, pick) {
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', { unauthorized: true });
  if (status === 403) return failure(status, body, fallback, { forbidden: true, kind: 'warning' });
  if (status === 404) return failure(status, body, fallback, { notFound: true });
  if (status === 409) return failure(status, body, fallback, { conflict: true, kind: 'warning' });
  if (status === 400) return failure(status, body, fallback, { invalid: true, kind: 'warning' });
  if (status === 429) return failure(status, body, 'Too many requests. Wait a minute and try again.', { rateLimited: true });
  if (status === 503) return failure(status, body, fallback, { unavailable: true });
  if (status === 200) {
    const value = pick(body);
    if (value) return { ok: true, value };
  }
  return failure(status, body, fallback);
}

/** Plan status, end date, renewal state, price and Paid/Granted history. */
export async function getPremiumOverview(token) {
  const response = await request(`${BASE}/premium`, { token });
  return mapResponse(response, 'Your plan details could not be loaded.', pickOverview);
}

/** Opens a simulated USD 25 checkout; renew uses the renewal route (accepted only in the renewal window). */
export async function startPremiumCheckout(token, method, { renew = false } = {}) {
  const response = await request(`${BASE}/${renew ? 'renew' : 'checkout'}`, {
    method: 'POST',
    token,
    body: { method },
    retry: false,
  });
  return mapResponse(response, 'The checkout could not be started.', pickCheckout);
}

/** Asks the backend to check the payment with the provider. The app's return never activates Premium. */
export async function confirmPremiumCheckout(token, paymentId) {
  const response = await request(`${BASE}/checkout/${encodeURIComponent(paymentId)}/confirm`, {
    method: 'POST',
    token,
    retry: false,
  });
  const result = mapResponse(response, 'Your payment could not be checked.', (body) => pickConfirmation(body));
  if (result.ok && result.value.isPremium) invalidateUserData();
  return result;
}

export async function cancelPremiumRenewal(token) {
  const response = await request(`${BASE}/cancel`, { method: 'POST', token, retry: false });
  return mapResponse(response, 'Renewal could not be cancelled.', () => ({ done: true }));
}

export async function undoPremiumCancellation(token) {
  const response = await request(`${BASE}/undo-cancel`, { method: 'POST', token, retry: false });
  return mapResponse(response, 'Renewal could not be turned back on.', () => ({ done: true }));
}
