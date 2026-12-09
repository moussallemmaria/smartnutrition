import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';

// FR-060. The dietitian the user selected, kept on this device until booking (FR-062)
// exists. The database only lets a dietitian create a client assignment after a booked
// appointment, so selection is not stored on the server.
const KEY = 'smartnutrition.selectedDietitian';

const webStore = {
  getItemAsync: async (key) => globalThis.localStorage?.getItem(key) ?? null,
  setItemAsync: async (key, value) => {
    globalThis.localStorage?.setItem(key, value);
  },
  deleteItemAsync: async (key) => {
    globalThis.localStorage?.removeItem(key);
  },
};

const store = Platform.OS === 'web' ? webStore : SecureStore;

export async function loadSelectedDietitian() {
  try {
    const raw = await store.getItemAsync(KEY);
    const value = raw ? JSON.parse(raw) : null;
    return value?.dietitianId ? value : null;
  } catch {
    return null;
  }
}

export async function saveSelectedDietitian(dietitian) {
  if (!dietitian?.dietitianId) return false;
  try {
    await store.setItemAsync(
      KEY,
      JSON.stringify({ dietitianId: dietitian.dietitianId, label: dietitian.label ?? 'Dietitian', selectedAt: new Date().toISOString() }),
    );
    return true;
  } catch {
    return false;
  }
}

export async function clearSelectedDietitian() {
  try {
    await store.deleteItemAsync(KEY);
  } catch {
    // Nothing stored.
  }
}
