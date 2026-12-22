// FR-077 Part 10. System Administrator AI settings (Controllers/AdminAiSettingsController.cs):
// GET /api/admin/ai-settings -> { assistant, foodPhoto }; PUT /api/admin/ai-settings/{assistant|food-photo} with exactly
// { enabled, model, timeoutSeconds }. A null model or timeout means "use the configuration default". Pure logic for
// src/app/admin/ai-settings.js. The allowed models and the timeout range come from the server only; nothing here names a
// model. The server never returns credentials, and this module never sends or shows any.
const { classifyAdminResponse } = require('./adminUi.js');

const FEATURES = Object.freeze([
  Object.freeze({ key: 'assistant', field: 'assistant', label: 'AI Assistant' }),
  Object.freeze({ key: 'food-photo', field: 'foodPhoto', label: 'Food Photo Analysis' }),
]);
const TIMEOUT_MODES = Object.freeze({ default: 'default', custom: 'custom' });

const AI_MESSAGES = Object.freeze({
  loadFailed: 'AI settings could not be loaded.',
  unavailable: 'AI settings are unavailable. Try again shortly.',
  saveUnavailable: 'AI settings could not be changed right now. Nothing was changed. Try again shortly.',
  forbidden: 'Only an active System Administrator can manage AI settings.',
  sessionEnded: 'Your session has ended. Sign in again.',
  invalid: 'Check the AI settings.',
  notFound: 'This AI feature was not found.',
  connection: "The server could not be reached, so we can't tell whether the change was saved. The settings have been reloaded; check them before trying again.",
  failed: 'The AI settings could not be saved.',
  modelInvalid: 'Choose one of the allowed models.',
  timeoutRequired: 'Enter a timeout in whole seconds, or use the configuration default.',
  timeoutRange: (min, max) => `Use a timeout from ${min} to ${max} seconds.`,
  noChanges: 'Nothing to save: these settings are already in effect.',
  saved: (label, enabled) => `${label} settings were saved. ${label} is ${enabled ? 'on' : 'off'}.`,
  noCredentials: 'Provider credentials are not configured on the server, so this feature stays unavailable to users even when it is on.',
});

const text = (value) => (typeof value === 'string' ? value : '');
const positiveInt = (value) => (Number.isInteger(value) && value > 0 ? value : null);

function pickFeature(item, key) {
  if (!item || typeof item !== 'object') return null;
  const allowedModels = Array.isArray(item.allowedModels) ? item.allowedModels.filter((model) => typeof model === 'string' && model) : [];
  const min = positiveInt(item.minTimeoutSeconds);
  const max = positiveInt(item.maxTimeoutSeconds);
  const timeoutSeconds = positiveInt(item.timeoutSeconds);
  const configuredTimeoutSeconds = positiveInt(item.configuredTimeoutSeconds);
  if (typeof item.enabled !== 'boolean' || !text(item.model) || !text(item.configuredModel) || allowedModels.length === 0
      || !min || !max || min > max || !timeoutSeconds || !configuredTimeoutSeconds) {
    return null;
  }
  return {
    feature: text(item.feature) || key,
    enabled: item.enabled,
    providerConfigured: item.providerConfigured === true,
    model: item.model,
    modelOverridden: item.modelOverridden === true,
    configuredModel: item.configuredModel,
    allowedModels,
    timeoutSeconds,
    timeoutOverridden: item.timeoutOverridden === true,
    configuredTimeoutSeconds,
    minTimeoutSeconds: min,
    maxTimeoutSeconds: max,
    updatedAt: text(item.updatedAt) || null,
  };
}

/** { assistant, foodPhoto } from the GET body, or null when the body is not the expected shape. */
function pickAiSettings(body) {
  const assistant = pickFeature(body?.assistant, 'assistant');
  const foodPhoto = pickFeature(body?.foodPhoto, 'food-photo');
  return assistant && foodPhoto ? { assistant, foodPhoto } : null;
}

/** The editable form for one feature. model null = configuration default. */
function formFromSettings(settings) {
  return {
    enabled: settings.enabled,
    model: settings.modelOverridden ? settings.model : null,
    timeoutMode: settings.timeoutOverridden ? TIMEOUT_MODES.custom : TIMEOUT_MODES.default,
    timeoutText: String(settings.timeoutSeconds),
    errors: {},
  };
}

/** Checks the form against the server's own allowlist and range; returns exactly the PUT body. */
function validateAiForm(settings, form) {
  const errors = {};
  const enabled = form?.enabled === true;
  const model = form?.model ?? null;
  if (model !== null && !settings.allowedModels.includes(model)) errors.model = AI_MESSAGES.modelInvalid;
  let timeoutSeconds = null;
  if (form?.timeoutMode === TIMEOUT_MODES.custom) {
    const raw = text(form.timeoutText).trim();
    if (!/^\d{1,4}$/.test(raw)) {
      errors.timeoutSeconds = AI_MESSAGES.timeoutRequired;
    } else {
      timeoutSeconds = Number(raw);
      if (timeoutSeconds < settings.minTimeoutSeconds || timeoutSeconds > settings.maxTimeoutSeconds) {
        errors.timeoutSeconds = AI_MESSAGES.timeoutRange(settings.minTimeoutSeconds, settings.maxTimeoutSeconds);
      }
    }
  }
  if (Object.keys(errors).length > 0) return { ok: false, errors };
  return { ok: true, body: { enabled, model, timeoutSeconds } };
}

