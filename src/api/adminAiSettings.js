import { request } from './http';

// FR-077 Part 10. Matches Controllers/AdminAiSettingsController.cs. Never sends the caller's id or role (the server takes
// the administrator from the access token). PUT sends exactly { enabled, model, timeoutSeconds } (the server refuses any
// other member); null model or timeout = configuration default. Changes are not retried (retry: false). Results are
// returned raw for describeLoadResult / describeSaveResult in src/lib/adminAiSettingsUi.js.

const FEATURE_KEYS = ['assistant', 'food-photo'];

export function getAdminAiSettings(token) {
  return request('/api/admin/ai-settings', { token });
}

export function saveAdminAiFeature(token, featureKey, body) {
  if (!FEATURE_KEYS.includes(featureKey)) return Promise.resolve({ status: 404, body: null, networkError: null });
  const payload = {
    enabled: body?.enabled === true,
    model: typeof body?.model === 'string' ? body.model : null,
    timeoutSeconds: Number.isInteger(body?.timeoutSeconds) ? body.timeoutSeconds : null,
  };
  return request(`/api/admin/ai-settings/${featureKey}`, { method: 'PUT', token, body: payload, retry: false });
}
