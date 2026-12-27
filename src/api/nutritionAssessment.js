import { cacheKey, dedupe, invalidate, invalidateUserData, tokenPart } from '../lib/apiCache';
import { describeFailure, networkFailure, request } from './http';
import { pickAssessmentFields, pickReadiness } from '../lib/nutritionAssessmentUi';

function unauthorized() {
  return {
    ok: false,
    unauthorized: true,
    kind: 'warning',
    title: 'Your session has ended. Sign in again.',
    fieldErrors: {},
    errors: [],
    missingFields: [],
  };
}

function failure(status, body, fallbackTitle) {
  if (status === 401) return unauthorized();
  const base = describeFailure(status, body, fallbackTitle);
  const missing = body?.missingFields ?? body?.MissingFields ?? [];
  return {
    ok: false,
    ...base,
    missingFields: Array.isArray(missing) ? missing : [],
  };
}

export async function getNutritionAssessmentReadiness(token, { force = false } = {}) {
  const key = cacheKey(['readiness', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/nutrition-assessments/readiness', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 200) return { ok: true, readiness: pickReadiness(body) };
    return failure(status, body, 'Nutrition assessment readiness could not be loaded.');
  });
}

export async function getLatestNutritionAssessment(token) {
  const { status, body, networkError } = await request('/api/account/nutrition-assessments/latest', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 404) return { ok: true, assessment: null };
  if (status === 200) return { ok: true, assessment: pickAssessmentFields(body) };
  return failure(status, body, 'The nutrition assessment could not be loaded.');
}

export async function listNutritionAssessments(token) {
  const { status, body, networkError } = await request('/api/account/nutrition-assessments', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 200) {
    const items = body?.items ?? body?.Items ?? [];
    return { ok: true, items };
  }
  return failure(status, body, 'Previous nutrition assessments could not be loaded.');
}

export async function calculateNutritionAssessment(token) {
  const { status, body, networkError } = await request('/api/account/nutrition-assessments', {
    method: 'POST',
    token,
    // Sent once: a repeat would store a second one when only the answer was lost.
    retry: false,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 201 || status === 200) {
    const assessment = pickAssessmentFields(body);
    // FR-082. Targets changed: refresh cached readiness, plan, Home and grocery data.
    invalidateUserData();
    return { ok: true, assessment, expiredPlan: assessment?.expiredPlan ?? null };
  }
  return failure(status, body, 'The nutrition assessment could not be calculated.');
}
