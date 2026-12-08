import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { pickDietitianList, pickDietitianProfile } from '../lib/dietitianBrowseUi';
import { describeFailure, networkFailure, request } from './http';

// FR-060. Matches Controllers/DietitianBrowseController.cs. Never send a user id.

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

function buildQuery(filters = {}) {
  const params = new URLSearchParams();
  const entries = [
    ['q', filters.q],
    ['specialty', filters.specialty],
    ['language', filters.language],
    ['clinic', filters.clinic],
    ['currency', filters.currency],
  ];
  for (const [key, value] of entries) {
    if (value != null && String(value).trim() !== '') {
      params.set(key, String(value).trim());
    }
  }
  if (filters.offersOnline === true || filters.offersOnline === false) {
    params.set('offersOnline', String(filters.offersOnline));
  }
  if (filters.offersInPerson === true || filters.offersInPerson === false) {
    params.set('offersInPerson', String(filters.offersInPerson));
  }
  if (filters.hasOpenAvailability === true || filters.hasOpenAvailability === false) {
    params.set('hasOpenAvailability', String(filters.hasOpenAvailability));
  }
  if (filters.maxPrice != null && filters.maxPrice !== '') {
    params.set('maxPrice', String(filters.maxPrice));
  }
  const qs = params.toString();
  return qs ? `?${qs}` : '';
}

export async function listDietitians(token, filters = {}, { force = false } = {}) {
  const query = buildQuery(filters);
  const key = cacheKey(['dietitians', tokenPart(token), query]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(`/api/account/dietitians${query}`, { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, ...pickDietitianList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Dietitians could not be loaded.'),
    };
  });
}

export async function getDietitian(token, dietitianId, { force = false } = {}) {
  const key = cacheKey(['dietitian', tokenPart(token), dietitianId]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(
      `/api/account/dietitians/${encodeURIComponent(dietitianId)}`,
      { token },
    );
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, profile: pickDietitianProfile(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'That dietitian profile could not be loaded.'),
    };
  });
}
