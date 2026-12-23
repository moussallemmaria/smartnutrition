import { pickPaymentAttempt, pickPaymentMethods } from '../lib/paymentUi';
import { describeFailure, networkFailure, request } from './http';

// FR-069 Phase 6. Matches Controllers/PaymentAttemptsController.cs.
// Never sends a user id, amount, currency or any card or wallet detail: only the method.
// Payment POSTs are not retried automatically (retry: false); the user decides when to retry.

function failure(status, body, fallback, extra = {}) {
  return {
    ok: false,
    ...describeFailure(status, body, fallback),
    ...extra,
  };
}

function mapAttemptResponse({ status, body, networkError, retryAfterSeconds }, fallback) {
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', { unauthorized: true });
  if (status === 403) {
    return failure(status, body, 'Deposit payments are for regular user accounts.', { forbidden: true });
  }
  if (status === 404) return failure(status, body, 'That payment was not found.', { notFound: true });
  if (status === 409) return failure(status, body, fallback, { conflict: true, kind: 'warning' });
  if (status === 400 || status === 413) return failure(status, body, fallback, { invalid: true, kind: 'warning' });
  if (status === 429) return failure(status, body, fallback, { rateLimited: true, retryAfterSeconds });
  if (status === 503) return failure(status, body, fallback, { unavailable: true, retryAfterSeconds });
  if (status === 200) {
    const attempt = pickPaymentAttempt(body);
    if (attempt) return { ok: true, attempt };
  }
  return failure(status, body, fallback);
}

const attemptsPath = (appointmentId) =>
  `/api/account/appointments/${encodeURIComponent(appointmentId)}/payment-attempts`;

/** GET /api/account/payments/methods: only the methods the server has enabled. */
export async function listPaymentMethods(token) {
  const { status, body, networkError } = await request('/api/account/payments/methods', { token });
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', { unauthorized: true });
  if (status === 404) return failure(status, body, 'Online payment is not available.', { notFound: true });
  if (status === 200) return { ok: true, methods: pickPaymentMethods(body) };
  return failure(status, body, 'Payment methods could not be loaded.');
}

/** Starts an attempt, or resumes the open one for the same method. Sends only the method. */
export async function startPaymentAttempt(token, appointmentId, method) {
  const response = await request(attemptsPath(appointmentId), {
    method: 'POST',
    token,
    body: { method },
    retry: false,
  });
  return mapAttemptResponse(response, 'The payment could not be started.');
}

/** The appointment's open attempt, otherwise its newest. Read-only; never has a checkout link. */
export async function getCurrentPaymentAttempt(token, appointmentId) {
  const response = await request(`${attemptsPath(appointmentId)}/current`, { token });
  return mapAttemptResponse(response, 'The payment status could not be loaded.');
}

/**
 * The user gives up the open attempt. The backend closes the checkout with the payment service first and
 * then applies the service's own status, so a payment made meanwhile is never lost (BR-057, BR-059).
 */
export async function cancelPaymentAttempt(token, appointmentId, paymentId) {
  const response = await request(`${attemptsPath(appointmentId)}/${encodeURIComponent(paymentId)}/cancel`, {
    method: 'POST',
    token,
    retry: false,
  });
  return mapAttemptResponse(response, 'The payment attempt could not be cancelled.');
}

/** Asks the backend to check the attempt with the payment service. The only source of a confirmation. */
export async function verifyPaymentAttempt(token, appointmentId, paymentId) {
  const response = await request(`${attemptsPath(appointmentId)}/${encodeURIComponent(paymentId)}/verify`, {
    method: 'POST',
    token,
    retry: false,
  });
  return mapAttemptResponse(response, 'The payment could not be checked.');
}
