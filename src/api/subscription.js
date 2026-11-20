import { cacheKey, dedupe, invalidate, invalidateUserData, tokenPart } from '../lib/apiCache';
import { describeFailure, networkFailure, request } from './http';
import { pickSubscription } from '../lib/subscriptionUi';

// FR-018 to FR-026. The caller's plan and what it includes. No user id is sent.
export async function getSubscription(token, { force = false } = {}) {
  const key = cacheKey(['subscription', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/subscription', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) {
      return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
    }
    if (status === 200) return { ok: true, subscription: pickSubscription(body) };
    return { ok: false, ...describeFailure(status, body, 'Your plan details could not be loaded.') };
  });
}

export function markSubscriptionChanged() {
  invalidateUserData();
}
