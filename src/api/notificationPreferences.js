import { normalizePreferences } from '../lib/planNotifications';
import { describeFailure, networkFailure, request } from './http';

// FR-079. Matches Controllers/NotificationPreferencesController.cs (Regular Users). Identity comes from the access
// token; only the four category switches are sent.

const PATH = '/api/account/notification-preferences';

function mapResponse({ status, body, networkError }, fallback) {
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.' };
  }
  if (status === 403) {
    return {
      ok: false,
      forbidden: true,
      kind: 'warning',
      title: body?.title || 'Meal, drink, plan and progress notifications are available to regular users.',
    };
  }
  if (status === 200) return { ok: true, preferences: normalizePreferences(body), isDefault: body?.isDefault === true, note: body?.note || '' };
  const fieldError = body?.errors && Object.values(body.errors).flat?.()?.[0];
  return { ok: false, ...describeFailure(status, body, fallback), ...(fieldError ? { title: fieldError } : {}) };
}

export async function getNotificationPreferences(token) {
  return mapResponse(await request(PATH, { token }), 'Notification settings could not be loaded.');
}

export async function saveNotificationPreferences(token, preferences) {
  const prefs = normalizePreferences(preferences);
  const response = await request(PATH, {
    method: 'PUT',
    token,
    retry: false,
    body: {
      mealReminders: prefs.mealReminders,
      drinkReminders: prefs.drinkReminders,
      newPlanNotices: prefs.newPlanNotices,
      progressNotices: prefs.progressNotices,
    },
  });
  return mapResponse(response, 'Notification settings could not be saved.');
}
