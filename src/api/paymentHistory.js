import { pickHistoryPage, pickPaymentDetail, pickReceipt, PAYMENT_HISTORY_MESSAGES } from '../lib/paymentHistoryUi';
import { describeFailure, networkFailure, request } from './http';

// FR-070. Matches Controllers/PaymentHistoryController.cs. Read-only: never sends a user id; the server decides
// from the access token which payments the account may see.

function failure(status, body, fallback, extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback), ...extra };
}

function common({ status, body, networkError }, fallback) {
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', { unauthorized: true });
  if (status === 403) return failure(status, body, PAYMENT_HISTORY_MESSAGES.forbidden, { forbidden: true, kind: 'warning' });
  if (status === 404) return failure(status, body, PAYMENT_HISTORY_MESSAGES.notFound, { notFound: true });
  if (status === 409) return failure(status, body, PAYMENT_HISTORY_MESSAGES.noReceipt, { noReceipt: true, kind: 'warning' });
  if (status === 503) return failure(status, body, fallback, { unavailable: true });
  return null;
}

const paymentPath = (paymentId) => `/api/account/payments/${encodeURIComponent(paymentId)}`;

/** GET /api/account/payments: newest first, every record kept. */
export async function listPayments(token, { offset = 0, limit = 20 } = {}) {
  const query = `?offset=${encodeURIComponent(offset)}&limit=${encodeURIComponent(limit)}`;
  const response = await request(`/api/account/payments${query}`, { token });
  const failed = common(response, PAYMENT_HISTORY_MESSAGES.loadFailed);
  if (failed) return failed;
  const page = response.status === 200 ? pickHistoryPage(response.body) : null;
  return page ? { ok: true, page } : failure(response.status, response.body, PAYMENT_HISTORY_MESSAGES.loadFailed);
}

/** GET /api/account/payments/{id}: one payment the account may see. */
export async function getPayment(token, paymentId) {
  const response = await request(paymentPath(paymentId), { token });
  const failed = common(response, 'This payment could not be loaded.');
  if (failed) return failed;
  const detail = response.status === 200 ? pickPaymentDetail(response.body) : null;
  return detail ? { ok: true, detail } : failure(response.status, response.body, 'This payment could not be loaded.');
}

/** GET /api/account/payments/{id}/receipt: only for a completed payment (409 otherwise). */
export async function getPaymentReceipt(token, paymentId) {
  const response = await request(`${paymentPath(paymentId)}/receipt`, { token });
  const failed = common(response, 'The confirmation could not be loaded.');
  if (failed) return failed;
  const receipt = response.status === 200 ? pickReceipt(response.body) : null;
  return receipt ? { ok: true, receipt } : failure(response.status, response.body, 'The confirmation could not be loaded.');
}
