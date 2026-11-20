import { cacheKey, dedupe, invalidate, invalidateUserData, tokenPart } from '../lib/apiCache';
import { describeFailure, networkFailure, request } from './http';

// Matches Controllers/ProfileController.cs and Models/Profile/ProfileDtos.cs.
// The server takes the user from the token; no user id is ever sent.

export const PROFILE_FIELDS = [
  'fullName',
  'dateOfBirth',
  'gender',
  'heightCm',
  'weightKg',
  'activityLevel',
  'workoutType',
  'goal',
  'dailyBudget',
  'budgetCurrency',
  'preferredMealsPerDay',
  'planningPreferences',
  'allergenIds',
  'dietaryPreferenceIds',
  'cuisineIds',
  'foodDislikes',
  'medicalConditions',
];

function failure(status, body, fallbackTitle) {
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  return { ok: false, ...describeFailure(status, body, fallbackTitle, PROFILE_FIELDS) };
}

export async function getProfileOptions(token) {
  const { status, body, networkError } = await request('/api/profile/options', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 200) return { ok: true, options: body };
  return failure(status, body, 'The profile options could not be loaded.');
}

export async function getProfile(token, { force = false } = {}) {
  const key = cacheKey(['profile', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/profile', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 200) return { ok: true, profile: body };
    if (status === 404) return { ok: false, notFound: true };
    return failure(status, body, 'Your profile could not be loaded.');
  });
}

export async function saveProfile(token, values) {
  const { status, body, networkError } = await request('/api/profile', { method: 'PUT', body: values, token });
  if (networkError) return networkFailure(networkError);
  if (status === 200) {
    invalidateUserData();
    return { ok: true, profile: body };
  }
  return failure(status, body, 'Your profile could not be saved.');
}
