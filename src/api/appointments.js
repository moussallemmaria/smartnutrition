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
  invalidate(cacheKey(['appointments-dietitian', part]));
  invalidate(cacheKey(['appointments-bookable', part]));
}

export async function listBookableAppointments(
  token,
  { dietitianId, mode, rescheduleAppointmentId = null, force = false } = {},
) {
  // FR-065: while rescheduling, the caller's own booked original does not block its slots.
  const query =
    `?dietitianId=${encodeURIComponent(dietitianId)}&mode=${encodeURIComponent(mode)}` +
    (rescheduleAppointmentId
      ? `&rescheduleAppointmentId=${encodeURIComponent(rescheduleAppointmentId)}`
      : '');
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
    if (status === 200) return { ok: true, role: 'user', ...pickBookingList(body) };
    return {
      ok: false,
      ...describeFailure(status, body, 'Appointments could not be loaded.'),
    };
  });
}

/** Dietitian inbox: appointments where the caller is the dietitian (FR-063). */
export async function listDietitianAppointments(token, { force = false } = {}) {
  const key = cacheKey(['appointments-dietitian', tokenPart(token)]);
  if (force) invalidate(key);
  return dedupe(key, async () => {
    const { status, body, networkError } = await request('/api/account/dietitian/appointments', {
      token,
    });
    if (networkError) return networkFailure(networkError);
    if (status === 401) return unauthorized();
    if (status === 403) {
      return {
        ok: false,
        forbidden: true,
        kind: 'warning',
        title: body?.title || 'Dietitian appointments are for dietitian accounts.',
        fieldErrors: {},
        errors: [],
      };
    }
    if (status === 200) return { ok: true, role: 'dietitian', ...pickBookingList(body) };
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
  if (status === 200) return { ok: true, role: 'user', booking: pickBooking(body) };
  return {
    ok: false,
    ...describeFailure(status, body, 'Appointment details could not be loaded.'),
  };
}

/** FR-064. Dietitian detail for an appointment they own. */
export async function getDietitianAppointment(token, appointmentId) {
  const { status, body, networkError } = await request(
    `/api/account/dietitian/appointments/${encodeURIComponent(appointmentId)}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) {
    return {
      ok: false,
      forbidden: true,
      kind: 'warning',
      title: body?.title || 'Dietitian appointments are for dietitian accounts.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 404) return notFound(body, 'That appointment was not found.');
  if (status === 200) return { ok: true, role: 'dietitian', booking: pickBooking(body) };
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
  if (status === 409) {
    // FR-068: the hold expired or the appointment changed; the server's title says which.
    invalidateAppointmentCaches(token);
    return conflict(body, 'The deposit could not be completed.');
  }
  if (status === 200) {
    invalidateAppointmentCaches(token);
    return { ok: true, booking: pickBooking(body) };
  }
  return {
    ok: false,
    ...describeFailure(status, body, 'The deposit could not be completed.'),
  };
}

// FR-065. 409 means the appointment is no longer eligible (cutoff, status, already
// rescheduled, slot taken). The server's title explains why; keep it for the user.
function conflict(body, fallback) {
  return {
    ok: false,
    conflict: true,
    kind: 'warning',
    title: body?.title || fallback,
    fieldErrors: {},
    errors: [],
  };
}

function mapChangeResponse(token, { status, body, networkError }, fallback, { role = 'user' } = {}) {
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 403) return forbidden(body);
  if (status === 404) return notFound(body, 'That appointment was not found.');
  if (status === 409) {
    // The appointment may have changed; drop cached lists so the next load is fresh.
    invalidateAppointmentCaches(token);
    return conflict(body, fallback);
  }
  if (status === 200) {
    invalidateAppointmentCaches(token);
    return { ok: true, role, booking: pickBooking(body) };
  }
  return { ok: false, ...describeFailure(status, body, fallback) };
}

/** FR-065. Regular User cancels own PendingDeposit or eligible Booked appointment. */
export async function cancelAppointment(token, appointmentId) {
  const response = await request(
    `/api/account/appointments/${encodeURIComponent(appointmentId)}/cancel`,
    { method: 'POST', token },
  );
  return mapChangeResponse(token, response, 'The appointment could not be cancelled.');
}

/** FR-065. Regular User moves a Booked appointment to another open time (once). */
export async function rescheduleAppointment(token, appointmentId, { availabilityId, mode } = {}) {
  const response = await request(
    `/api/account/appointments/${encodeURIComponent(appointmentId)}/reschedule`,
    { method: 'POST', token, body: { availabilityId, mode } },
  );
  return mapChangeResponse(token, response, 'The appointment could not be rescheduled.');
}

/** FR-065. Dietitian cancels one of their own Booked appointments. */
export async function cancelDietitianAppointment(token, appointmentId) {
  const response = await request(
    `/api/account/dietitian/appointments/${encodeURIComponent(appointmentId)}/cancel`,
    { method: 'POST', token },
  );
  return mapChangeResponse(token, response, 'The appointment could not be cancelled.', {
    role: 'dietitian',
  });
}
