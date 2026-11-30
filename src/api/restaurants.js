import { describeFailure, networkFailure, request } from './http';
import { pickAccess, pickRecommend, pickRestaurant, pickDish, pickSlotDishes } from '../lib/restaurantUi';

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

// FR-034. Suitable dishes for one meal of the plan that is set to ordering.
export async function getSlotRestaurantDishes(token, slotId) {
  const { status, body, networkError } = await request(
    `/api/account/restaurant-recommendations/slots/${encodeURIComponent(slotId)}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, result: pickSlotDishes(body) };
  return { ok: false, ...describeFailure(status, body, 'Restaurant dishes could not be loaded.') };
}

export async function getRestaurantAccess(token) {
  const { status, body, networkError } = await request('/api/account/restaurant-recommendations/access', {
    token,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, access: pickAccess(body) };
  return {
    ok: false,
    ...describeFailure(status, body, `Restaurant access could not be loaded (HTTP ${status}).`),
  };
}

export async function recommendRestaurants(token, { locationQuery, nameQuery } = {}) {
  const { status, body, networkError } = await request('/api/account/restaurant-recommendations/recommend', {
    method: 'POST',
    token,
    body: {
      locationQuery: locationQuery?.trim() ? locationQuery.trim() : null,
      nameQuery: nameQuery?.trim() ? nameQuery.trim() : null,
    },
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 402) {
    return {
      ok: false,
      subscriptionRequired: true,
      kind: 'warning',
      title: body?.title || 'A Premium subscription is required for that restaurant feature.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 200) return { ok: true, result: pickRecommend(body) };
  return {
    ok: false,
    ...describeFailure(status, body, `Restaurant recommendations could not be loaded (HTTP ${status}).`),
  };
}

export async function getRestaurantDetail(token, restaurantId) {
  const { status, body, networkError } = await request(
    `/api/account/restaurant-recommendations/restaurants/${encodeURIComponent(restaurantId)}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    return {
      ok: true,
      detail: {
        restaurant: pickRestaurant(body.restaurant),
        dishes: (body.dishes ?? []).map(pickDish).filter(Boolean),
        notes: Array.isArray(body.notes) ? body.notes.filter(Boolean) : [],
        osmAttribution: body.osmAttribution ?? '© OpenStreetMap contributors',
        osmAttributionUrl: body.osmAttributionUrl ?? 'https://www.openstreetmap.org/copyright',
      },
    };
  }
  return {
    ok: false,
    ...describeFailure(status, body, `Restaurant details could not be loaded (HTTP ${status}).`),
  };
}
