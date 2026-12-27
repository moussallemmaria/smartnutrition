import { Platform } from 'react-native';
import { fetch as expoFetch } from 'expo/fetch';
import { File } from 'expo-file-system';
import { API_BASE_URL } from '../config';
import { publicConnectionMessage } from '../lib/apiConfig';
import { invalidateUserData } from '../lib/apiCache';
import { pickAccess, pickAnalysis, pickSummaries } from '../lib/foodPhotoUi';
import {
  ANALYZE_TIMEOUT_MS,
  buildAnalyzeHeaders,
  buildNativeFoodPhotoFormData,
  buildWebFoodPhotoFormData,
  describeAnalyzeHeaders,
  describeAnalyzeRequestTarget,
  describeNativeFoodPhotoParts,
  describeWebFoodPhotoParts,
  executeFoodPhotoAnalyze,
} from '../lib/foodPhotoUpload';
import { describeThrownError, describeUri } from '../lib/uploadErrorDiag';
import { describeFailure, networkFailure, request } from './http';

// Plain wording on a public server; null in local development, where the technical text helps.
function unreachable(baseUrl) {
  const plain = publicConnectionMessage(baseUrl);
  return plain && `${plain.title} ${plain.hint}`;
}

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

function diag(message, detail) {
  if (detail === undefined) console.log(`[fr024-analyze] ${message}`);
  else console.log(`[fr024-analyze] ${message}`, detail);
}

export async function getFoodPhotoAccess(token) {
  const { status, body, networkError } = await request('/api/account/food-photo-analyses/access', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, access: pickAccess(body) };
  return { ok: false, ...describeFailure(status, body, 'Food photo access could not be loaded.') };
}

export async function listFoodPhotoAnalyses(token) {
  const { status, body, networkError } = await request('/api/account/food-photo-analyses', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, analyses: pickSummaries(body) };
  return { ok: false, ...describeFailure(status, body, 'Food photo history could not be loaded.') };
}

