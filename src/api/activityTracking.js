import { request } from './http';
import { pickSummary } from '../lib/activityTracking';

function failure(body, networkError, fallbackTitle) {
  if (networkError) {
    return {
      ok: false,
      kind: 'error',
      title: 'Could not reach the server.',
      detail: networkError.message || 'Check your connection and try again.',
    };
  }
  const title =
    body?.title
    || body?.errors?.activity?.[0]
    || fallbackTitle;
  return {
    ok: false,
    kind: 'error',
    title,
    detail: body?.detail || null,
  };
}

export async function getActivityTrackingSummary(token, { days = 7 } = {}) {
  const query = new URLSearchParams({ days: String(days) }).toString();
  const { status, body, networkError } = await request(`/api/account/activity-tracking?${query}`, { token });
  if (status === 401) return { ok: false, unauthorized: true };
  if (status < 200 || status >= 300) {
    return failure(body, networkError, 'Activity tracking could not be loaded.');
  }
  return { ok: true, summary: pickSummary(body) };
}

export async function syncActivitySteps(token, payload) {
  const { status, body, networkError } = await request('/api/account/activity-tracking/sync', {
    method: 'POST',
    token,
    body: payload,
  });
  if (status === 401) return { ok: false, unauthorized: true };
  if (status < 200 || status >= 300) {
    return failure(body, networkError, 'Activity sync failed.');
  }
  return {
    ok: true,
    day: {
      activityDate: body?.activityDate,
      activityType: body?.activityType,
      source: body?.source,
      steps: Number(body?.steps ?? 0),
    },
  };
}
