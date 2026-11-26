import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { pickEligibility, pickRecipe } from '../lib/homeCookingUi';
import { describeFailure, networkFailure, request } from './http';

// FR-032. Matches Controllers/HomeCookingController.cs. Never send a user id.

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

export async function getRecipeEligibility(token, mealId, { force = false } = {}) {
  const key = cacheKey(['recipe-eligibility', tokenPart(token), mealId]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(
      `/api/account/recipes/${encodeURIComponent(mealId)}/eligibility`,
      { token },
    );
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 200) return { ok: true, ...pickEligibility(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Recipe availability could not be checked.'),
    };
  });
}

export async function getRecipe(token, mealId, { force = false } = {}) {
  const key = cacheKey(['recipe', tokenPart(token), mealId]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(
      `/api/account/recipes/${encodeURIComponent(mealId)}`,
      { token },
    );
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 404 || status === 422) {
      return {
        ok: false,
        unavailable: true,
        ...describeFailure(
          status,
          body,
          'A complete home-cooking recipe is not available for this meal. Usable preparation instructions may be missing.',
        ),
      };
    }
    if (status === 200) return { ok: true, recipe: pickRecipe(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'The recipe could not be loaded.'),
    };
  });
}
