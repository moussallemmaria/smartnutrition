import { ACCOUNT_ACTIONS_ENABLED, accountActionPath } from '../lib/adminAccountActions';
import { ADMIN_MESSAGES, adminUsersQuery, classifyAdminResponse, pickOverview, pickUserList } from '../lib/adminUi';
import { CLINIC_MESSAGES, adminClinicsQuery, pickClinicList } from '../lib/adminClinicsUi';
import { assignmentBody, assignmentPath } from '../lib/adminClinicManagerUi';
import { describeFailure, networkFailure, request } from './http';

// FR-077 Part 7A/7B. Matches Controllers/AdminOverviewController.cs, Controllers/AdminUsersController.cs and
// Controllers/AdminAccountStatusController.cs. Never sends a user id or role for the caller: the server takes the
// administrator from the access token and checks the stored Admin role.

function failure(status, body, fallback, extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback), ...extra };
}

function mapResponse(result, { fallback, pick }) {
  const { status, body, networkError, retryAfterSeconds } = result;
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ...networkFailure(networkError || ADMIN_MESSAGES.usersFailed), connection: true };
    case 'unauthorized':
      return failure(status, body, 'Your session has ended. Sign in again.', { unauthorized: true });
    case 'forbidden':
      return failure(status, body, ADMIN_MESSAGES.forbidden, { forbidden: true, kind: 'warning' });
    case 'invalid':
      return failure(status, body, fallback, { invalid: true, kind: 'warning' });
    case 'rateLimited':
      return failure(status, body, fallback, { rateLimited: true, retryAfterSeconds });
    case 'unavailable':
      return failure(status, body, fallback, { unavailable: true, retryAfterSeconds });
    case 'ok': {
      const value = pick(body);
      if (value) return { ok: true, value };
      return failure(status, body, fallback);
    }
    default:
      return failure(status, body, fallback);
  }
}

/** Platform counts for the System Administrator overview. */
export async function getAdminOverview(token) {
  const response = await request('/api/admin/overview', { token });
  return mapResponse(response, { fallback: ADMIN_MESSAGES.overviewFailed, pick: pickOverview });
}

/** One page of the user directory: { search, role, status, page }. */
export async function listAdminUsers(token, filters) {
  const response = await request(`/api/admin/users${adminUsersQuery(filters)}`, { token });
  return mapResponse(response, { fallback: ADMIN_MESSAGES.usersFailed, pick: pickUserList });
}

/** FR-077 Part 8D1: one page of the clinic directory: { search, page }. */
export async function listAdminClinics(token, filters) {
  const response = await request(`/api/admin/clinics${adminClinicsQuery(filters)}`, { token });
  return mapResponse(response, { fallback: CLINIC_MESSAGES.listFailed, pick: pickClinicList });
}

/**
 * FR-077 Part 8D1: create a clinic. The body is exactly validateClinicForm's { name, address? }: no id, manager, role,
 * ownership or billing field is ever sent. Not retried automatically. Returns the raw result for describeCreateResult.
 */
export async function createAdminClinic(token, body) {
  return request('/api/admin/clinics', { method: 'POST', token, body: { name: body.name, ...(body.address ? { address: body.address } : {}) }, retry: false });
}

/**
 * FR-077 Part 8D2: make an existing ClinicAdmin the clinic's manager. The clinic id is only in the path; the body is
 * exactly { managerUserId } (no role, actor, clinic or billing field). Not retried automatically. Returns the raw
 * result for describeAssignResult.
 */
export async function assignClinicManager(token, clinicId, managerUserId) {
  const path = assignmentPath(clinicId);
  const body = assignmentBody(managerUserId);
  if (!path || !body) return { status: 400, body: null, networkError: null };
  return request(path, { method: 'PUT', token, body, retry: false });
}

/**
 * FR-077 Part 7B: suspend or reactivate one account. Only the target account's id is in the path; no body, actor id
 * or role is sent. Not retried automatically. Returns the raw request result for describeActionResult. While the
 * frontend gate is off nothing is sent.
 */
export async function changeAccountStatus(token, userId, action) {
  if (!ACCOUNT_ACTIONS_ENABLED) return { disabled: true, status: 0, body: null, networkError: null };
  const path = accountActionPath(userId, action);
  if (!path) return { status: 400, body: null, networkError: null };
  return request(path, { method: 'POST', token, retry: false });
}
