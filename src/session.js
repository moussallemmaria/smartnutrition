import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import { invalidateAll } from './lib/apiCache';

/**
 * Session persistence for email/password and OAuth.
 * Native: SecureStore. Web: sessionStorage.
 * Stores access token, refresh token, expiry, and user summary.
 * FR-003: signing in clears cached account reads so the next sync is server-truth.
 */

const SESSION_KEY = 'smartnutrition.session';
const EXPIRY_MARGIN_MS = 60 * 1000;
const REFRESH_SKEW_MS = 120 * 1000;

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

/** The same device storage as the session (FR-083 new-registration marker, src/lib/newRegistration.js). */
export const deviceSecureStore = store;

/** In-memory mirror so every screen does not wait on SecureStore / sessionStorage. */
let memorySession = null;
let refreshInFlight = null;

function normalizeStored(raw) {
  if (!raw?.accessToken) return null;
  const expiresAt =
    typeof raw.expiresAt === 'number'
      ? raw.expiresAt
      : Date.now() + (Number(raw.expiresIn) || 3600) * 1000;
  return {
    accessToken: raw.accessToken,
    refreshToken: raw.refreshToken || null,
    expiresAt,
    user: raw.user || null,
  };
}

export async function saveSession(session) {
  invalidateAll();
  const expiresAt =
    typeof session.expiresAt === 'number'
      ? session.expiresAt
      : Date.now() + (Number(session.expiresIn) || 3600) * 1000;
  const stored = {
    accessToken: session.accessToken,
    refreshToken: session.refreshToken || null,
    expiresAt,
    user: session.user || null,
  };
  memorySession = stored;
  await store.setItemAsync(SESSION_KEY, JSON.stringify(stored));
  return stored;
}

async function readStoredSession() {
  if (memorySession?.accessToken) return memorySession;
  try {
    const raw = await store.getItemAsync(SESSION_KEY);
    const parsed = raw ? JSON.parse(raw) : null;
    memorySession = normalizeStored(parsed);
    return memorySession;
  } catch {
    memorySession = null;
    return null;
  }
}

function isFresh(session, marginMs = EXPIRY_MARGIN_MS) {
  return Boolean(session?.accessToken && session.expiresAt > Date.now() + marginMs);
}

function needsRefresh(session) {
  if (!session?.accessToken) return false;
  if (!session.refreshToken) return !isFresh(session, EXPIRY_MARGIN_MS);
  return session.expiresAt <= Date.now() + REFRESH_SKEW_MS;
}

async function defaultRefreshRequest(refreshToken) {
  // Lazy import avoids a circular dependency with api/auth at module load.
  const { refreshSession } = await import('./api/auth');
  return refreshSession(refreshToken);
}

async function defaultSignOutRequest({ accessToken, refreshToken }) {
  const { revokeSession } = await import('./api/auth');
  return revokeSession({ accessToken, refreshToken, scope: 'local' });
}

/**
 * Loads the session, refreshing with the refresh token when near expiry.
 * Legacy sessions without a refresh token still work until access expiry.
 */
export async function loadSession(options = {}) {
  const refreshSessionRequest = options.refreshSessionRequest || defaultRefreshRequest;
  const stored = await readStoredSession();
  if (!stored?.accessToken) {
    memorySession = null;
    return null;
  }

  if (isFresh(stored, EXPIRY_MARGIN_MS) && !needsRefresh(stored)) {
    memorySession = stored;
    return stored;
  }

  if (!stored.refreshToken) {
    if (!isFresh(stored, EXPIRY_MARGIN_MS)) {
      await clearSession();
      return null;
    }
    memorySession = stored;
    return stored;
  }

  if (!refreshInFlight) {
    refreshInFlight = (async () => {
      try {
        const result = await refreshSessionRequest(stored.refreshToken);
        if (result?.ok && result.session?.accessToken) {
          return saveSession(result.session);
        }
        await clearSession();
        return null;
      } catch {
        await clearSession();
        return null;
      } finally {
        refreshInFlight = null;
      }
    })();
  }

  return refreshInFlight;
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

/**
 * Clears local session first, then attempts authenticated Supabase logout.
 * Remote revocation success is reported honestly via the revoke response.
 */
export async function signOutSession(options = {}) {
  const signOutRequest = options.signOutRequest || defaultSignOutRequest;
  const stored = await readStoredSession();
  const accessToken = stored?.accessToken || null;
  const refreshToken = stored?.refreshToken || null;
  await clearSession();
  if (accessToken && typeof signOutRequest === 'function') {
    try {
      return await signOutRequest({ accessToken, refreshToken });
    } catch {
      return { ok: false, remoteRevoked: false };
    }
  }
  return { ok: true, remoteRevoked: false, missingAccessToken: !accessToken };
}

/** Test helper */
export function __resetSessionMemoryForTests() {
  memorySession = null;
  refreshInFlight = null;
}

export const SESSION_STORAGE_KEY = SESSION_KEY;
export const SESSION_EXPIRY_MARGIN_MS = EXPIRY_MARGIN_MS;
