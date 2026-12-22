import { MESSAGES, pickItem, pickList } from '../lib/adminDietitianVerificationUi';
import { describeFailure, networkFailure, request } from './http';

// FR-078. Matches Controllers/AdminDietitianVerificationController.cs. Decisions send no request body; the dietitian id is in
// the path, and the administrator, role and status come from the access token and the server's own records. POSTs are
// not retried (retry: false).

function failure(status, body, fallback, extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback, ['status']), ...extra };
}

function mapResponse({ status, body, networkError, retryAfterSeconds }, fallback, pick) {
  if (networkError) return { ...networkFailure(networkError), connection: true };
  if (status === 401) return failure(status, body, 'Your session has ended. Sign in again.', { unauthorized: true });
  if (status === 403) return failure(status, body, MESSAGES.forbidden, { forbidden: true, kind: 'warning' });
  if (status === 404) return failure(status, body, MESSAGES.notFound, { notFound: true, kind: 'warning' });
  if (status === 409) return failure(status, body, fallback, { conflict: true, kind: 'warning' });
  if (status === 400) return failure(status, body, fallback, { invalid: true, kind: 'warning' });
  if (status === 503) return failure(status, body, fallback, { unavailable: true, retryAfterSeconds });
  if (status === 200) {
    const value = pick(body);
    if (value) return { ok: true, value };
  }
  return failure(status, body, fallback);
}

/** Dietitians, Pending first. status: Pending, Verified, Rejected or null for all. */
export async function listDietitianVerification(token, status = null) {
  const query = status ? `?status=${encodeURIComponent(status)}` : '';
  const response = await request(`/api/admin/dietitian-verification${query}`, { token });
  return mapResponse(response, MESSAGES.loadFailed, pickList);
}

/** decision: 'verify' (Pending → Verified) or 'reject' (Pending → Rejected). */
export async function decideDietitianVerification(token, dietitianId, decision) {
  if (decision !== 'verify' && decision !== 'reject') throw new Error('Unknown decision');
  const response = await request(
    `/api/admin/dietitian-verification/${encodeURIComponent(dietitianId)}/${decision}`,
    { method: 'POST', token, retry: false },
  );
  return mapResponse(response, decision === 'verify' ? MESSAGES.verifyFailed : MESSAGES.rejectFailed, pickItem);
}
