import { Platform } from 'react-native';
import * as SecureStore from 'expo-secure-store';

const KEY_PREFIX = 'smartnutrition.activityTracking.v1.';

function keyFor(userId) {
  return `${KEY_PREFIX}${String(userId || '').trim()}`;
}

async function readRaw(userId) {
  const key = keyFor(userId);
  if (!userId) return null;
  try {
    if (Platform.OS === 'web') {
      if (typeof localStorage === 'undefined') return null;
      return localStorage.getItem(key);
    }
    return await SecureStore.getItemAsync(key);
  } catch {
    return null;
  }
}

async function writeRaw(userId, value) {
  const key = keyFor(userId);
  if (!userId) return;
  try {
    if (Platform.OS === 'web') {
      if (typeof localStorage === 'undefined') return;
      if (value == null) localStorage.removeItem(key);
      else localStorage.setItem(key, value);
      return;
    }
    if (value == null) await SecureStore.deleteItemAsync(key);
    else await SecureStore.setItemAsync(key, value);
  } catch {
    // Ignore storage failures; sync will simply not auto-run.
  }
}

export async function loadActivityConnection(userId) {
  const raw = await readRaw(userId);
  if (!raw) return { connected: false };
  try {
    const parsed = JSON.parse(raw);
    return { connected: parsed?.connected === true };
  } catch {
    return { connected: false };
  }
}

export async function saveActivityConnection(userId, { connected }) {
  await writeRaw(userId, JSON.stringify({ connected: connected === true }));
}
