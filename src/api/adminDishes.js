import { classifyAdminResponse } from '../lib/adminUi';
import { ACTIONS, DISH_MESSAGES, adminDishesQuery, dishPath, dishRequestBody, pickDishList } from '../lib/adminDishesUi';
import { describeFailure, networkFailure, request } from './http';

// FR-077 Part 9E. Matches Controllers/AdminDishesController.cs. Never sends the caller's id or role (the server takes
// the administrator from the access token and checks the stored Admin role). Bodies hold only validateDishForm's
// fields: create adds restaurantId; an edit never sends a restaurant, and sends the dish's current name unchanged.
// No CatalogStatus, LastUpdatedAt, RetiredAt, dish id or actor is ever sent; the dish id is only in the path.
// Changes are not retried (retry: false). There is no delete.

function failure(status, body, fallback, extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback), ...extra };
}

/** One page of the dish directory: { search, restaurantId, status, page, pageSize }. */
export async function listAdminDishes(token, filters) {
  const result = await request(`/api/admin/dishes${adminDishesQuery(filters)}`, { token });
  const { status, body, networkError, retryAfterSeconds } = result;
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ...networkFailure(networkError || DISH_MESSAGES.listFailed), connection: true };
    case 'unauthorized':
      return failure(status, body, DISH_MESSAGES.sessionEnded, { unauthorized: true });
    case 'forbidden':
      return failure(status, body, DISH_MESSAGES.forbidden, { forbidden: true, kind: 'warning' });
    case 'invalid':
      return failure(status, body, DISH_MESSAGES.listFailed, { invalid: true, kind: 'warning' });
    case 'rateLimited':
      return failure(status, body, DISH_MESSAGES.listFailed, { rateLimited: true, retryAfterSeconds });
    case 'unavailable':
      return failure(status, body, DISH_MESSAGES.listFailed, { unavailable: true, retryAfterSeconds });
    case 'ok': {
      const value = pickDishList(body);
      if (value) return { ok: true, value };
      return failure(status, body, DISH_MESSAGES.listFailed);
    }
    default:
      return failure(status, body, DISH_MESSAGES.listFailed);
  }
}

/**
 * Create, edit, retire or reactivate one dish. Retire and reactivate send no body. Returns the raw result for
 * describeMutationResult.
 */
export async function changeAdminDish(token, action, dishId, body) {
  if (action === ACTIONS.create) {
    return request('/api/admin/dishes', { method: 'POST', token, body: dishRequestBody(action, body), retry: false });
  }
  const path = dishPath(dishId, action);
  if (!path) return { status: 400, body: null, networkError: null };
  if (action === ACTIONS.update) {
    return request(path, { method: 'PUT', token, body: dishRequestBody(action, body), retry: false });
  }
  return request(path, { method: 'POST', token, retry: false });
}
