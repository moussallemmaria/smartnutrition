import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { pickAccess, pickAnalytics } from '../lib/progressUi';
import { describeFailure, networkFailure, request } from './http';

function unauthorized() {
  return {
    ok: false,
    unauthorized: true,
    kind: 'warning',
    title: 'Your session has ended. Sign in again.',
    fieldErrors: {},
    errors: [],
  };
}

export async function getProgressAccess(token, { force = false } = {}) {
  const key = cacheKey(['progress-access', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/progress-analytics/access', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, access: pickAccess(body) };
    return {
      ok: false,
      ...describeFailure(status, body, `Progress access could not be loaded (HTTP ${status}).`),
    };
  });
}

export async function getProgressAnalytics(token, { days = 7, force = false } = {}) {
  const key = cacheKey(['progress-analytics', tokenPart(token), String(days)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const query = days ? `?days=${encodeURIComponent(days)}` : '';
    const { status, body, networkError } = await request(`/api/account/progress-analytics${query}`, { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, analytics: pickAnalytics(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Progress analytics could not be loaded.'),
    };
  });
}
