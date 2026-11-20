import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { describeFailure, networkFailure, request } from './http';
import { pickAccess, pickRecommend } from '../lib/budgetUi';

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

export async function getBudgetAccess(token, { force = false } = {}) {
  const key = cacheKey(['budget-access', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/budget-optimization/access', {
      token,
    });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, access: pickAccess(body) };
    return {
      ok: false,
      ...describeFailure(status, body, `Budget access could not be loaded (HTTP ${status}).`),
    };
  });
}

export async function recommendBudget(token, mode) {
  const { status, body, networkError } = await request('/api/account/budget-optimization/recommend', {
    method: 'POST',
    token,
    body: { mode },
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, result: pickRecommend(body) };
  return {
    ok: false,
    ...describeFailure(status, body, 'Budget restaurant recommendations could not be loaded.'),
  };
}
