import { ACTIONS, KINDS, catalogPath, catalogQuery, catalogRequestBody, describeListResult } from '../lib/adminCatalogUi';
import { request } from './http';

// FR-077 Part 10. Matches Controllers/AdminFoodsController.cs and Controllers/AdminMealsController.cs. Never sends the
// caller's id or role (the server takes the administrator from the access token and checks the stored Admin role).
// Bodies hold only catalogRequestBody's fields; the item id is only in the path. No CatalogStatus, RetiredAt or actor
// is ever sent. Changes are not retried (retry: false). There is no delete.

/** One page of foods or meals: kindKey 'food' | 'meal', filters { search, status, page, pageSize }. */
export async function listAdminCatalog(token, kindKey, filters) {
  const kind = KINDS[kindKey];
  const result = await request(`${kind.base}${catalogQuery(filters)}`, { token });
  return describeListResult(kind, result);
}

/** Create, edit, retire or reactivate one food or meal. Retire and reactivate send no body. Raw result. */
export async function changeAdminCatalog(token, kindKey, action, id, body) {
  const kind = KINDS[kindKey];
  const path = catalogPath(kind, id, action);
  if (!path) return { status: 400, body: null, networkError: null };
  if (action === ACTIONS.create || action === ACTIONS.update) {
    return request(path, { method: action === ACTIONS.create ? 'POST' : 'PUT', token, body: catalogRequestBody(kind, action, body), retry: false });
  }
  return request(path, { method: 'POST', token, retry: false });
}
