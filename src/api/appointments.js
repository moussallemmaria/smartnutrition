import { cacheKey, dedupe, invalidate, tokenPart } from '../lib/apiCache';
import { pickBookableList, pickBooking, pickBookingList } from '../lib/appointmentBookingUi';
import { describeFailure, networkFailure, request } from './http';

// FR-063. Matches Controllers/AppointmentBookingController.cs.
// Never send a user id — the server derives identity from the access token.

function unauthorized() {
  return {
    ok: false,
    unauthorized: true,
    kind: 'warning',
    title: 'Your session has ended. Sign in again.',
    fieldErrors: {},
    errors: [],
  };
}

function forbidden(body) {
  return {
    ok: false,
    forbidden: true,
    kind: 'warning',
    title: body?.title || 'Appointment booking is for regular user accounts.',
    hint: body?.detail || body?.hint || null,
    fieldErrors: {},
    errors: [],
  };
}

function notFound(body, fallback) {
  return {
    ok: false,
    notFound: true,
    kind: 'warning',
    title: body?.title || fallback,
    hint: body?.detail || body?.hint || null,
    fieldErrors: {},
    errors: [],
  };
}

function invalidateAppointmentCaches(token) {
  const part = tokenPart(token);
  invalidate(cacheKey(['appointments-mine', part]));
  invalidate(cacheKey(['appointments-bookable', part]));
}

export async function listBookableAppointments(token, { dietitianId, mode, force = false } = {}) {
  const query = `?dietitianId=${encodeURIComponent(dietitianId)}&mode=${encodeURIComponent(mode)}`;
  const key = cacheKey(['appointments-bookable', tokenPart(token), query]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request(
      `/api/account/appointments/bookable${query}`,
      { token },
    );
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 403) return forbidden(body);
    if (status === 404) return notFound(body, 'That dietitian was not found.');
    if (status === 200) return { ok: true, ...pickBookableList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Bookable times could not be loaded.'),
    };
  });
}

export async function listMyAppointments(token, { force = false } = {}) {
  const key = cacheKey(['appointments-mine', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/appointments', { token });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 403) return forbidden(body);
    if (status === 200) return { ok: true, ...pickBookingList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Appointments could not be loaded.'),
    };
  });
}

export async function getMyAppointment(token, appointmentId) {
  const { status, body, networkError } = await request(
    `/api/account/appointments/${encodeURIComponent(appointmentId)}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That appointment was not found.');
  if (status === 200) return { ok: true, booking: pickBooking(body) };
  return {
    ok: false,
    ...describeFailure(status, body, 'Appointment details could not be loaded.'),
  };
}

export async function createAppointmentBooking(token, payload) {
  const { status, body, networkError } = await request('/api/account/appointments', {
    method: 'POST',
    token,
    body: payload,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That availability was not found.');
  if (status === 200) {
    invalidateAppointmentCaches(token);
    return { ok: true, booking: pickBooking(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'The appointment could not be created.'),
  };
}

export async function payAppointmentDeposit(token, appointmentId, payload) {
  const { status, body, networkError } = await request(
    `/api/account/appointments/${encodeURIComponent(appointmentId)}/deposit`,
    {
      method: 'POST',
      token,
      body: payload,
    },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That appointment was not found.');
  if (status === 200) {
    invalidateAppointmentCaches(token);
    return { ok: true, booking: pickBooking(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'The deposit could not be completed.'),
  };
}

export async function cancelPendingAppointment(token, appointmentId) {
  const { status, body, networkError } = await request(
    `/api/account/appointments/${encodeURIComponent(appointmentId)}/cancel`,
    { method: 'POST', token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That appointment was not found.');
  if (status === 200) {
    invalidateAppointmentCaches(token);
    return { ok: true, booking: pickBooking(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'The appointment could not be cancelled.'),
  };
}
