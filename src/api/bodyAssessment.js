import { Platform } from 'react-native';
import { fetch as expoFetch } from 'expo/fetch';
import { File } from 'expo-file-system';
import { API_BASE_URL } from '../config';
import { describeFailure, networkFailure, request } from './http';
import {
  describeRequestUrl,
  describeThrownError,
} from '../lib/uploadErrorDiag';
import {
  UPLOAD_TIMEOUT_MS,
  buildNativePhotoFormData,
  buildPhotoUploadHeaders,
  buildWebPhotoFormData,
  describeNativeUploadParts,
  describeUploadHeaders,
  describeWebUploadParts,
  executePhotoUpload,
  mapPhotoUploadHttpResult,
} from '../lib/bodyPhotoUpload';

export async function createBodyAssessment(token) {
  const { status, body, networkError } = await request('/api/account/body-assessments', { method: 'POST', token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  if (status === 201 || status === 200) return { ok: true, assessment: body };
  return { ok: false, ...describeFailure(status, body, 'The body assessment could not be created.') };
}

export async function getLatestBodyAssessment(token) {
  const { status, body, networkError } = await request('/api/account/body-assessments/latest', { method: 'GET', token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  if (status === 404) return { ok: true, assessment: null };
  if (status === 200) return { ok: true, assessment: body };
  return { ok: false, ...describeFailure(status, body, 'The body assessment could not be loaded.') };
}

export async function uploadBodyPhoto(token, assessmentId, view, file, deps = {}) {
  const diag = (message, detail) => {
    if (detail === undefined) console.log(`[fr006-upload] ${message}`);
    else console.log(`[fr006-upload] ${message}`, detail);
  };

  const {
    platform = Platform.OS,
    createExpoFile = (uri) => new File(uri),
    nativeFetch = expoFetch,
    webFetch = globalThis.fetch.bind(globalThis),
    FormDataCtor = FormData,
    timeoutMs = UPLOAD_TIMEOUT_MS,
    baseUrl = API_BASE_URL,
    runUpload = executePhotoUpload,
  } = deps;

  if (!baseUrl) {
    return networkFailure('The server address is not configured. Set EXPO_PUBLIC_API_URL in your .env file.');
  }

  const headers = buildPhotoUploadHeaders(token);
  let form;
  let fetchImpl;

  if (platform === 'web') {
    form = buildWebPhotoFormData(view, file, FormDataCtor);
    fetchImpl = webFetch;
    diag('request target', describeRequestUrl(baseUrl, assessmentId));
    diag('FormData constructed', describeWebUploadParts(view, file));
  } else {
    // Expo SDK 58: append a real expo-file-system File. Do NOT append RN { uri, name, type }.
    const expoFile = createExpoFile(file?.uri);
    form = buildNativePhotoFormData(view, expoFile, FormDataCtor);
    fetchImpl = nativeFetch;
    diag('request target', describeRequestUrl(baseUrl, assessmentId));
    diag('FormData constructed', describeNativeUploadParts(view, file?.uri, expoFile));
  }

  diag('upload fetch started', {
    timeoutMs,
    ...describeUploadHeaders(headers),
  });

  try {
    const result = await runUpload({
      baseUrl,
      token,
      assessmentId,
      form,
      fetchImpl,
      timeoutMs,
    });

    if (result.timedOut) {
      diag('upload fetch error', { name: 'AbortError', message: 'The operation was aborted.' });
      return networkFailure(result.title);
    }
    if (result.networkError) {
      const thrown = describeThrownError(result.error);
      diag('upload fetch error', thrown);
      const detail = thrown.message ? ` (${thrown.name || 'Error'}: ${thrown.message})` : '';
      return networkFailure(
        `Could not reach the server at ${baseUrl}.${detail} Check that the API proxy is running on port 5228, the backend on 5227, and that your phone is on the same Wi‑Fi as the computer.`,
      );
    }

    const status = result.unauthorized
      ? 401
      : result.complete
        ? 200
        : result.pendingCleanup
          ? 202
          : result.status;
    diag('upload HTTP response', {
      status,
      ok: Boolean(result.ok),
      hasBody: result.photo != null || result.body != null,
      kind: result.pendingCleanup
        ? 'accepted-pending-cleanup'
        : result.ok
          ? 'success'
          : 'http-error',
    });

    if (result.httpError) {
      return { ok: false, ...describeFailure(result.status, result.body, 'The photo could not be uploaded.') };
    }

    const {
      httpError: _httpError,
      status: _status,
      body: _body,
      timedOut: _timedOut,
      networkError: _networkError,
      error: _error,
      ...publicResult
    } = result;
    return publicResult;
  } catch (error) {
    // Defensive: FormData construction (e.g. RN uri object) must not escape unsanitized.
    const thrown = describeThrownError(error);
    diag('upload fetch error', thrown);
    const detail = thrown.message ? ` (${thrown.name || 'Error'}: ${thrown.message})` : '';
    return networkFailure(
      `Could not reach the server at ${baseUrl}.${detail} Check that the API proxy is running on port 5228, the backend on 5227, and that your phone is on the same Wi‑Fi as the computer.`,
    );
  }
}

function photoMutationResult(status, body, failureTitle) {
  if (status === 200 || status === 202 || status === 401) {
    return mapPhotoUploadHttpResult(status, body);
  }
  return { ok: false, ...describeFailure(status, body, failureTitle) };
}

export async function removeBodyPhoto(token, assessmentId, view) {
  const { status, body, networkError } = await request(
    `/api/account/body-assessments/${assessmentId}/photos/${encodeURIComponent(view)}`,
    { method: 'DELETE', token },
  );
  if (networkError) return networkFailure(networkError);
  return photoMutationResult(status, body, 'The photo could not be removed.');
}

export async function retryBodyPhotoCleanup(token, assessmentId, cleanupId) {
  const { status, body, networkError } = await request(
    `/api/account/body-assessments/${assessmentId}/photo-cleanups/${cleanupId}/retry`,
    { method: 'POST', token },
  );
  if (networkError) return networkFailure(networkError);
  return photoMutationResult(status, body, 'Storage cleanup could not be retried.');
}

export async function analyzeBodyAssessment(token, assessmentId) {
  const { status, body, networkError } = await request(`/api/account/body-assessments/${assessmentId}/analyze`, {
    method: 'POST',
    token,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  if (status === 200) return { ok: true, analysis: body };
  return { ok: false, ...describeFailure(status, body, 'The demonstration could not be run.') };
}

// FR-007 / BR-024. Save or delete photographs for one assessment.
export async function setBodyPhotoRetention(token, assessmentId, retainPhotos) {
  const { status, body, networkError } = await request(
    `/api/account/body-assessments/${assessmentId}/photo-retention`,
    {
      method: 'PUT',
      token,
      body: { retainPhotos: Boolean(retainPhotos) },
    },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  if (status === 200) {
    return { ok: true, pendingCleanup: false, assessment: body };
  }
  if (status === 202) {
    return { ok: true, pendingCleanup: true, assessment: body };
  }
  return { ok: false, ...describeFailure(status, body, 'The photo retention choice could not be saved.') };
}
