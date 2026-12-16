import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import { parseDraft, serializeDraft } from './dietitianApplicationUi';

/**
 * FR-076. The professional details typed on "Register as a Dietitian", kept on this device only between sign-up
 * and the first sign-in after the e-mail is confirmed. Tied to the registered e-mail, so another account never
 * picks it up; removed once the application is sent. Holds no password, token or role.
 */
const KEY = 'smartnutrition.dietitianApplicationDraft.v1';
const MAX_STORED = 2000;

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

export async function saveApplicationDraft(email, values) {
  let text = serializeDraft(values);
  if (!text || !email) return;
  if (text.length > MAX_STORED) text = serializeDraft({ ...values, professionalDescription: '' });
  if (!text) return;
  try {
    await store.setItemAsync(KEY, JSON.stringify({ email: String(email).toLowerCase(), draft: text }));
  } catch {
    // Best effort: the applicant can type the details again after signing in.
  }
}

export async function loadApplicationDraft(email) {
  try {
    const raw = JSON.parse((await store.getItemAsync(KEY)) || 'null');
    if (!raw || !email || raw.email !== String(email).toLowerCase()) return null;
    return parseDraft(raw.draft);
  } catch {
    return null;
  }
}

export async function hasApplicationDraft(email) {
  return (await loadApplicationDraft(email)) !== null;
}

export async function clearApplicationDraft() {
  try {
    await store.deleteItemAsync(KEY);
  } catch {
    // Nothing to clear.
  }
}
