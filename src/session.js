import * as SecureStore from 'expo-secure-store';

// Kept in the iOS Keychain / Android Keystore, never in plain storage.
// Only the access token is stored; when it expires the user signs in again.
const SESSION_KEY = 'smartnutrition.session';
const EXPIRY_MARGIN_MS = 30 * 1000;

export async function saveSession(session) {
  const expiresAt = Date.now() + (Number(session.expiresIn) || 3600) * 1000;
  await SecureStore.setItemAsync(
    SESSION_KEY,
    JSON.stringify({ accessToken: session.accessToken, expiresAt, user: session.user }),
  );
}

export async function loadSession() {
  let stored = null;
  try {
    const raw = await SecureStore.getItemAsync(SESSION_KEY);
    stored = raw ? JSON.parse(raw) : null;
  } catch {
    stored = null;
  }

  if (!stored?.accessToken || !(stored.expiresAt > Date.now() + EXPIRY_MARGIN_MS)) {
    if (stored) await clearSession();
    return null;
  }
  return stored;
}

export async function clearSession() {
  try {
    await SecureStore.deleteItemAsync(SESSION_KEY);
  } catch {
    // Nothing stored.
  }
}
