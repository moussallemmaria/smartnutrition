import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { pickFavoriteStatus, pickFavoritesList } from '../lib/favoritesUi';
import { describeFailure, networkFailure, request } from './http';

// FR-031. Matches Controllers/FavoriteMealController.cs. Never send a user id.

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

function invalidateFavorites(token) {
  invalidate(cacheKey(['favorites', tokenPart(token)]));
  invalidate(cacheKey(['favorite-status', tokenPart(token)]));
}

export async function listFavorites(token, { force = false } = {}) {
  const key = cacheKey(['favorites', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/favorites', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, ...pickFavoritesList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Favorites could not be loaded.'),
    };
  });
}

export async function getFavoriteStatus(token, mealId, { force = false } = {}) {
  const key = cacheKey(['favorite-status', tokenPart(token), mealId]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(
      `/api/account/favorites/${encodeURIComponent(mealId)}/status`,
      { token },
    );
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, ...pickFavoriteStatus(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Favorite status could not be loaded.'),
    };
  });
}

export async function addFavorite(token, mealId) {
  const { status, body, networkError } = await request('/api/account/favorites', {
    method: 'POST',
    body: { mealId },
    token,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    invalidateFavorites(token);
    // Plan option hearts also depend on meal-plan payload; drop only plan cache for this account.
    invalidate(cacheKey(['meal-plan', 'current', tokenPart(token)]));
    return { ok: true, ...pickFavoriteStatus(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'That meal could not be saved to favorites.'),
  };
}

export async function removeFavorite(token, mealId) {
  const { status, body, networkError } = await request(
    `/api/account/favorites/${encodeURIComponent(mealId)}`,
    { method: 'DELETE', token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    invalidateFavorites(token);
    invalidate(cacheKey(['meal-plan', 'current', tokenPart(token)]));
    return { ok: true, ...pickFavoriteStatus(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'That meal could not be removed from favorites.'),
  };
}

export async function toggleFavorite(token, mealId, currentlyFavorite) {
  return currentlyFavorite ? removeFavorite(token, mealId) : addFavorite(token, mealId);
}
