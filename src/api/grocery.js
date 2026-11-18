import { describeFailure, networkFailure, request } from './http';
import { pickAccess, pickItem, pickList } from '../lib/groceryUi';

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

export async function getGroceryAccess(token) {
  const { status, body, networkError } = await request('/api/account/grocery-lists/access', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, access: pickAccess(body) };
  return {
    ok: false,
    ...describeFailure(
      status,
      body,
      `Grocery list access could not be loaded (HTTP ${status}).`,
    ),
  };
}

export async function getCurrentGroceryList(token) {
  const { status, body, networkError } = await request('/api/account/grocery-lists/current', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 404) {
    return {
      ok: false,
      missing: true,
      kind: 'warning',
      title: body?.title || 'No grocery list yet.',
      fieldErrors: {},
      errors: [],
      noPlan: typeof body?.title === 'string' && body.title.toLowerCase().includes('meal plan'),
    };
  }
  if (status === 200) return { ok: true, list: pickList(body) };
  return { ok: false, ...describeFailure(status, body, 'The grocery list could not be loaded.') };
}

export async function generateGroceryList(token) {
  const { status, body, networkError } = await request('/api/account/grocery-lists/generate', {
    method: 'POST',
    token,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 201 || status === 200) return { ok: true, list: pickList(body) };
  if (status === 402) {
    return {
      ok: false,
      subscriptionRequired: true,
      kind: 'warning',
      title: body?.title || 'A Premium subscription is required for that grocery list feature.',
      fieldErrors: {},
      errors: [],
    };
  }
  return { ok: false, ...describeFailure(status, body, 'The grocery list could not be generated.') };
}

export async function setGroceryItemChecked(token, itemId, isChecked) {
  const { status, body, networkError } = await request(
    `/api/account/grocery-lists/items/${encodeURIComponent(itemId)}/checked`,
    { method: 'PUT', token, body: { isChecked } },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, item: pickItem(body) };
  return { ok: false, ...describeFailure(status, body, 'That grocery item could not be updated.') };
}
