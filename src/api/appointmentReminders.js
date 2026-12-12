import { normalizeReminderPreferences } from '../lib/appointmentReminders';
import { describeFailure, networkFailure, request } from './http';

// FR-066. Matches Controllers/AppointmentReminderController.cs. Regular Users and Dietitians.
// Identity comes from the access token; no user id is ever sent.

const PATH = '/api/account/appointment-reminders';

function mapResponse({ status, body, networkError }, fallback) {
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.' };
  }
  if (status === 403) {
    return {
      ok: false,
      forbidden: true,
      kind: 'warning',
      title: body?.title || 'Appointment reminders are available to regular users and dietitians.',
    };
  }
  if (status === 200) return { ok: true, preferences: normalizeReminderPreferences(body) };
  const fieldError = body?.errors && Object.values(body.errors).flat?.()?.[0];
  return {
    ok: false,
    ...describeFailure(status, body, fallback),
    ...(fieldError ? { title: fieldError } : {}),
  };
}

export async function getAppointmentReminders(token) {
  return mapResponse(await request(PATH, { token }), 'Appointment reminder settings could not be loaded.');
}

export async function saveAppointmentReminders(token, { remind24Hours, remind1Hour }) {
  return mapResponse(
    await request(PATH, {
      token,
      method: 'PUT',
      body: { remind24Hours: remind24Hours === true, remind1Hour: remind1Hour === true },
    }),
    'Appointment reminder settings could not be saved.',
  );
}