/** Whether the checked body differs from what the server reports as stored. */
function isUnchanged(settings, body) {
  return body.enabled === settings.enabled
    && body.model === (settings.modelOverridden ? settings.model : null)
    && body.timeoutSeconds === (settings.timeoutOverridden ? settings.timeoutSeconds : null);
}

/** Rows shown for one feature (current effective values). */
function aiSummaryRows(settings) {
  return [
    ['Status', settings.enabled ? 'On' : 'Off'],
    ['Model', settings.modelOverridden ? settings.model : `${settings.configuredModel} (configuration default)`],
    ['Timeout', settings.timeoutOverridden ? `${settings.timeoutSeconds} seconds` : `${settings.configuredTimeoutSeconds} seconds (configuration default)`],
    ['Provider credentials', settings.providerConfigured ? 'Configured' : 'Not configured'],
  ];
}

function fieldErrors(body) {
  const errors = {};
  const source = body && typeof body.errors === 'object' && body.errors ? body.errors : {};
  for (const [key, messages] of Object.entries(source)) {
    const field = { enabled: 'enabled', model: 'model', timeoutseconds: 'timeoutSeconds' }[key.toLowerCase()];
    if (field && Array.isArray(messages) && typeof messages[0] === 'string') errors[field] = messages[0].slice(0, 200);
  }
  return errors;
}

/** What the screen shows after loading. */
function describeLoadResult(result) {
  switch (classifyAdminResponse(result)) {
    case 'ok': {
      const value = pickAiSettings(result.body);
      return value ? { ok: true, value } : { ok: false, kind: 'danger', title: AI_MESSAGES.loadFailed };
    }
    case 'connection':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.loadFailed, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.sessionEnded, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.forbidden, forbidden: true };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.unavailable, unavailable: true };
    default:
      return { ok: false, kind: 'danger', title: AI_MESSAGES.loadFailed };
  }
}

/** What the screen shows after saving one feature. refresh: reload both features from the server. */
function describeSaveResult(feature, result) {
  if (result?.status === 200) {
    const value = pickFeature(result.body, feature.key);
    if (value) return { ok: true, kind: 'success', title: AI_MESSAGES.saved(feature.label, value.enabled), value, refresh: false };
    return { ok: true, kind: 'success', title: AI_MESSAGES.saved(feature.label, result.body?.enabled === true), refresh: true };
  }
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.connection, refresh: true, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.sessionEnded, refresh: false, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.forbidden, refresh: false, forbidden: true };
    case 'invalid':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.invalid, refresh: true, invalid: true, errors: fieldErrors(result.body) };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: AI_MESSAGES.saveUnavailable, refresh: false, unavailable: true };
    default:
      if (result?.status === 404) return { ok: false, kind: 'warning', title: AI_MESSAGES.notFound, refresh: true, notFound: true };
      return { ok: false, kind: 'danger', title: AI_MESSAGES.failed, refresh: true };
  }
}

// One save at a time; repeated taps while a request runs are ignored. submit(featureKey, body) -> request result.
function createAiSettingsRunner({ submit, refresh, onBusyChange } = {}) {
  let busy = false;
  const setBusy = (value) => {
    busy = value;
    if (typeof onBusyChange === 'function') onBusyChange(value);
  };
  return {
    get busy() {
      return busy;
    },
    async save(feature, settings, form) {
      if (busy) return { status: 'busy' };
      if (!FEATURES.includes(feature) || !settings) return { status: 'invalid', errors: {} };
      const checked = validateAiForm(settings, form);
      if (!checked.ok) return { status: 'invalid', errors: checked.errors };
      if (isUnchanged(settings, checked.body)) {
        return { status: 'done', outcome: { ok: true, kind: 'success', title: AI_MESSAGES.noChanges, refresh: false, unchanged: true } };
      }
      setBusy(true);
      try {
        let result;
        try {
          result = await submit(feature.key, checked.body);
        } catch {
          result = { status: 0, body: null, networkError: 'request failed' };
        }
        const outcome = describeSaveResult(feature, result);
        if (outcome.refresh && typeof refresh === 'function') {
          try {
            await refresh();
          } catch {
            // The message already says what happened.
          }
        }
        return { status: 'done', outcome };
      } finally {
        setBusy(false);
      }
    },
  };
}

module.exports = {
  AI_MESSAGES,
  FEATURES,
  TIMEOUT_MODES,
  aiSummaryRows,
  createAiSettingsRunner,
  describeLoadResult,
  describeSaveResult,
  formFromSettings,
  isUnchanged,
  pickAiSettings,
  pickFeature,
  validateAiForm,
};
