// FR-080 Progress Photos API. The owner is always the signed-in user (from the token); no user id is sent.
// Upload reuses the FR-024 multipart pattern: expo-file-system File + expo/fetch on native, browser File on web.
import { Platform } from 'react-native';
import { fetch as expoFetch } from 'expo/fetch';
import { File } from 'expo-file-system';
import { API_BASE_URL } from '../config';
import { buildNativeFoodPhotoFormData, buildWebFoodPhotoFormData } from '../lib/foodPhotoUpload';
import { MESSAGES, describePhotoFailure, pickPhotos } from '../lib/progressPhotosUi';
import { networkFailure, request } from './http';

const PATH = '/api/account/progress-photos';
const UPLOAD_TIMEOUT_MS = 60000;

function unauthorized() {
  return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.' };
}

function failure(status, body, fallback) {
  return { ok: false, status, kind: 'warning', title: describePhotoFailure(status, body, fallback) };
}

export async function listProgressPhotos(token) {
  const { status, body, networkError } = await request(PATH, { token, retry: false });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, photos: pickPhotos(body) };
  return failure(status, body, MESSAGES.loadFailed);
}

export async function deleteProgressPhoto(token, photoId) {
  const { status, body, networkError } = await request(`${PATH}/${encodeURIComponent(photoId)}`, {
    method: 'DELETE',
    token,
    retry: false,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true };
  return failure(status, body, MESSAGES.deleteFailed);
}

export async function uploadProgressPhoto(token, file, deps = {}) {
  const {
    platform = Platform.OS,
    createExpoFile = (uri) => new File(uri),
    nativeFetch = expoFetch,
    webFetch = globalThis.fetch?.bind(globalThis),
    FormDataCtor = FormData,
    baseUrl = API_BASE_URL,
    timeoutMs = UPLOAD_TIMEOUT_MS,
  } = deps;

  if (!baseUrl) return networkFailure('The server address is not configured. Set EXPO_PUBLIC_API_URL in your .env file.');

  let form;
  let fetchImpl;
  try {
    if (platform === 'web') {
      if (!file?.webFile) return { ok: false, kind: 'warning', title: 'Choose a photo first.' };
      form = buildWebFoodPhotoFormData(file.webFile, FormDataCtor);
      fetchImpl = webFetch;
    } else {
      if (!file?.uri) return { ok: false, kind: 'warning', title: 'Choose a photo first.' };
      form = buildNativeFoodPhotoFormData(createExpoFile(file.uri), FormDataCtor);
      fetchImpl = nativeFetch;
    }
  } catch {
    return { ok: false, kind: 'warning', title: 'Could not prepare the photo. Use a JPEG, PNG or WebP and try again.' };
  }

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const response = await fetchImpl(`${baseUrl}${PATH}`, {
      method: 'POST',
      headers: { Accept: 'application/json', Authorization: `Bearer ${token}` },
      body: form,
      signal: controller.signal,
    });
    let body = null;
    try {
      body = await response.json();
    } catch {
      body = null;
    }
    if (response.status === 401) return unauthorized();
    if (response.status === 201 || response.status === 200) return { ok: true };
    return failure(response.status, body, MESSAGES.uploadFailed);
  } catch (error) {
    if (error?.name === 'AbortError') return { ok: false, kind: 'warning', title: 'The upload timed out. Nothing was saved. Try again.' };
    return networkFailure(`Could not reach the server at ${baseUrl}.`);
  } finally {
    clearTimeout(timer);
  }
}
