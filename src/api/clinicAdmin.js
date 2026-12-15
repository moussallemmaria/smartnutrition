import {
  CLINIC_ADMIN_MESSAGES,
  pickClinicClients,
  pickClinicDashboard,
  pickClinicInfo,
  pickDietitianCandidates,
  pickDietitianChange,
  pickDietitianRoster,
  pickManagedClinics,
} from '../lib/clinicAdminUi';
import { describeFailure, networkFailure, request } from './http';

// FR-071. Matches Controllers/ClinicManagementController.cs. Never sends a user id: the server decides from the
// access token whether the account is a clinic administrator and which clinics it manages.

const FIELDS = ['name', 'address'];

function failure(status, body, fallback, extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback, FIELDS), ...extra };
}

function common({ status, body, networkError }, fallback) {
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', { unauthorized: true });
  if (status === 403) return failure(status, body, CLINIC_ADMIN_MESSAGES.forbidden, { forbidden: true, kind: 'warning' });
  if (status === 404) return failure(status, body, CLINIC_ADMIN_MESSAGES.notFound, { notFound: true });
  if (status === 503) return failure(status, body, fallback, { unavailable: true });
  return null;
}

const clinicPath = (clinicId) => `/api/clinic-admin/clinics/${encodeURIComponent(clinicId)}`;

/** GET /api/clinic-admin/clinics: the clinics this account manages (an empty list when none is linked). */
export async function listManagedClinics(token) {
  const response = await request('/api/clinic-admin/clinics', { token });
  const failed = common(response, CLINIC_ADMIN_MESSAGES.loadFailed);
  if (failed) return failed;
  const clinics = response.status === 200 ? pickManagedClinics(response.body) : null;
  return clinics ? { ok: true, clinics } : failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.loadFailed);
}

/** GET /api/clinic-admin/clinics/{id}: the clinic and its overview counts. */
export async function getClinicDashboard(token, clinicId) {
  const response = await request(clinicPath(clinicId), { token });
  const failed = common(response, CLINIC_ADMIN_MESSAGES.loadFailed);
  if (failed) return failed;
  const dashboard = response.status === 200 ? pickClinicDashboard(response.body) : null;
  return dashboard ? { ok: true, dashboard } : failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.loadFailed);
}

/** GET /api/clinic-admin/clinics/{id}/clients: names and appointment counts only. */
export async function listClinicClients(token, clinicId) {
  const response = await request(`${clinicPath(clinicId)}/clients`, { token });
  const failed = common(response, CLINIC_ADMIN_MESSAGES.clientsFailed);
  if (failed) return failed;
  const page = response.status === 200 ? pickClinicClients(response.body) : null;
  return page ? { ok: true, page } : failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.clientsFailed);
}

/** PUT /api/clinic-admin/clinics/{id}: name and address only. Not retried automatically. */
export async function updateClinic(token, clinicId, payload) {
  const response = await request(clinicPath(clinicId), { token, method: 'PUT', body: payload, retry: false });
  const failed = common(response, CLINIC_ADMIN_MESSAGES.saveFailed);
  if (failed) return failed;
  if (response.status === 400) return failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.saveFailed, { invalid: true });
  const clinic = response.status === 200 ? pickClinicInfo(response.body) : null;
  return clinic ? { ok: true, clinic } : failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.saveFailed);
}

// ---- FR-072 Dietitian Management Within Clinic (Controllers/ClinicDietitiansController.cs) ----

const dietitiansPath = (clinicId) => `${clinicPath(clinicId)}/dietitians`;

/** GET …/dietitians: the clinic's current dietitians. */
export async function listClinicDietitians(token, clinicId) {
  const response = await request(dietitiansPath(clinicId), { token });
  const failed = common(response, CLINIC_ADMIN_MESSAGES.dietitiansFailed);
  if (failed) return failed;
  const roster = response.status === 200 ? pickDietitianRoster(response.body) : null;
  return roster ? { ok: true, roster } : failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.dietitiansFailed);
}

/** GET …/dietitians/candidates?query=: verified dietitians in no clinic (at most 20). */
export async function searchDietitianCandidates(token, clinicId, query = '') {
  const suffix = query ? `?query=${encodeURIComponent(query)}` : '';
  const response = await request(`${dietitiansPath(clinicId)}/candidates${suffix}`, { token });
  const failed = common(response, CLINIC_ADMIN_MESSAGES.candidatesFailed);
  if (failed) return failed;
  if (response.status === 400) return failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.searchLength, { invalid: true, kind: 'warning' });
  const candidates = response.status === 200 ? pickDietitianCandidates(response.body) : null;
  return candidates ? { ok: true, candidates } : failure(response.status, response.body, CLINIC_ADMIN_MESSAGES.candidatesFailed);
}

function change(response, fallback) {
  const failed = common(response, fallback);
  if (failed) return failed;
  if (response.status === 409) return failure(response.status, response.body, fallback, { conflict: true, kind: 'warning' });
  if (response.status === 400) return failure(response.status, response.body, fallback, { invalid: true });
  const result = response.status === 200 ? pickDietitianChange(response.body) : null;
  return result ? { ok: true, change: result } : failure(response.status, response.body, fallback);
}

/** POST …/dietitians { dietitianId }: adds an eligible dietitian. Not retried automatically. */
export async function addClinicDietitian(token, clinicId, dietitianId) {
  const response = await request(dietitiansPath(clinicId), { token, method: 'POST', body: { dietitianId }, retry: false });
  return change(response, CLINIC_ADMIN_MESSAGES.addFailed);
}

/** DELETE …/dietitians/{id}: removes the clinic link only (409 while upcoming appointments exist). Not retried. */
export async function removeClinicDietitian(token, clinicId, dietitianId) {
  const response = await request(`${dietitiansPath(clinicId)}/${encodeURIComponent(dietitianId)}`, { token, method: 'DELETE', retry: false });
  return change(response, CLINIC_ADMIN_MESSAGES.removeFailed);
}
