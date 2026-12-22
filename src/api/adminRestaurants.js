import { ADMIN_MESSAGES, classifyAdminResponse } from '../lib/adminUi';
import { ACTIONS, RESTAURANT_MESSAGES, adminRestaurantsQuery, pickRestaurantList, restaurantPath } from '../lib/adminRestaurantsUi';
import { describeFailure, networkFailure, request } from './http';

// FR-077 Part 9E. Matches Controllers/AdminRestaurantsController.cs. Never sends the caller's id or role (the server
// takes the administrator from the access token and checks the stored Admin role), and never sends ExternalReference,
// status, times or ids in a body: the restaurant id is only in the path. Changes are not retried (retry: false).
// There is no delete.

function failure(status, body, fallback, extra = {}) {
  return { ok: false, ...describeFailure(status, body, fallback), ...extra };
}

/** One page of the restaurant directory: { search, status, page, pageSize }. Same mapping as the other admin lists. */
export async function listAdminRestaurants(token, filters) {
  const result = await request(`/api/admin/restaurants${adminRestaurantsQuery(filters)}`, { token });
  const { status, body, networkError, retryAfterSeconds } = result;
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ...networkFailure(networkError || RESTAURANT_MESSAGES.listFailed), connection: true };
    case 'unauthorized':
      return failure(status, body, RESTAURANT_MESSAGES.sessionEnded, { unauthorized: true });
    case 'forbidden':
      return failure(status, body, ADMIN_MESSAGES.forbidden, { forbidden: true, kind: 'warning' });
    case 'invalid':
      return failure(status, body, RESTAURANT_MESSAGES.listFailed, { invalid: true, kind: 'warning' });
    case 'rateLimited':
      return failure(status, body, RESTAURANT_MESSAGES.listFailed, { rateLimited: true, retryAfterSeconds });
    case 'unavailable':
      return failure(status, body, RESTAURANT_MESSAGES.listFailed, { unavailable: true, retryAfterSeconds });
    case 'ok': {
      const value = pickRestaurantList(body);
      if (value) return { ok: true, value };
      return failure(status, body, RESTAURANT_MESSAGES.listFailed);
    }
    default:
      return failure(status, body, RESTAURANT_MESSAGES.listFailed);
  }
}

/**
 * Create, edit, retire or reactivate one restaurant. Create and edit send exactly validateRestaurantForm's
 * { name, location } (edit sends location null to clear it); retire and reactivate send no body. Returns the raw
 * result for describeMutationResult.
 */
export async function changeAdminRestaurant(token, action, restaurantId, body) {
  if (action === ACTIONS.create) {
    const payload = { name: body?.name, ...(body?.location ? { location: body.location } : {}) };
    return request('/api/admin/restaurants', { method: 'POST', token, body: payload, retry: false });
  }
  const path = restaurantPath(restaurantId, action);
  if (!path) return { status: 400, body: null, networkError: null };
  if (action === ACTIONS.update) {
    return request(path, { method: 'PUT', token, body: { name: body?.name, location: body?.location ?? null }, retry: false });
  }
  return request(path, { method: 'POST', token, retry: false });
}
