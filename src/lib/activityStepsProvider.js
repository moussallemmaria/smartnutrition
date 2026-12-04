import { Platform } from 'react-native';
import { ACTIVITY_SOURCE_PHONE, isoDateLocal } from './activityTracking';

/**
 * FR-047 phone step provider.
 * Uses expo-sensors Pedometer when available. Never fabricates steps.
 * Fitness-service integration is not wired in this build — callers must not invent FitnessService data.
 */

let PedometerModule = null;
try {
  // Optional native module — missing in web / Expo Go limits.
  // eslint-disable-next-line global-require, import/no-extraneous-dependencies
  PedometerModule = require('expo-sensors').Pedometer;
} catch {
  PedometerModule = null;
}

export async function getStepSensorAvailability() {
  if (Platform.OS === 'web' || !PedometerModule?.isAvailableAsync) {
    return 'unavailable';
  }
  try {
    const available = await PedometerModule.isAvailableAsync();
    return available ? 'available' : 'unavailable';
  } catch {
    return 'unavailable';
  }
}

/**
 * Pedometer does not always expose a dedicated permission API.
 * On Android 10+, ACTIVITY_RECOGNITION is declared in app.json; the OS may prompt on first read.
 * We treat a successful availability check + readable sample as granted when getPermissions is absent.
 */
export async function getStepPermissionStatus() {
  if (Platform.OS === 'web' || !PedometerModule) return 'unavailable';

  try {
    if (typeof PedometerModule.getPermissionsAsync === 'function') {
      const current = await PedometerModule.getPermissionsAsync();
      if (current?.granted) return 'granted';
      if (current?.canAskAgain === false) return 'denied';
      if (current?.status === 'undetermined' || current?.canAskAgain === true) return 'undetermined';
      return 'denied';
    }
  } catch {
    // Fall through to availability-based status.
  }

  const availability = await getStepSensorAvailability();
  if (availability !== 'available') return 'unavailable';
  return 'undetermined';
}

export async function requestStepPermission() {
  if (Platform.OS === 'web' || !PedometerModule) return 'unavailable';

  try {
    if (typeof PedometerModule.requestPermissionsAsync === 'function') {
      const existing = await PedometerModule.getPermissionsAsync?.();
      if (existing?.granted) return 'granted';
      if (existing?.canAskAgain === false) return 'denied';
      const result = await PedometerModule.requestPermissionsAsync();
      return result?.granted ? 'granted' : 'denied';
    }
  } catch {
    return 'unavailable';
  }

  // No explicit permission API: first successful read acts as the grant path.
  const availability = await getStepSensorAvailability();
  return availability === 'available' ? 'granted' : 'unavailable';
}

/**
 * Read today's step total from the phone pedometer.
 * Returns { ok:false, reason } without inventing a zero total when the read fails.
 */
export async function readTodayPhoneSteps({ now = new Date() } = {}) {
  const availability = await getStepSensorAvailability();
  if (availability !== 'available') {
    return { ok: false, reason: 'unavailable', source: ACTIVITY_SOURCE_PHONE };
  }

  const permission = await getStepPermissionStatus();
  if (permission === 'denied') {
    return { ok: false, reason: 'denied', source: ACTIVITY_SOURCE_PHONE };
  }
  if (permission === 'unavailable') {
    return { ok: false, reason: 'unavailable', source: ACTIVITY_SOURCE_PHONE };
  }

  if (!PedometerModule?.getStepCountAsync) {
    return { ok: false, reason: 'unavailable', source: ACTIVITY_SOURCE_PHONE };
  }

  const activityDate = isoDateLocal(now);
  const start = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 0, 0, 0, 0);
  const end = now;

  try {
    // Some platforms require an explicit request before the first count.
    if (permission !== 'granted' && typeof PedometerModule.requestPermissionsAsync === 'function') {
      const asked = await PedometerModule.requestPermissionsAsync();
      if (!asked?.granted) {
        return { ok: false, reason: 'denied', source: ACTIVITY_SOURCE_PHONE, activityDate };
      }
    }

    const result = await PedometerModule.getStepCountAsync(start, end);
    if (result == null || typeof result.steps !== 'number' || Number.isNaN(result.steps)) {
      return { ok: false, reason: 'empty', source: ACTIVITY_SOURCE_PHONE, activityDate };
    }
    if (result.steps < 0) {
      return { ok: false, reason: 'empty', source: ACTIVITY_SOURCE_PHONE, activityDate };
    }
    return {
      ok: true,
      steps: Math.floor(result.steps),
      source: ACTIVITY_SOURCE_PHONE,
      activityDate,
    };
  } catch {
    return { ok: false, reason: 'error', source: ACTIVITY_SOURCE_PHONE, activityDate };
  }
}

export async function openSystemMotionSettings() {
  try {
    const { Linking } = require('react-native');
    if (Platform.OS === 'ios') {
      await Linking.openURL('app-settings:');
      return;
    }
    await Linking.openSettings();
  } catch {
    // Device may not expose settings deep links.
  }
}
