import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';

/**
 * Legacy local intro flags (no longer used to gate display).
 * Introduction now shows on every unauthenticated auth path; mid-flow progress
 * is intentionally not persisted (interrupted sessions restart at card 1).
 * Does not touch account, profile, meal plans, or authentication state.
 */

export const APP_INTRODUCTION_STORAGE_KEY = 'smartnutrition.appIntroduction.v1';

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

/** @type {{ completed: boolean, skippedThrough: boolean, completedAt: string | null } | null} */
let memoryState = null;

function emptyState() {
  return { completed: false, skippedThrough: false, completedAt: null };
}

function normalize(raw) {
  if (!raw || typeof raw !== 'object') return emptyState();
  return {
    completed: raw.completed === true,
    skippedThrough: raw.skippedThrough === true,
    completedAt: typeof raw.completedAt === 'string' ? raw.completedAt : null,
  };
}

export async function loadAppIntroductionState() {
  if (memoryState) return memoryState;
  try {
    const raw = await store.getItemAsync(APP_INTRODUCTION_STORAGE_KEY);
    memoryState = normalize(raw ? JSON.parse(raw) : null);
  } catch {
    memoryState = emptyState();
  }
  return memoryState;
}

export async function markAppIntroductionFinished({ kind } = {}) {
  const skippedThrough = kind === 'skipped';
  const next = {
    completed: true,
    skippedThrough,
    completedAt: new Date().toISOString(),
  };
  memoryState = next;
  try {
    await store.setItemAsync(APP_INTRODUCTION_STORAGE_KEY, JSON.stringify(next));
  } catch {
    // Persistence failure must not block navigation to account choices.
  }
  return next;
}

export async function hasCompletedAppIntroduction() {
  const state = await loadAppIntroductionState();
  return state.completed === true;
}

/** Test / recovery helper — clears memory + storage without touching auth or profile. */
export async function resetAppIntroductionStateForTests() {
  memoryState = null;
  try {
    await store.deleteItemAsync(APP_INTRODUCTION_STORAGE_KEY);
  } catch {
    // nothing stored
  }
}
