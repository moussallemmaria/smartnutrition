// FR-048. Pure helpers for manual workout tracking (not FR-047 steps).

const WORKOUT_TYPES = [
  { value: 'Cardio', label: 'Cardio' },
  { value: 'Legs', label: 'Legs' },
  { value: 'UpperBody', label: 'Upper Body' },
  { value: 'FullBody', label: 'Full Body' },
];

const WORKOUT_DISCLAIMER =
  'Record workout days and types only. SmartNutrition does not invent calories, distance, heart rate, or steps for workouts. Phone step tracking is separate.';

const WORKOUT_LOOKBACK_DAYS = 90;

function isoDateLocal(date = new Date()) {
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

/** Parse YYYY-MM-DD as a local calendar Date at noon (avoids UTC midnight shifts). */
function parseIsoDateLocal(iso) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(String(iso || '').trim());
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const date = new Date(year, month - 1, day, 12, 0, 0, 0);
  if (
    date.getFullYear() !== year
    || date.getMonth() !== month - 1
    || date.getDate() !== day
  ) {
    return null;
  }
  return date;
}

function addDaysLocal(date, days) {
  const next = new Date(date.getFullYear(), date.getMonth(), date.getDate(), 12, 0, 0, 0);
  next.setDate(next.getDate() + days);
  return next;
}

/** Clamp a Date to [today-90, today] using local calendar days; returns YYYY-MM-DD. */
function clampWorkoutIsoDate(date, todayIso = isoDateLocal()) {
  const today = parseIsoDateLocal(todayIso) || parseIsoDateLocal(isoDateLocal()) || new Date();
  const min = addDaysLocal(today, -WORKOUT_LOOKBACK_DAYS);
  let next = date instanceof Date && !Number.isNaN(date.getTime())
    ? new Date(date.getFullYear(), date.getMonth(), date.getDate(), 12, 0, 0, 0)
    : today;
  if (next > today) next = today;
  if (next < min) next = min;
  return isoDateLocal(next);
}

function workoutDateBounds(todayIso = isoDateLocal()) {
  const today = parseIsoDateLocal(todayIso) || parseIsoDateLocal(isoDateLocal()) || new Date();
  return {
    maximumDate: today,
    minimumDate: addDaysLocal(today, -WORKOUT_LOOKBACK_DAYS),
  };
}

function formatWorkoutDateLabel(iso) {
  const date = parseIsoDateLocal(iso);
  if (!date) return String(iso || '');
  try {
    return date.toLocaleDateString(undefined, {
      weekday: 'short',
      year: 'numeric',
      month: 'short',
      day: 'numeric',
    });
  } catch {
    return isoDateLocal(date);
  }
}

function labelForWorkoutType(value) {
  const match = WORKOUT_TYPES.find((item) => item.value === value);
  return match?.label || value || 'Workout';
}

function isSupportedWorkoutType(value) {
  return WORKOUT_TYPES.some((item) => item.value === value);
}

function validateWorkoutForm({ workoutDate, workoutType, today = isoDateLocal() }) {
  if (!workoutDate || !/^\d{4}-\d{2}-\d{2}$/.test(String(workoutDate).trim())) {
    return { ok: false, title: 'Choose a workout date (yyyy-mm-dd).' };
  }
  if (workoutDate > today) {
    return { ok: false, title: 'Workout dates cannot be in the future.' };
  }
  if (!isSupportedWorkoutType(workoutType)) {
    return { ok: false, title: 'Choose Cardio, Legs, Upper Body, or Full Body.' };
  }
  return { ok: true };
}

function pickHistory(raw) {
  if (!raw) {
    return {
      timeZoneId: 'UTC',
      today: isoDateLocal(),
      supportedWorkoutTypes: WORKOUT_TYPES.map((item) => item.value),
      workouts: [],
      disclaimer: WORKOUT_DISCLAIMER,
    };
  }
  return {
    timeZoneId: raw.timeZoneId || 'UTC',
    today: raw.today || isoDateLocal(),
    supportedWorkoutTypes: Array.isArray(raw.supportedWorkoutTypes)
      ? raw.supportedWorkoutTypes
      : WORKOUT_TYPES.map((item) => item.value),
    workouts: Array.isArray(raw.workouts)
      ? raw.workouts.map((item) => ({
          activityId: item.activityId,
          workoutDate: item.workoutDate,
          workoutType: item.workoutType,
          workoutTypeLabel: item.workoutTypeLabel || labelForWorkoutType(item.workoutType),
          source: item.source || 'Manual',
        }))
      : [],
    disclaimer: raw.disclaimer || WORKOUT_DISCLAIMER,
  };
}

function canSubmitWorkout({ saving, workoutDate, workoutType, today }) {
  if (saving) return false;
  return validateWorkoutForm({ workoutDate, workoutType, today }).ok;
}

module.exports = {
  WORKOUT_TYPES,
  WORKOUT_DISCLAIMER,
  WORKOUT_LOOKBACK_DAYS,
  isoDateLocal,
  parseIsoDateLocal,
  clampWorkoutIsoDate,
  workoutDateBounds,
  formatWorkoutDateLabel,
  labelForWorkoutType,
  isSupportedWorkoutType,
  validateWorkoutForm,
  pickHistory,
  canSubmitWorkout,
};