export async function getFoodPhotoAnalysis(token, analysisId) {
  const { status, body, networkError } = await request(
    `/api/account/food-photo-analyses/${encodeURIComponent(analysisId)}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 404) {
    return { ok: false, kind: 'warning', title: 'That food photo analysis was not found.', fieldErrors: {}, errors: [] };
  }
  if (status === 200) return { ok: true, analysis: pickAnalysis(body) };
  return { ok: false, ...describeFailure(status, body, 'The analysis could not be loaded.') };
}

// FR-042. Correct food name / portion on a pending analysis before confirm.
export async function correctFoodPhotoItems(token, analysisId, items) {
  const { status, body, networkError } = await request(
    `/api/account/food-photo-analyses/${encodeURIComponent(analysisId)}/items`,
    { method: 'PUT', token, body: { items } },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 404) {
    return {
      ok: false,
      kind: 'warning',
      title: 'That food photo analysis was not found.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 400) {
    return {
      ok: false,
      ...describeFailure(status, body, 'Those corrections could not be saved.', [
        'items',
        'description',
        'quantityGrams',
      ]),
    };
  }
  if (status === 200) {
    return { ok: true, analysis: pickAnalysis(body) };
  }
  return { ok: false, ...describeFailure(status, body, 'Those corrections could not be saved.') };
}

// FR-041. Confirm pending analysis into the caller's daily food log.
export async function confirmFoodPhotoAnalysis(token, analysisId) {
  const { status, body, networkError } = await request(
    `/api/account/food-photo-analyses/${encodeURIComponent(analysisId)}/confirm`,
    { method: 'POST', token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 404) {
    return {
      ok: false,
      kind: 'warning',
      title: 'That food photo analysis was not found.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 400) {
    return {
      ok: false,
      ...describeFailure(status, body, 'This analysis cannot be confirmed.', ['analysis']),
    };
  }
  if (status === 200) {
    invalidateUserData();
    return { ok: true, analysis: pickAnalysis(body) };
  }
  return { ok: false, ...describeFailure(status, body, 'The analysis could not be confirmed.') };
}

function mapAnalyzeResponse(status, parsed) {
  if (status === 401) return unauthorized();
  if (status === 201 || status === 200) {
    return { ok: true, analysis: pickAnalysis(parsed) };
  }
  if (status === 402) {
    return {
      ok: false,
      subscriptionRequired: true,
      kind: 'warning',
      title:
        parsed?.title ||
        "You've used the Free plan's food photo analysis allowance. More analyses need Premium.",
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 503) {
    return {
      ok: false,
      providerUnavailable: true,
      kind: 'warning',
      title: parsed?.title || 'Food photo analysis is temporarily unavailable.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 400) {
    // FR-024: the server puts the specific reason (e.g. no food detected) under errors.photo; show it as the title.
    const failure = describeFailure(status, parsed, 'Check the photo and try again.', ['photo']);
    return { ok: false, ...failure, title: failure.fieldErrors.photo || failure.title };
  }
  return { ok: false, ...describeFailure(status, parsed, 'The food photo could not be analyzed.') };
}

// Expo SDK 58: append a real File (native) or browser File (web). Do NOT append RN { uri, name, type }.
export async function analyzeFoodPhoto(token, file, deps = {}) {
  const {
    platform = Platform.OS,
    createExpoFile = (uri) => new File(uri),
    nativeFetch = expoFetch,
    webFetch = globalThis.fetch.bind(globalThis),
    FormDataCtor = FormData,
    timeoutMs = ANALYZE_TIMEOUT_MS,
    baseUrl = API_BASE_URL,
    runAnalyze = executeFoodPhotoAnalyze,
  } = deps;

  if (!baseUrl) {
    return networkFailure('The server address is not configured. Set EXPO_PUBLIC_API_URL in your .env file.');
  }

  const headers = buildAnalyzeHeaders(token);
  let form;
  let fetchImpl;

  try {
    if (platform === 'web') {
      if (!file?.webFile) {
        return networkFailure('Choose a food photo first.');
      }
      form = buildWebFoodPhotoFormData(file.webFile, FormDataCtor);
      fetchImpl = webFetch;
      diag('request target', describeAnalyzeRequestTarget(baseUrl));
      diag('FormData constructed', describeWebFoodPhotoParts(file.webFile));
    } else {
      if (!file?.uri) {
        return networkFailure('Choose a food photo first.');
      }
      const expoFile = createExpoFile(file.uri);
      form = buildNativeFoodPhotoFormData(expoFile, FormDataCtor);
      fetchImpl = nativeFetch;
      diag('request target', describeAnalyzeRequestTarget(baseUrl));
      diag('FormData constructed', {
        ...describeNativeFoodPhotoParts(file.uri, expoFile),
        picked: {
          ...describeUri(file.uri),
          mimeType: file.mimeType || null,
          namePresent: Boolean(file.name),
        },
      });
    }
  } catch (error) {
    const thrown = describeThrownError(error);
    diag('FormData construction failed', thrown);
    const detail = thrown.message ? ` (${thrown.name || 'Error'}: ${thrown.message})` : '';
    return networkFailure(
      `Could not prepare the food photo upload.${detail} Use a JPEG, PNG, or WebP from your library and try again.`,
    );
  }

  diag('upload fetch started', {
    timeoutMs,
    ...describeAnalyzeHeaders(headers),
  });

  try {
    const result = await runAnalyze({
      baseUrl,
      token,
      form,
      fetchImpl,
      timeoutMs,
    });

    if (result.timedOut) {
      diag('upload fetch error', { name: 'AbortError', message: 'The operation was aborted.' });
      return networkFailure(result.title || 'The analysis timed out. Try again with a clearer photo.');
    }
    if (result.networkError) {
      const thrown = describeThrownError(result.error);
      diag('upload fetch error', thrown);
      const detail = thrown.message ? ` (${thrown.name || 'Error'}: ${thrown.message})` : '';
      return networkFailure(
        unreachable(baseUrl) || `Could not reach the server at ${baseUrl}.${detail} Check that the API proxy is running on port 5228, the backend on 5227, and that your phone is on the same Wi‑Fi as the computer.`,
      );
    }

    diag('upload HTTP response', {
      status: result.status,
      ok: Boolean(result.ok),
      hasBody: result.body != null,
    });

    return mapAnalyzeResponse(result.status, result.body);
  } catch (error) {
    const thrown = describeThrownError(error);
    diag('upload fetch error', thrown);
    const detail = thrown.message ? ` (${thrown.name || 'Error'}: ${thrown.message})` : '';
    return networkFailure(
      unreachable(baseUrl) || `Could not reach the server at ${baseUrl}.${detail} Check that the API proxy is running on port 5228, the backend on 5227, and that your phone is on the same Wi‑Fi as the computer.`,
    );
  }
}
