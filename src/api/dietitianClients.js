import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import {
  pickAssignableList,
  pickAssignmentAction,
  pickClientDetail,
  pickClientList,
} from '../lib/dietitianClientUi';
import { describeFailure, networkFailure, request } from './http';

// FR-061. Matches Controllers/DietitianClientController.cs.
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
    title: body?.title || 'Client management is for dietitian accounts.',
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

function invalidateClientCaches(token, clientId) {
  const part = tokenPart(token);
  invalidate(cacheKey(['dietitian-clients', part, '']));
  invalidate(cacheKey(['dietitian-clients-assignable', part]));
  if (clientId) {
    invalidate(cacheKey(['dietitian-client', part, clientId]));
  }
}

export async function listDietitianClients(token, { q, force = false } = {}) {
  const query = q != null && String(q).trim() !== '' ? `?q=${encodeURIComponent(String(q).trim())}` : '';
  const key = cacheKey(['dietitian-clients', tokenPart(token), query]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(`/api/account/clients${query}`, { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 403) return forbidden(body);
    if (status === 200) return { ok: true, ...pickClientList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Clients could not be loaded.'),
    };
  });
}

export async function listAssignableClients(token, { force = false } = {}) {
  const key = cacheKey(['dietitian-clients-assignable', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/clients/assignable', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 403) return forbidden(body);
    if (status === 200) return { ok: true, ...pickAssignableList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Assignable clients could not be loaded.'),
    };
  });
}

export async function getDietitianClient(token, clientId, { force = false } = {}) {
  const key = cacheKey(['dietitian-client', tokenPart(token), clientId]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(
      `/api/account/clients/${encodeURIComponent(clientId)}`,
      { token },
    );
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 403) return forbidden(body);
    if (status === 404) return notFound(body, 'That client is not assigned to you.');
    if (status === 200) {
      const detail = pickClientDetail(body);
      if (!detail) {
        return {
          ok: false,
          kind: 'error',
          title: 'Client details were incomplete.',
          fieldErrors: {},
          errors: [],
        };
      }
      return { ok: true, detail };
    }
    return {
      ok: false,
      ...describeFailure(status, body, 'Client details could not be loaded.'),
    };
  });
}

export async function createClientAssignment(token, clientId) {
  const { status, body, networkError } = await request(
    `/api/account/clients/${encodeURIComponent(clientId)}/assignment`,
    { method: 'POST', token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That client was not found.');
  if (status === 200) {
    invalidateClientCaches(token, clientId);
    return { ok: true, assignment: pickAssignmentAction(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'The assignment could not be created.'),
  };
}

export async function endClientAssignment(token, clientId) {
  const { status, body, networkError } = await request(
    `/api/account/clients/${encodeURIComponent(clientId)}/assignment/end`,
    { method: 'POST', token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That client is not assigned to you.');
  if (status === 200) {
    invalidateClientCaches(token, clientId);
    return { ok: true, assignment: pickAssignmentAction(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'The assignment could not be ended.'),
  };
}
