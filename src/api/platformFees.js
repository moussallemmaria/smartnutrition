import {
  PLATFORM_FEE_MESSAGES,
  adminFeesQuery,
  pickAdminFees,
  pickClinicFees,
  pickFeeAttempt,
  pickFeeItem,
  pickSchedule,
} from '../lib/platformFeeUi';
import { describeFailure, networkFailure, request } from './http';

// FR-075. Matches Controllers/ClinicPlatformFeesController.cs and Controllers/AdminPlatformFeesController.cs.
// Never sends a user id, role, amount for a payment or currency: the server decides from the access token and the
// stored fee record. Payment and administrator POSTs are not retried automatically (retry: false).

const PRICE_FIELDS = ['amount', 'effectiveMonth'];
const WAIVE_FIELDS = ['reason'];

function failure(status, body, fallback, fields = [], extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback, fields), ...extra };
}

function mapResponse({ status, body, networkError, retryAfterSeconds }, { fallback, forbidden, fields = [], pick }) {
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', fields, { unauthorized: true });
  if (status === 403) return failure(status, body, forbidden, fields, { forbidden: true, kind: 'warning' });
  if (status === 404) return failure(status, body, PLATFORM_FEE_MESSAGES.notFound, fields, { notFound: true });
  if (status === 409) return failure(status, body, fallback, fields, { conflict: true, kind: 'warning' });
  if (status === 400 || status === 413) return failure(status, body, fallback, fields, { invalid: true, kind: 'warning' });
  if (status === 429) return failure(status, body, fallback, fields, { rateLimited: true, retryAfterSeconds });
  if (status === 503) return failure(status, body, fallback, fields, { unavailable: true, retryAfterSeconds });
  if (status === 200) {
    const value = pick(body);
    if (value) return { ok: true, value };
  }
  return failure(status, body, fallback, fields);
}

const clinicFeesPath = (clinicId) => `/api/clinic-admin/clinics/${encodeURIComponent(clinicId)}/platform-fees`;
const attemptsPath = (clinicId, feeId) => `${clinicFeesPath(clinicId)}/${encodeURIComponent(feeId)}/payment-attempts`;
const clinicOptions = (fallback) => ({ fallback, forbidden: PLATFORM_FEE_MESSAGES.forbiddenClinic, pick: pickFeeAttempt });
const adminOptions = (fallback, pick, fields = []) => ({ fallback, forbidden: PLATFORM_FEE_MESSAGES.forbiddenAdmin, pick, fields });

/** The clinic's monthly fees, newest first, with the current month's fee. */
export async function getClinicPlatformFees(token, clinicId) {
  const response = await request(clinicFeesPath(clinicId), { token });
  return mapResponse(response, { fallback: PLATFORM_FEE_MESSAGES.loadFailed, forbidden: PLATFORM_FEE_MESSAGES.forbiddenClinic, pick: pickClinicFees });
}

/** Starts or resumes a test payment of the fee's stored amount. Sends only the method. */
export async function startFeePayment(token, clinicId, feeId, method) {
  const response = await request(attemptsPath(clinicId, feeId), { method: 'POST', token, body: { method }, retry: false });
  return mapResponse(response, clinicOptions(PLATFORM_FEE_MESSAGES.startFailed));
}

/** The fee's open attempt, otherwise its newest. Never has a checkout link. */
export async function getCurrentFeePayment(token, clinicId, feeId) {
  const response = await request(`${attemptsPath(clinicId, feeId)}/current`, { token });
  return mapResponse(response, clinicOptions(PLATFORM_FEE_MESSAGES.verifyFailed));
}

/** Asks the server to check the attempt with the provider. Only this can mark the fee Paid. */
export async function verifyFeePayment(token, clinicId, feeId, paymentId) {
  const response = await request(`${attemptsPath(clinicId, feeId)}/${encodeURIComponent(paymentId)}/verify`, {
    method: 'POST',
    token,
    retry: false,
  });
  return mapResponse(response, clinicOptions(PLATFORM_FEE_MESSAGES.verifyFailed));
}

export async function cancelFeePayment(token, clinicId, feeId, paymentId) {
  const response = await request(`${attemptsPath(clinicId, feeId)}/${encodeURIComponent(paymentId)}/cancel`, {
    method: 'POST',
    token,
    retry: false,
  });
  return mapResponse(response, clinicOptions('The payment could not be cancelled. Try again.'));
}

/** System Administrator: fees of every clinic, with optional clinic, period (yyyy-MM) and status filters. */
export async function getAdminPlatformFees(token, filters = {}) {
  const response = await request(`/api/admin/platform-fees${adminFeesQuery(filters)}`, { token });
  return mapResponse(response, adminOptions(PLATFORM_FEE_MESSAGES.loadFailed, pickAdminFees, ['period', 'status', 'clinicId']));
}

/** System Administrator: the price in effect, upcoming prices and their history. Also tells Home the role. */
export async function getPlatformFeeSchedule(token) {
  const response = await request('/api/admin/platform-fees/schedule', { token });
  return mapResponse(response, adminOptions(PLATFORM_FEE_MESSAGES.loadFailed, pickSchedule));
}

export async function configurePlatformFee(token, payload) {
  const response = await request('/api/admin/platform-fees/schedule', { method: 'POST', token, body: payload, retry: false });
  return mapResponse(response, adminOptions('The price could not be saved.', pickSchedule, PRICE_FIELDS));
}

export async function waivePlatformFee(token, feeId, reason) {
  const response = await request(`/api/admin/platform-fees/${encodeURIComponent(feeId)}/waive`, {
    method: 'POST',
    token,
    body: { reason },
    retry: false,
  });
  return mapResponse(response, adminOptions('The fee could not be waived.', pickFeeItem, WAIVE_FIELDS));
}
