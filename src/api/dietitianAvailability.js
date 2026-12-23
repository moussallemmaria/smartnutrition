import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { pickAvailabilityList, pickAvailabilitySlot } from '../lib/dietitianAvailabilityUi';
import { describeFailure, networkFailure, request } from './http';

// FR-062. Matches Controllers/DietitianAvailabilityController.cs.
// Never send a dietitian id — the server derives identity from the access token.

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

function forbidden(body) {
  return {
    ok: false,
    forbidden: true,
    kind: 'warning',
    title: body?.title || 'Availability management is for dietitian accounts.',
    hint: body?.detail || body?.hint || null,
    fieldErrors: {},
    errors: [],
  };
}

function notFound(body, fallback) {
  return {
    ok: false,
    notFound: true,
    kind: 'warning',
    title: body?.title || fallback,
    hint: body?.detail || body?.hint || null,
    fieldErrors: {},
    errors: [],
  };
}

function invalidateAvailabilityCaches(token) {
  invalidate(cacheKey(['dietitian-availability', tokenPart(token)]));
}

export async function listDietitianAvailability(token, { force = false } = {}) {
  const key = cacheKey(['dietitian-availability', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/availability', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 403) return forbidden(body);
    if (status === 200) return { ok: true, ...pickAvailabilityList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Availability could not be loaded.'),
    };
  });
}

export async function createDietitianAvailability(token, payload) {
  const { status, body, networkError } = await request('/api/account/availability', {
    method: 'POST',
    token,
    body: payload,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 200) {
    invalidateAvailabilityCaches(token);
    return { ok: true, slot: pickAvailabilitySlot(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'Availability could not be created.'),
  };
}

export async function updateDietitianAvailability(token, availabilityId, payload) {
  const { status, body, networkError } = await request(
    `/api/account/availability/${encodeURIComponent(availabilityId)}`,
    {
      method: 'PUT',
      token,
      body: payload,
    },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That availability slot was not found.');
  if (status === 200) {
    invalidateAvailabilityCaches(token);
    return { ok: true, slot: pickAvailabilitySlot(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'Availability could not be updated.'),
  };
}

export async function removeDietitianAvailability(token, availabilityId) {
  const { status, body, networkError } = await request(
    `/api/account/availability/${encodeURIComponent(availabilityId)}/remove`,
    { method: 'POST', token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That availability slot was not found.');
  if (status === 200) {
    invalidateAvailabilityCaches(token);
    return { ok: true, slot: pickAvailabilitySlot(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'Availability could not be removed.'),
  };
}
