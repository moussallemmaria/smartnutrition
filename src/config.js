import Constants from 'expo-constants';
import { Platform } from 'react-native';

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
// Windows Firewall blocks SmartNutrition.exe on the LAN. Node is allowed, so the
// phone reaches the API through Scripts/dev-api-proxy.js on this port (run:
// `node Scripts/dev-api-proxy.js` while the API listens on 5227).
const PHONE_DEV_PORT = 5228;

function devBackendUrl() {
  const hostUri = Constants.expoConfig?.hostUri;
  if (hostUri) {
    const host = hostUri.split(':')[0];
    return `http://${host}:${PHONE_DEV_PORT}`;
  }

  // The browser bundle has no Metro host. Talk to the API directly; CORS allows
  // localhost/127.0.0.1 on Expo ports 8081-8090. Phones still use the proxy above.
  if (Platform.OS === 'web') {
    return `http://localhost:${BACKEND_DEV_PORT}`;
  }

  return null;
}

const configured = process.env.EXPO_PUBLIC_API_URL?.trim();

export const API_BASE_URL = (configured || (__DEV__ ? devBackendUrl() : null))?.replace(/\/+$/, '') ?? null;
