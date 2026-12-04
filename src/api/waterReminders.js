import { request } from './http';

function shapePreference(body) {
  if (!body || typeof body !== 'object') return null;
  return {
    enabled: body.enabled === true,
    startTime: body.startTime ?? body.StartTime ?? null,
    endTime: body.endTime ?? body.EndTime ?? null,
    intervalMinutes: body.intervalMinutes ?? body.IntervalMinutes ?? null,
    reminderTimes: body.reminderTimes ?? body.ReminderTimes ?? [],
    timeZoneId: body.timeZoneId ?? body.TimeZoneId ?? null,
    disclaimer: body.disclaimer ?? body.Disclaimer ?? null,
  };
}

export async function getWaterReminders(token) {
  const { status, body, networkError } = await request('/api/account/water-reminders', { token });
  if (networkError) return { ok: false, networkError: true, message: 'Could not reach the server.' };
  if (status === 200) return { ok: true, preference: shapePreference(body) };
  return {
    ok: false,
    message: body?.title || body?.detail || 'Could not load water reminder preferences.',
  };
}

export async function saveWaterReminders(token, preference) {
  const { status, body, networkError } = await request('/api/account/water-reminders', {
    token,
    method: 'PUT',
    body: {
      enabled: preference.enabled === true,
      startTime: preference.startTime,
      endTime: preference.endTime,
      intervalMinutes: preference.intervalMinutes,
    },
  });
  if (networkError) return { ok: false, networkError: true, message: 'Could not reach the server.' };
  if (status === 200) return { ok: true, preference: shapePreference(body) };
  const fieldError = body?.errors && Object.values(body.errors).flat?.()?.[0];
  return {
    ok: false,
    message: fieldError || body?.title || body?.detail || 'Could not save water reminder preferences.',
  };
}
