import { syncActivitySteps } from '../api/activityTracking';
import { buildSyncPayload, canSyncSteps } from './activityTracking';
import {
  getStepPermissionStatus,
  getStepSensorAvailability,
  readTodayPhoneSteps,
} from './activityStepsProvider';
import { loadActivityConnection } from './activityTrackingStore';

/**
 * FR-047. When the user has connected activity tracking, refresh today's phone steps
 * into the API so progress analytics stay associated. Never invents a successful sync.
 */
export async function refreshActivityTrackingForSession(session) {
  if (!session?.accessToken || !session?.userId) {
    return { synced: false, reason: 'no-session' };
  }

  const connection = await loadActivityConnection(session.userId);
  if (!connection.connected) {
    return { synced: false, reason: 'disconnected' };
  }

  const availability = await getStepSensorAvailability();
  const permissionStatus = await getStepPermissionStatus();
  if (!canSyncSteps({ connected: true, permissionStatus, availability })) {
    return { synced: false, reason: permissionStatus === 'denied' ? 'denied' : 'unavailable' };
  }

  const reading = await readTodayPhoneSteps();
  if (!reading.ok) {
    return { synced: false, reason: reading.reason || 'empty' };
  }

  const result = await syncActivitySteps(
    session.accessToken,
    buildSyncPayload({
      activityDate: reading.activityDate,
      steps: reading.steps,
      source: reading.source,
    }),
  );

  if (!result.ok) {
    return { synced: false, reason: result.unauthorized ? 'unauthorized' : 'api-error' };
  }

  return { synced: true, day: result.day };
}
