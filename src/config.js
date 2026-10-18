import Constants from 'expo-constants';

// Base URL of the SmartNutrition ASP.NET Core backend (no trailing slash).
//
// Set EXPO_PUBLIC_API_URL in a local `.env` file to choose it explicitly
// (see `.env.example`). On a physical iPhone this must be the computer's LAN
// address, e.g. http://192.168.1.20:5227 — `localhost` would point at the phone.
//
// When it is unset during development, the app reuses the LAN host that Metro
// is served from and the backend's HTTP port from Properties/launchSettings.json.
// Restart `npx expo start` after editing `.env`.
const BACKEND_DEV_PORT = 5227;

function devBackendUrl() {
  const hostUri = Constants.expoConfig?.hostUri;
  if (!hostUri) {
    return null;
  }
  const host = hostUri.split(':')[0];
  return `http://${host}:${BACKEND_DEV_PORT}`;
}

const configured = process.env.EXPO_PUBLIC_API_URL?.trim();

export const API_BASE_URL = (configured || (__DEV__ ? devBackendUrl() : null))?.replace(/\/+$/, '') ?? null;
