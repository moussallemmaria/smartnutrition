import Constants from 'expo-constants';
import { Platform } from 'react-native';
import { DEV_API_URL } from './devApiUrl';
import { resolveClientApiBaseUrl, trimUrl } from './lib/apiConfig';

// Single source of truth for the SmartNutrition ASP.NET Core API base URL.
//
// Priority (development):
// 1) EXPO_PUBLIC_API_URL (.env — written by Scripts/start-smartnutrition-dev.ps1)
// 2) app.config.js extra.apiUrl (reads the same .env)
// 3) DEV_API_URL (must stay null / non-hardcoded)
// 4) Web → localhost:5227; native last resort → Metro host :8081 (/api proxied)
//
// Presentation (EXPO_PUBLIC_API_ENV=presentation):
// Requires an explicit HTTPS EXPO_PUBLIC_API_URL. Never falls back to LAN/localhost.

const envName =
  trimUrl(process.env.EXPO_PUBLIC_API_ENV) ||
  trimUrl(Constants.expoConfig?.extra?.apiEnv) ||
  'development';

const resolved = resolveClientApiBaseUrl({
  envName,
  expoPublicApiUrl: process.env.EXPO_PUBLIC_API_URL || DEV_API_URL,
  extraApiUrl: Constants.expoConfig?.extra?.apiUrl,
  platform: Platform.OS,
  isDev: typeof __DEV__ === 'undefined' ? true : __DEV__,
  metroHostUri: Constants.expoConfig?.hostUri,
  apiPort: 5227,
});

export const API_ENV = resolved.envName;
export const API_BASE_URL = resolved.ok ? resolved.url : null;
export const API_CONFIG_ERROR = resolved.ok ? null : resolved.reason;
export const API_CONFIG_SOURCE = resolved.source || null;

if (__DEV__ && API_BASE_URL) {
  // Method + host only — never tokens.
  console.log(`[api] ${API_ENV} → ${API_BASE_URL} (${API_CONFIG_SOURCE || 'unknown'})`);
}
