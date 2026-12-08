import { Platform } from 'react-native';
import * as SecureStore from 'expo-secure-store';
import { PENDING_OAUTH_KEY } from './oauthFlow';

/**
 * Short-lived PKCE verifier + state for the in-flight OAuth attempt.
 * Never stores access/refresh tokens.
 * claimPendingOAuth is single-use: first caller wins.
 */

const webStore = {
  getItemAsync: async (key) => {
    try {
      return globalThis.sessionStorage?.getItem(key) ?? null;
    } catch {
      return null;
    }
  },
  setItemAsync: async (key, value) => {
    globalThis.sessionStorage?.setItem(key, value);
  },
  deleteItemAsync: async (key) => {
    globalThis.sessionStorage?.removeItem(key);
  },
};

const store = Platform.OS === 'web' ? webStore : SecureStore;
const MAX_AGE_MS = 15 * 60 * 1000;

/** Serialize claim/clear so callback route and browser return cannot both consume. */
let claimLock = Promise.resolve();

export async function savePendingOAuth(pending) {
  const payload = {
    ...pending,
    savedAt: Date.now(),
  };
  await store.setItemAsync(PENDING_OAUTH_KEY, JSON.stringify(payload));
  return payload;
}

export async function loadPendingOAuth() {
  try {
    const raw = await store.getItemAsync(PENDING_OAUTH_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw);
    if (!parsed?.state || !parsed?.codeVerifier) return null;
    if (Date.now() - Number(parsed.savedAt || parsed.createdAt || 0) > MAX_AGE_MS) {
      await clearPendingOAuth();
      return null;
    }
    return parsed;
  } catch {
    return null;
  }
}

/**
 * Atomically load and clear pending OAuth material (single-use).
 */
export async function claimPendingOAuth() {
  const run = claimLock.then(async () => {
    const pending = await loadPendingOAuth();
    if (!pending) return null;
    await clearPendingOAuth();
    return pending;
  });
  claimLock = run.then(
    () => undefined,
    () => undefined,
  );
  return run;
}

export async function clearPendingOAuth() {
  try {
    await store.deleteItemAsync(PENDING_OAUTH_KEY);
  } catch {
    // ignore
  }
}
