// FR-024 food-photo multipart helpers for Expo SDK 58.
// Native: expo-file-system File + expo/fetch.
// Web: browser File/Blob + platform fetch.
// Never append React Native { uri, name, type } objects to FormData.

const { assertNotRnUriFormPart } = require('./bodyPhotoUpload');

const ANALYZE_TIMEOUT_MS = 120000;
const ANALYZE_PATH = '/api/account/food-photo-analyses';

function buildAnalyzeUrl(baseUrl) {
  return `${baseUrl}${ANALYZE_PATH}`;
}

function buildAnalyzeHeaders(token) {
  return {
    Accept: 'application/json',
    Authorization: `Bearer ${token}`,
  };
}

function buildNativeFoodPhotoFormData(expoFile, FormDataCtor = FormData) {
  assertNotRnUriFormPart(expoFile);
  const form = new FormDataCtor();
  form.append('photo', expoFile);
  return form;
}

function buildWebFoodPhotoFormData(webFile, FormDataCtor = FormData) {
  const form = new FormDataCtor();
  form.append('photo', webFile);
  return form;
}

function describeNativeFoodPhotoParts(uri, expoFile) {
  const scheme =
    typeof uri === 'string' && uri.includes(':') ? uri.split(':')[0] : null;
  return {
    transport: 'expo-file-expo-fetch',
    fields: ['photo'],
    fileKind: 'expo-file-system.File',
    fileName: expoFile?.name ?? null,
    uriScheme: scheme,
    contentTypeHeaderSet: false,
  };
}

function describeWebFoodPhotoParts(webFile) {
  return {
    transport: 'web-formdata',
    fields: ['photo'],
    fileKind: 'browser-file',
    fileName: webFile?.name ?? null,
    mimeType: webFile?.type ?? null,
    contentTypeHeaderSet: false,
  };
}

function describeAnalyzeRequestTarget(baseUrl) {
  let host = null;
  try {
    host = baseUrl ? new URL(baseUrl).host : null;
  } catch {
    host = null;
  }
  return {
    host,
    method: 'POST',
    path: ANALYZE_PATH,
  };
}

function describeAnalyzeHeaders(headers) {
  return {
    hasAcceptHeader: headers?.Accept === 'application/json',
    hasAuthorizationHeader: Boolean(headers?.Authorization),
    authorizationRedacted: headers?.Authorization ? 'Bearer [redacted]' : null,
    contentTypeHeaderSet: Object.keys(headers || {}).some(
      (key) => key.toLowerCase() === 'content-type',
    ),
  };
}

async function executeFoodPhotoAnalyze({
  baseUrl,
  token,
  form,
  fetchImpl,
  timeoutMs = ANALYZE_TIMEOUT_MS,
  AbortControllerCtor = AbortController,
  setTimeoutFn = setTimeout,
  clearTimeoutFn = clearTimeout,
}) {
  if (!baseUrl) {
    return {
      ok: false,
      kind: 'danger',
      title: 'The server address is not configured. Set EXPO_PUBLIC_API_URL in your .env file.',
      fieldErrors: {},
      errors: [],
      networkError: true,
    };
  }

  const headers = buildAnalyzeHeaders(token);
  const url = buildAnalyzeUrl(baseUrl);
  const controller = new AbortControllerCtor();
  const timer = setTimeoutFn(() => controller.abort(), timeoutMs);

  try {
    const response = await fetchImpl(url, {
      method: 'POST',
      headers,
      body: form,
      signal: controller.signal,
    });

    let parsed = null;
    try {
      parsed = await response.json();
    } catch {
      parsed = null;
    }

    return {
      ok: response.status === 200 || response.status === 201,
      status: response.status,
      body: parsed,
      timedOut: false,
      networkError: false,
    };
  } catch (error) {
    if (error?.name === 'AbortError') {
      return {
        ok: false,
        timedOut: true,
        networkError: false,
        kind: 'danger',
        title: 'The analysis timed out. Try again with a clearer photo.',
        fieldErrors: {},
        errors: [],
      };
    }
    return {
      ok: false,
      timedOut: false,
      networkError: true,
      error,
      kind: 'danger',
      title: `Could not reach the server at ${baseUrl}.`,
      fieldErrors: {},
      errors: [],
    };
  } finally {
    clearTimeoutFn(timer);
  }
}

module.exports = {
  ANALYZE_TIMEOUT_MS,
  ANALYZE_PATH,
  assertNotRnUriFormPart,
  buildAnalyzeUrl,
  buildAnalyzeHeaders,
  buildNativeFoodPhotoFormData,
  buildWebFoodPhotoFormData,
  describeNativeFoodPhotoParts,
  describeWebFoodPhotoParts,
  describeAnalyzeRequestTarget,
  describeAnalyzeHeaders,
  executeFoodPhotoAnalyze,
};
