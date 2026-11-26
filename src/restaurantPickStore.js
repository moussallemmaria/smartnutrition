import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import { parsePickRecord, pickKey } from './lib/restaurantPicks';

// FR-034. Restaurant dish choices are kept on this device only: one small value
// per meal, in the Keychain / Keystore on a phone and localStorage in the browser.
// Storage failures never break the plan screen; the choice just isn't remembered.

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

export async function loadRestaurantPicks(slotIds) {
  const entries = await Promise.all(
    (slotIds ?? []).map(async (slotId) => {
      const key = pickKey(slotId);
      if (!key) return null;
      try {
        const record = parsePickRecord(await store.getItemAsync(key));
        return record ? [slotId, record] : null;
      } catch {
        return null;
      }
    }),
  );
  return Object.fromEntries(entries.filter(Boolean));
}

export async function saveRestaurantPick(slotId, record) {
  const key = pickKey(slotId);
  if (!key || !record) return false;
  try {
    await store.setItemAsync(key, JSON.stringify(record));
    return true;
  } catch {
    return false;
  }
}

export async function clearRestaurantPick(slotId) {
  const key = pickKey(slotId);
  if (!key) return;
  try {
    await store.deleteItemAsync(key);
  } catch {
    // Nothing stored.
  }
}
