import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import { invalidateAll } from './lib/apiCache';

// On a phone this stays in the iOS Keychain / Android Keystore.
// The browser has no secure store, so the same session lives in sessionStorage for this tab.
// Only the access token is stored; when it expires the user signs in again.
// FR-003: signing in clears cached account reads so the next sync is server-truth.
const SESSION_KEY = 'smartnutrition.session';
const EXPIRY_MARGIN_MS = 30 * 1000;

const webStore = {
  getItemAsync: async (key) => sessionStorage.getItem(key),
  setItemAsync: async (key, value) => {
    sessionStorage.setItem(key, value);
  },
  deleteItemAsync: async (key) => {
    sessionStorage.removeItem(key);
  },
};

const store = Platform.OS === 'web' ? webStore : SecureStore;

/** In-memory mirror so every screen does not wait on SecureStore / sessionStorage. */
let memorySession = null;

export async function saveSession(session) {
  invalidateAll();
  const expiresAt = Date.now() + (Number(session.expiresIn) || 3600) * 1000;
  const stored = { accessToken: session.accessToken, expiresAt, user: session.user };
  memorySession = stored;
  await store.setItemAsync(SESSION_KEY, JSON.stringify(stored));
}

export async function loadSession() {
  if (
    memorySession?.accessToken
    && memorySession.expiresAt > Date.now() + EXPIRY_MARGIN_MS
  ) {
    return memorySession;
  }

  let stored = null;
  try {
    const raw = await store.getItemAsync(SESSION_KEY);
    stored = raw ? JSON.parse(raw) : null;
  } catch {
    stored = null;
  }

  if (!stored?.accessToken || !(stored.expiresAt > Date.now() + EXPIRY_MARGIN_MS)) {
    if (stored || memorySession) await clearSession();
    return null;
  }
  memorySession = stored;
  return stored;
}

export async function clearSession() {
  memorySession = null;
  invalidateAll();
  try {
    await store.deleteItemAsync(SESSION_KEY);
  } catch {
    // Nothing stored.
  }
}
