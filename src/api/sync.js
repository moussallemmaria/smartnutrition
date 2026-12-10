import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { describeFailure, networkFailure, request } from './http';

// FR-003. Server-truth bootstrap for the signed-in account. No user id is sent.
// force: true bypasses the short-lived cache (used after sign-in and on Home/Profile focus).
// Detailed meal plans, logs, grocery lists, and photos stay on their feature APIs.

export async function getSync(token, { force = false } = {}) {
  const key = cacheKey(['sync', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/sync', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) {
      return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
    }
    if (status === 403) {
      return {
        ok: false,
        forbidden: true,
        regularUserOnly: true,
        ...describeFailure(status, body, 'Account data is for user accounts.'),
      };
    }
    if (status === 200) return { ok: true, sync: body };
    return { ok: false, ...describeFailure(status, body, 'Your data could not be loaded.') };
  });
}
