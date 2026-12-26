// Body-photo multipart helpers for Expo SDK 58.
// Native: expo-file-system File + expo/fetch.
// Web: browser File/Blob + platform fetch.
// Never append React Native { uri, name, type } objects to FormData.

const { publicConnectionMessage } = require('./apiConfig');

const UPLOAD_TIMEOUT_MS = 120000;
const PHOTO_PATH_TEMPLATE = '/api/account/body-assessments/{id}/photos';
const PENDING_CLEANUP_TITLE =
  'The photo was removed from your assessment, but private Storage cleanup is still pending. You can retry cleanup without affecting your other views.';

function buildPhotoUploadUrl(baseUrl, assessmentId) {
  return `${baseUrl}/api/account/body-assessments/${assessmentId}/photos`;
}

function buildPhotoUploadHeaders(token) {
  return {
    Accept: 'application/json',
    Authorization: `Bearer ${token}`,
  };
}

function assertNotRnUriFormPart(part) {
  if (
    part &&
    typeof part === 'object' &&
    typeof part.uri === 'string' &&
    typeof part.name === 'string' &&
    typeof part.type === 'string' &&
    typeof part.bytes !== 'function' &&
    typeof part.arrayBuffer !== 'function'
  ) {
    throw new Error('Unsupported FormDataPart implementation');
  }
}

function buildNativePhotoFormData(view, expoFile, FormDataCtor = FormData) {
  assertNotRnUriFormPart(expoFile);
  const form = new FormDataCtor();
  form.append('view', view);
  form.append('file', expoFile);
  return form;
}

function buildWebPhotoFormData(view, webFile, FormDataCtor = FormData) {
  const form = new FormDataCtor();
  form.append('view', view);
  form.append('file', webFile);
  return form;
}

function describeNativeUploadParts(view, uri, expoFile) {
  const scheme =
    typeof uri === 'string' && uri.includes(':') ? uri.split(':')[0] : null;
  return {
    transport: 'expo-file-expo-fetch',
    fields: ['view', 'file'],
    view,
    fileKind: 'expo-file-system.File',
    fileName: expoFile?.name ?? null,
    uriScheme: scheme,
    contentTypeHeaderSet: false,
  };
}

function describeWebUploadParts(view, webFile) {
  return {
    transport: 'web-formdata',
    fields: ['view', 'file'],
    view,
    fileKind: 'browser-file',
    fileName: webFile?.name ?? null,
    mimeType: webFile?.type ?? null,
    contentTypeHeaderSet: false,
  };
}

function describeUploadHeaders(headers) {
  return {
    hasAcceptHeader: headers?.Accept === 'application/json',
    hasAuthorizationHeader: Boolean(headers?.Authorization),
    authorizationRedacted: headers?.Authorization ? 'Bearer [redacted]' : null,
    contentTypeHeaderSet: Object.keys(headers || {}).some(
      (key) => key.toLowerCase() === 'content-type',
    ),
  };
}

function mapPhotoUploadHttpResult(status, body) {
  if (status === 401) {
    return {
      ok: false,
      unauthorized: true,
      kind: 'warning',
      title: 'Your session has ended. Sign in again.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 200) {
    return { ok: true, complete: true, pendingCleanup: false, photo: body };
  }
  if (status === 202) {
    return {
      ok: true,
      complete: false,
      pendingCleanup: true,
      photo: body,
      kind: 'warning',
      title: PENDING_CLEANUP_TITLE,
      fieldErrors: {},
      errors: [],
    };
  }
  return {
    ok: false,
    httpError: true,
    status,
    body,
    kind: status === 503 ? 'warning' : 'danger',
    title: body?.title || 'The photo could not be uploaded.',
    fieldErrors: {},
    errors: [],
  };
}

async function executePhotoUpload({
  baseUrl,
  token,
  assessmentId,
  form,
  fetchImpl,
  timeoutMs = UPLOAD_TIMEOUT_MS,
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
    };
  }

  const headers = buildPhotoUploadHeaders(token);
  const url = buildPhotoUploadUrl(baseUrl, assessmentId);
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

    return mapPhotoUploadHttpResult(response.status, parsed);
  } catch (error) {
    if (error?.name === 'AbortError') {
      return {
        ok: false,
        timedOut: true,
        kind: 'danger',
        title: publicConnectionMessage(baseUrl)
          ? 'The upload took too long. Check your internet connection and try again.'
          : `The upload timed out after ${Math.round(timeoutMs / 1000)} seconds at ${baseUrl}. Use a smaller JPEG/PNG/WebP sample (under 5 MB) and confirm you are on the same Wi‑Fi as the computer.`,
        fieldErrors: {},
        errors: [],
      };
    }
    return {
      ok: false,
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
  UPLOAD_TIMEOUT_MS,
  PHOTO_PATH_TEMPLATE,
  PENDING_CLEANUP_TITLE,
  buildPhotoUploadUrl,
  buildPhotoUploadHeaders,
  assertNotRnUriFormPart,
  buildNativePhotoFormData,
  buildWebPhotoFormData,
  describeNativeUploadParts,
  describeWebUploadParts,
  describeUploadHeaders,
  mapPhotoUploadHttpResult,
  executePhotoUpload,
};
