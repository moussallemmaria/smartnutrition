import Constants from 'expo-constants';
import { Platform } from 'react-native';
import { DEV_API_URL } from './devApiUrl';

// Base URL of the SmartNutrition ASP.NET Core backend (no trailing slash).
//
// Priority:
// 1) EXPO_PUBLIC_API_URL (.env — restart Expo after changing it)
// 2) app.config.js extra.apiUrl
// 3) src/devApiUrl.js (guaranteed in the JS bundle for device testing)
// 4) Metro host + port 8081 (metro.config.js proxies /api → :5227)
const BACKEND_DEV_PORT = 5227;
const PHONE_DEV_PORT = 8081;

function metroDevUrl() {
  const hostUri = Constants.expoConfig?.hostUri;
  if (hostUri) {
    const host = hostUri.split(':')[0];
    // Tunnel / exp hostnames are not the API. Keep using the baked DEV URL.
    if (host && !host.includes('exp.direct') && !host.includes('expo.dev')) {
      return `http://${host}:${PHONE_DEV_PORT}`;
    }
  }

  if (Platform.OS === 'web') {
    return `http://localhost:${BACKEND_DEV_PORT}`;
  }

  return null;
}

function trimUrl(value) {
  return value?.trim()?.replace(/\/+$/, '') || null;
}

const configured =
  trimUrl(process.env.EXPO_PUBLIC_API_URL) ||
  trimUrl(Constants.expoConfig?.extra?.apiUrl) ||
  trimUrl(DEV_API_URL);

// On a physical phone, prefer the explicit tunnel/dev URL. Metro LAN :8081 is only
// a last resort because many home routers block phone→PC client traffic.
export const API_BASE_URL =
  configured || (__DEV__ ? metroDevUrl() : null);
