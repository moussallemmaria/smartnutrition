import { cacheKey, dedupe, invalidate, invalidateUserData, tokenPart } from '../lib/apiCache';
import { describeFailure, networkFailure, request } from './http';
import { describePlanProblem, pickPlan, pickSelection } from '../lib/mealPlanUi';
import { pickDayWater } from '../lib/waterTrackingUi';

// FR-010 to FR-014. Matches Controllers/MealPlanController.cs. No user id is ever sent.

function unauthorized() {
  return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
}

export async function getMealPlanSettings(token) {
  const { status, body, networkError } = await request('/api/account/meal-plans/settings', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    return {
      ok: true,
      settings: {
        supportedPeriods: body?.supportedPeriods ?? [3, 7, 14],
        defaultPeriod: body?.defaultPeriod ?? 7,
        optionsPerMeal: body?.optionsPerMeal ?? 3,
      },
    };
  }
  return { ok: false, ...describeFailure(status, body, 'Plan settings could not be loaded.') };
}

export async function getCurrentMealPlan(token, { force = false } = {}) {
  const key = cacheKey(['meal-plan', 'current', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/meal-plans/current', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 404) return { ok: true, plan: null };
    if (status === 200) return { ok: true, plan: pickPlan(body) };
    return { ok: false, ...describeFailure(status, body, 'Your meal plan could not be loaded.') };
  });
}

// FR-082 live fix. Creating a plan is not idempotent: an automatic retry after a client timeout reached the server
// after the first request had already saved the plan, and was refused as an overlap. So no automatic retry, a longer
// timeout for this heavier request, and after a connection failure the cached data is dropped, because the plan may
// exist even though the answer was lost.
export const GENERATE_PLAN_TIMEOUT_MS = 90000;

export async function generateMealPlan(token, days) {
  const { status, body, networkError } = await request('/api/account/meal-plans', {
    method: 'POST',
    body: { days },
    token,
    retry: false,
    timeoutMs: GENERATE_PLAN_TIMEOUT_MS,
  });
  if (networkError) {
    invalidateUserData();
    return { ...networkFailure(networkError), mayHaveCreated: true };
  }
  if (status === 401) return unauthorized();
  if (status === 201 || status === 200) {
    invalidateUserData();
    return { ok: true, plan: pickPlan(body) };
  }
  if (status === 422) return { ok: false, ...describePlanProblem(body) };
  if (status === 409) {
    invalidateUserData();
    return { ok: false, conflict: true, ...describeFailure(status, body, 'Your meal plan could not be created.', ['days']) };
  }
  return { ok: false, ...describeFailure(status, body, 'Your meal plan could not be created.', ['days']) };
}

export async function selectMeal(token, slotId, mealId) {
  const { status, body, networkError } = await request(
    `/api/account/meal-plans/slots/${encodeURIComponent(slotId)}/selection`,
    { method: 'PUT', body: { mealId }, token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    invalidateUserData();
    return { ok: true, ...pickSelection(body) };
  }
  return { ok: false, ...describeFailure(status, body, 'Your choice could not be saved.', ['mealId']) };
}

// FR-057. Make a day a free day (no meal schedule) or give it its meals back.
export async function setFlexibleDay(token, planDayId, isFlexible) {
  const { status, body, networkError } = await request(
    `/api/account/meal-plans/days/${encodeURIComponent(planDayId)}/flexible`,
    { method: 'PUT', body: { isFlexible }, token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    invalidateUserData();
    return { ok: true, plan: pickPlan(body) };
  }
  if (status === 402) {
    return { ok: false, kind: 'warning', title: body?.title || 'This needs Premium.', fieldErrors: {}, errors: [] };
  }
  return { ok: false, ...describeFailure(status, body, 'This day could not be changed.', ['isFlexible']) };
}

// FR-034. Cook a meal at home or order it from a restaurant. Not a meal change.
export async function setPreparationMode(token, slotId, mode) {
  const { status, body, networkError } = await request(
    `/api/account/meal-plans/slots/${encodeURIComponent(slotId)}/preparation-mode`,
    { method: 'PUT', body: { mode }, token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    invalidateUserData();
    return { ok: true, ...pickSelection(body) };
  }
  return { ok: false, ...describeFailure(status, body, 'This meal could not be switched.', ['mode']) };
}

// FR-044. Mark a scheduled water intake Completed (or undo to Planned).
export async function setWaterIntakeStatus(token, planDayId, scheduledWaterId, status) {
  const { status: httpStatus, body, networkError } = await request(
    `/api/account/meal-plans/days/${encodeURIComponent(planDayId)}/water/${encodeURIComponent(scheduledWaterId)}/status`,
    { method: 'PUT', body: { status }, token },
  );
  if (networkError) return networkFailure(networkError);
  if (httpStatus === 401) return unauthorized();
  if (httpStatus === 200) {
    invalidateUserData();
    return {
      ok: true,
      planDayId: body?.planDayId ?? planDayId,
      date: body?.date ?? null,
      water: pickDayWater(body?.water),
    };
  }
  return { ok: false, ...describeFailure(httpStatus, body, 'This water intake could not be updated.', ['status']) };
}

// FR-043. Mark a scheduled meal Completed / Planned / Skipped (separate from FR-014 selection).
export async function setMealSlotStatus(token, slotId, status) {
  const { status: httpStatus, body, networkError } = await request(
    `/api/account/meal-plans/slots/${encodeURIComponent(slotId)}/status`,
    { method: 'PUT', body: { status }, token },
  );
  if (networkError) return networkFailure(networkError);
  if (httpStatus === 401) return unauthorized();
  if (httpStatus === 200) {
    invalidateUserData();
    return { ok: true, ...pickSelection(body) };
  }
  return { ok: false, ...describeFailure(httpStatus, body, 'This meal could not be updated.', ['status']) };
}

// FR-015. New options for one meal; counts toward the one free change per day.
export async function requestNewOptions(token, slotId) {
  const { status, body, networkError } = await request(
    `/api/account/meal-plans/slots/${encodeURIComponent(slotId)}/new-options`,
    // Sent once: a repeat would use up a second meal change.
    { method: 'POST', token, retry: false },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) {
    invalidateUserData();
    return { ok: true, ...pickSelection(body) };
  }
  // FR-017. Today's free change is used and no subscription covers another one.
  if (status === 402) {
    return {
      ok: false,
      subscriptionRequired: true,
      kind: 'warning',
      title: body?.title || "You've used today's free meal change. New options for more meals today need a Premium subscription.",
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 422) {
    return { ok: false, kind: 'warning', title: body?.title || 'No other options fit your restrictions.', fieldErrors: {}, errors: [] };
  }
  return { ok: false, ...describeFailure(status, body, 'New options could not be loaded.') };
}
