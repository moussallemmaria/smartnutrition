// FR-047. Pure helpers for activity / step tracking UI and sync payloads.

const ACTIVITY_TYPE_STEPS = 'Steps';
const ACTIVITY_SOURCE_PHONE = 'Phone';
const ACTIVITY_SOURCE_FITNESS = 'FitnessService';

const ACTIVITY_DISCLAIMER =
  'Activity tracking shows step totals from your phone when motion sensors are available and permitted. '
  + 'Unavailable sensors or denied permission are never shown as zero steps. Workouts are tracked separately.';

function isoDateLocal(date = new Date()) {
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

function describePermissionStatus(status) {
  switch (status) {
    case 'granted':
      return { kind: 'success', title: 'Motion access is allowed for step reading.' };
    case 'denied':
      return {
        kind: 'warning',
        title: 'Motion permission is denied.',
        detail: 'Enable physical activity / motion access in system settings to sync steps.',
      };
    case 'undetermined':
      return {
        kind: 'info',
        title: 'Permission has not been granted yet.',
        detail: 'SmartNutrition will ask only when you connect activity tracking.',
      };
    case 'unavailable':
      return {
        kind: 'warning',
        title: 'Step sensors are unavailable on this device or platform.',
        detail: 'Supported activity information cannot be read here.',
      };
    default:
      return { kind: 'warning', title: 'Motion permission status is unknown.' };
  }
}

function describeProviderAvailability(availability) {
  if (availability === 'available') {
    return { kind: 'info', title: 'Phone step sensors are available.' };
  }
  if (availability === 'unavailable') {
    return {
      kind: 'warning',
      title: 'Phone step counting is not available.',
      detail: 'No fabricated steps are shown. A connected fitness service is not configured in this build.',
    };
  }
  return { kind: 'warning', title: 'Could not determine step sensor availability.' };
}

function canSyncSteps({ connected, permissionStatus, availability }) {
  return connected === true
    && permissionStatus === 'granted'
    && availability === 'available';
}

function buildSyncPayload({ activityDate, steps, source = ACTIVITY_SOURCE_PHONE }) {
  return {
    activityDate,
    steps: Number(steps),
    source,
  };
}

function pickSummary(raw) {
  if (!raw) {
    return {
      timeZoneId: 'UTC',
      today: isoDateLocal(),
      todaySteps: null,
      totalStepsInWindow: 0,
      dayCountInWindow: 0,
      recentDays: [],
      disclaimer: ACTIVITY_DISCLAIMER,
    };
  }
  return {
    timeZoneId: raw.timeZoneId || 'UTC',
    today: raw.today || isoDateLocal(),
    todaySteps: raw.todaySteps
      ? {
          activityDate: raw.todaySteps.activityDate,
          activityType: raw.todaySteps.activityType || ACTIVITY_TYPE_STEPS,
          source: raw.todaySteps.source || '',
          steps: Number(raw.todaySteps.steps ?? 0),
        }
      : null,
    totalStepsInWindow: Number(raw.totalStepsInWindow ?? 0),
    dayCountInWindow: Number(raw.dayCountInWindow ?? 0),
    recentDays: Array.isArray(raw.recentDays)
      ? raw.recentDays.map((item) => ({
          activityDate: item.activityDate,
          activityType: item.activityType || ACTIVITY_TYPE_STEPS,
          source: item.source || '',
          steps: Number(item.steps ?? 0),
        }))
      : [],
    disclaimer: raw.disclaimer || ACTIVITY_DISCLAIMER,
  };
}

function formatSteps(value) {
  if (value == null || Number.isNaN(Number(value))) return '—';
  return `${Number(value).toLocaleString()} steps`;
}

module.exports = {
  ACTIVITY_TYPE_STEPS,
  ACTIVITY_SOURCE_PHONE,
  ACTIVITY_SOURCE_FITNESS,
  ACTIVITY_DISCLAIMER,
  isoDateLocal,
  describePermissionStatus,
  describeProviderAvailability,
  canSyncSteps,
  buildSyncPayload,
  pickSummary,
  formatSteps,
};
