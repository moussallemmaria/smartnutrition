import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import { normalizePreferences } from './waterReminders';

// Device cache keyed by user so sign-in restores the same schedule on this phone.
const KEY_PREFIX = 'smartnutrition.waterReminders.v1.';

const webStore = {
  getItemAsync: async (key) => {
    try {
      return globalThis.localStorage?.getItem(key) ?? null;
    } catch {
      return null;
    }
  },
  setItemAsync: async (key, value) => {
    globalThis.localStorage?.setItem(key, value);
  },
  deleteItemAsync: async (key) => {
    globalThis.localStorage?.removeItem(key);
  },
};

const store = Platform.OS === 'web' ? webStore : SecureStore;

function keyFor(userId) {
  return `${KEY_PREFIX}${userId || 'anonymous'}`;
}

export async function loadLocalWaterReminders(userId) {
  if (!userId) return null;
  try {
    const raw = await store.getItemAsync(keyFor(userId));
    if (!raw) return null;
    return normalizePreferences(JSON.parse(raw));
  } catch {
    return null;
  }
}

export async function saveLocalWaterReminders(userId, prefs) {
  if (!userId) return;
  const normalized = normalizePreferences(prefs);
  await store.setItemAsync(keyFor(userId), JSON.stringify(normalized));
}

export async function clearLocalWaterReminders(userId) {
  if (!userId) return;
  try {
    await store.deleteItemAsync(keyFor(userId));
  } catch {
    // Nothing stored.
  }
}

export function mergeWaterReminderPreferences(remote, local) {
  if (!remote && !local) return normalizePreferences({ enabled: false });
  if (!local) return normalizePreferences(remote);
  if (!remote) return normalizePreferences(local);
  return normalizePreferences({
    ...local,
    ...remote,
    endTime: remote.endTime || local.endTime,
    intervalMinutes: remote.intervalMinutes ?? local.intervalMinutes,
  });
}
