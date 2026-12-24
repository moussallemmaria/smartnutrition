import { adminSubscriptionPath, readViewResult, validateReason } from '../lib/adminSubscriptionUi';
import { request } from './http';

// FR-083 (proposed). Matches AdminSubscriptionController in Controllers/PremiumSubscriptionController.cs.
// The server takes the administrator from the access token, checks the stored Admin role, refuses the
// administrator's own account and non-regular accounts. Only the target id is in the path; no actor id or role
// is ever sent.

/** Read only: the user's plan, status, dates, renewal state and Paid/Granted history. */
export async function getUserSubscription(token, userId) {
  const path = adminSubscriptionPath(userId, 'view');
  if (!path) return readViewResult({ status: 404, body: { title: 'user_not_found' }, networkError: null });
  return readViewResult(await request(path, { token }));
}

/**
 * Grant one month of Premium or cancel Premium now (no refund). The body is exactly { reason }; no amount or date is
 * sent. Not retried automatically. Returns the raw result for describeAdminSubscriptionResult.
 */
export async function changeUserSubscription(token, userId, action, reason) {
  const path = adminSubscriptionPath(userId, action);
  const checked = validateReason(reason);
  if (action === 'view' || !path || !checked.ok) return { status: 400, body: null, networkError: null };
  return request(path, { method: 'POST', token, body: { reason: checked.value }, retry: false });
}
