import { MESSAGES, pickAdminList, pickApplication, pickProfile, pickStatus } from '../lib/dietitianApplicationUi';
import { describeFailure, networkFailure, request } from './http';

// FR-076. Matches Controllers/DietitianApplicationController.cs, AdminDietitianApplicationsController.cs and
// DietitianProfileController.cs. Never sends a user id, e-mail, role, verification status, clinic or decision
// maker: the server takes them from the access token and its own records. POSTs are not retried (retry: false).

const APPLICATION_FIELDS = ['fullName', 'specialization', 'languages', 'modes', 'professionalDescription', 'email'];
const PROFILE_FIELDS = ['specialization', 'languages', 'modes'];

function failure(status, body, fallback, fields = [], extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback, fields), ...extra };
}

function mapResponse({ status, body, networkError, retryAfterSeconds }, { fallback, forbidden, fields = [], pick }) {
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', fields, { unauthorized: true });
  if (status === 403) return failure(status, body, forbidden || fallback, fields, { forbidden: true, kind: 'warning' });
  if (status === 404) return failure(status, body, MESSAGES.notFound, fields, { notFound: true, kind: 'warning' });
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

/** The caller's own account state and latest application. */
export async function getDietitianApplicationStatus(token) {
  const response = await request('/api/account/dietitian-application', { token });
  return mapResponse(response, { fallback: MESSAGES.loadFailed, pick: pickStatus });
}

/** Sends the professional details only; the e-mail comes from the signed-in account. */
export async function submitDietitianApplication(token, payload) {
  const response = await request('/api/account/dietitian-application', { method: 'POST', token, body: payload, retry: false });
  return mapResponse(response, { fallback: MESSAGES.submitFailed, fields: APPLICATION_FIELDS, pick: pickStatus });
}

/** System Administrator: applications, Pending first. status: Pending, Approved, Rejected or null for all. */
export async function listDietitianApplications(token, status = null) {
  const query = status ? `?status=${encodeURIComponent(status)}` : '';
  const response = await request(`/api/admin/dietitian-applications${query}`, { token });
  return mapResponse(response, { fallback: MESSAGES.loadFailed, forbidden: MESSAGES.forbiddenAdmin, fields: ['status'], pick: pickAdminList });
}

export async function approveDietitianApplication(token, applicationId) {
  const response = await request(`/api/admin/dietitian-applications/${encodeURIComponent(applicationId)}/approve`, {
    method: 'POST',
    token,
    retry: false,
  });
  return mapResponse(response, { fallback: 'The application could not be approved.', forbidden: MESSAGES.forbiddenAdmin, pick: pickApplication });
}

export async function rejectDietitianApplication(token, applicationId, reason) {
  const response = await request(`/api/admin/dietitian-applications/${encodeURIComponent(applicationId)}/reject`, {
    method: 'POST',
    token,
    body: { reason },
    retry: false,
  });
  return mapResponse(response, {
    fallback: 'The application could not be rejected.',
    forbidden: MESSAGES.forbiddenAdmin,
    fields: ['reason'],
    pick: pickApplication,
  });
}

/** The signed-in dietitian's own professional profile (affiliation, status, editable fields). */
export async function getDietitianProfile(token) {
  const response = await request('/api/account/dietitian-profile', { token });
  return mapResponse(response, { fallback: MESSAGES.profileLoadFailed, pick: pickProfile });
}

export async function updateDietitianProfile(token, payload) {
  const response = await request('/api/account/dietitian-profile', { method: 'PUT', token, body: payload, retry: false });
  return mapResponse(response, { fallback: MESSAGES.profileSaveFailed, fields: PROFILE_FIELDS, pick: pickProfile });
}
