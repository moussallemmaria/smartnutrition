import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { describeFailure, networkFailure, request } from './http';

// FR-003. The server returns this account's current rows. No user id is sent.

export async function getSync(token, { force = false } = {}) {
  const key = cacheKey(['sync', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/sync', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) {
      return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
    }
    if (status === 200) return { ok: true, sync: body };
    return { ok: false, ...describeFailure(status, body, 'Your data could not be loaded.') };
  });
}
