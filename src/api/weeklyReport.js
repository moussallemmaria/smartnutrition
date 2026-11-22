import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { pickAccess, pickList, pickReport } from '../lib/weeklyReportUi';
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

export async function getWeeklyReportAccess(token, { force = false } = {}) {
  const key = cacheKey(['weekly-report-access', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/weekly-nutrition-reports/access', {
      token,
    });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, access: pickAccess(body) };
    return {
      ok: false,
      ...describeFailure(status, body, `Weekly report access could not be loaded (HTTP ${status}).`),
    };
  });
}

export async function getWeeklyReportLatest(token, { weekStart, force = false } = {}) {
  const key = cacheKey(['weekly-report-latest', tokenPart(token), weekStart || 'completed']);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const query = weekStart ? `?weekStart=${encodeURIComponent(weekStart)}` : '';
    const { status, body, networkError } = await request(
      `/api/account/weekly-nutrition-reports/latest${query}`,
      { token },
    );
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 402) {
      return {
        ok: false,
        premiumRequired: true,
        kind: 'warning',
        title: body?.title || 'Weekly nutrition reports are available on Premium.',
        fieldErrors: {},
        errors: [],
      };
    }
    if (status === 200) return { ok: true, report: pickReport(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Weekly nutrition report could not be loaded.'),
    };
  });
}

export async function listWeeklyReports(token, { force = false } = {}) {
  const key = cacheKey(['weekly-report-list', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/weekly-nutrition-reports', {
      token,
    });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 402) {
      return {
        ok: false,
        premiumRequired: true,
        kind: 'warning',
        title: body?.title || 'Weekly nutrition reports are available on Premium.',
        fieldErrors: {},
        errors: [],
      };
    }
    if (status === 200) return { ok: true, list: pickList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Weekly nutrition report history could not be loaded.'),
    };
  });
}

export function invalidateWeeklyReportCache() {
  invalidate('weekly-report-access');
  invalidate('weekly-report-latest');
  invalidate('weekly-report-list');
}
