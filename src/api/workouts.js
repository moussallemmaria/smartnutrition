import { request } from './http';
import { pickHistory } from '../lib/workoutTracking';

function failure(body, networkError, fallbackTitle) {
  if (networkError) {
    return {
      ok: false,
      kind: 'error',
      title: 'Could not reach the server.',
      detail: networkError.message || 'Check your connection and try again.',
    };
  }
  const title =
    body?.title
    || body?.errors?.workout?.[0]
    || fallbackTitle;
  return {
    ok: false,
    kind: 'error',
    title,
    detail: body?.detail || null,
  };
}

export async function getWorkoutHistory(token, { days = 30 } = {}) {
  const query = new URLSearchParams({ days: String(days) }).toString();
  const { status, body, networkError } = await request(`/api/account/workouts?${query}`, { token });
  if (status === 401) return { ok: false, unauthorized: true };
  if (status < 200 || status >= 300) {
    return failure(body, networkError, 'Workout history could not be loaded.');
  }
  return { ok: true, history: pickHistory(body) };
}

export async function createWorkout(token, payload) {
  const { status, body, networkError } = await request('/api/account/workouts', {
    method: 'POST',
    token,
    body: payload,
    // Sent once: a repeat would store a second one when only the answer was lost.
    retry: false,
  });
  if (status === 401) return { ok: false, unauthorized: true };
  if (networkError) {
    return {
      ok: false,
      connection: true,
      kind: 'warning',
      title: 'No answer from the server. Your workout may already be saved: close this and check the list before saving again.',
    };
  }
  if (status < 200 || status >= 300) {
    return failure(body, networkError, 'Workout could not be saved.');
  }
  return {
    ok: true,
    workout: {
      activityId: body?.activityId,
      workoutDate: body?.workoutDate,
      workoutType: body?.workoutType,
      workoutTypeLabel: body?.workoutTypeLabel,
      source: body?.source || 'Manual',
    },
  };
}

export async function updateWorkout(token, activityId, payload) {
  const { status, body, networkError } = await request(`/api/account/workouts/${activityId}`, {
    method: 'PUT',
    token,
    body: payload,
  });
  if (status === 401) return { ok: false, unauthorized: true };
  if (status === 404) {
    return { ok: false, kind: 'error', title: 'Workout was not found.' };
  }
  if (status < 200 || status >= 300) {
    return failure(body, networkError, 'Workout could not be updated.');
  }
  return {
    ok: true,
    workout: {
      activityId: body?.activityId,
      workoutDate: body?.workoutDate,
      workoutType: body?.workoutType,
      workoutTypeLabel: body?.workoutTypeLabel,
      source: body?.source || 'Manual',
    },
  };
}

export async function deleteWorkout(token, activityId) {
  const { status, body, networkError } = await request(`/api/account/workouts/${activityId}`, {
    method: 'DELETE',
    token,
  });
  if (status === 401) return { ok: false, unauthorized: true };
  if (status === 404) {
    return { ok: false, kind: 'error', title: 'Workout was not found.' };
  }
  if (status < 200 || status >= 300) {
    return failure(body, networkError, 'Workout could not be deleted.');
  }
  return { ok: true };
}
