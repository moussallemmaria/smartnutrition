import { describeFailure, networkFailure, request } from './http';
import { buildQuery, pickProfile, pickSearch } from '../lib/dietitianUi';

// FR-060. Matches Controllers/DietitianDirectoryController.cs. No user id is ever sent.

function unauthorized() {
  return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
}

export async function searchDietitians(token, filters = {}) {
  const { status, body, networkError } = await request(`/api/account/dietitians${buildQuery(filters)}`, { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, result: pickSearch(body) };
  return { ok: false, ...describeFailure(status, body, 'Dietitians could not be loaded.') };
}

export async function getDietitianProfile(token, dietitianId) {
  const { status, body, networkError } = await request(
    `/api/account/dietitians/${encodeURIComponent(dietitianId)}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    const profile = pickProfile(body);
    if (profile) return { ok: true, profile };
  }
  if (status === 404) return { ok: false, kind: 'warning', title: body?.title || 'That dietitian was not found.', fieldErrors: {}, errors: [] };
  return { ok: false, ...describeFailure(status, body, 'This dietitian could not be loaded.') };
}
