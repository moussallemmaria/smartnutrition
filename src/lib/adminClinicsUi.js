// FR-077 Part 8D1. System Administrator clinic directory and creation (Controllers/AdminClinicsController.cs):
// GET /api/admin/clinics and POST /api/admin/clinics. Pure logic for src/app/admin/clinics.js; reuses the Part 7A
// search, paging and response rules in adminUi.js. No manager assignment here (Part 8D2).
const { LIMITS, classifyAdminResponse, validateSearch } = require('./adminUi.js');

// Same rules as the backend (ClinicManagementService.Validate, FR-071).
const CLINIC_LIMITS = Object.freeze({ nameMin: 2, nameMax: 160, addressMax: 300 });
const MANAGER_STATUSES = Object.freeze({ assigned: 'Assigned', unassigned: 'Unassigned' });
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;

const CLINIC_MESSAGES = Object.freeze({
  forbidden: 'Only a System Administrator can manage platform clinics.',
  listFailed: 'The clinic list could not be loaded.',
  createFailed: 'The clinic could not be created.',
  noClinics: 'No clinics yet.',
  noMatches: 'No clinics match this search.',
  nameRequired: 'Enter the clinic name.',
  nameLength: 'The clinic name must be 2 to 160 characters.',
  addressLength: 'The address can be at most 300 characters.',
  controlCharacters: 'Remove line breaks and special control characters.',
  duplicate: 'A clinic with this name and address already exists.',
  invalid: 'Check the clinic details.',
  unavailable: 'The clinic could not be created right now. Nothing was changed. Try again shortly.',
  connection: "The server could not be reached, so we can't tell whether the clinic was created. The list has been refreshed; check it before trying again.",
  sessionEnded: 'Your session has ended. Sign in again.',
  created: (name) => `${name} was created. It is unassigned until a clinic administrator is assigned.`,
  unassigned: 'Unassigned',
});

// Query string for GET /api/admin/clinics: a valid name search and a safe page only.
function adminClinicsQuery({ search, page, pageSize } = {}) {
  const parts = [];
  const checked = validateSearch(search);
  if (checked.ok && checked.value) parts.push(`search=${encodeURIComponent(checked.value)}`);
  const pageNumber = Number.isInteger(page) && page >= 1 && page <= LIMITS.pageMax ? page : 1;
  const size = Number.isInteger(pageSize) && pageSize >= 1 && pageSize <= 100 ? pageSize : LIMITS.pageSize;
  parts.push(`page=${pageNumber}`, `pageSize=${size}`);
  return `?${parts.join('&')}`;
}

const text = (value) => (typeof value === 'string' ? value : '');
const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);

// A manager is shown only when the server says Assigned and sends one; anything else is Unassigned (the Part 8B
// placeholder administrator is never sent as a manager).
function pickClinic(item) {
  if (!item || typeof item.clinicId !== 'string' || !item.clinicId) return null;
  const manager = item.manager;
  const assigned = item.managerStatus === MANAGER_STATUSES.assigned && manager && typeof manager.userId === 'string' && manager.userId;
  return {
    clinicId: item.clinicId,
    name: text(item.name).trim() || 'Unnamed clinic',
    managerStatus: assigned ? MANAGER_STATUSES.assigned : MANAGER_STATUSES.unassigned,
    // userId is kept for Part 8D2 (to leave the current manager out of the choices); it is never displayed.
    manager: assigned ? { userId: manager.userId, displayName: text(manager.displayName).trim() || 'Unnamed account', email: text(manager.email) } : null,
  };
}

function pickClinicList(body) {
  if (!body || !Array.isArray(body.items)) return null;
  const page = Math.max(count(body.page), 1);
  const totalPages = count(body.totalPages);
  return {
    items: body.items.map(pickClinic).filter(Boolean),
    page,
    pageSize: count(body.pageSize) || LIMITS.pageSize,
    totalCount: count(body.totalCount),
    totalPages,
    hasPrevious: page > 1,
    hasNext: page < totalPages,
  };
}

function clinicPageLabel(list) {
  if (!list || list.totalCount === 0) return 'No clinics';
  return `Page ${list.page} of ${Math.max(list.totalPages, 1)} · ${list.totalCount} ${list.totalCount === 1 ? 'clinic' : 'clinics'}`;
}

function clinicRows(clinic) {
  if (!clinic.manager) return [['Manager', CLINIC_MESSAGES.unassigned]];
  return [['Manager', clinic.manager.displayName], ['Manager e-mail', clinic.manager.email || 'Not shown']];
}

const clinicTone = (clinic) => (clinic?.managerStatus === MANAGER_STATUSES.assigned ? 'success' : 'pending');

function emptyClinicMessage(query = {}) {
  return query.search ? CLINIC_MESSAGES.noMatches : CLINIC_MESSAGES.noClinics;
}

// The create form: trimmed values and field errors, as the backend checks them. The body holds only name and address.
function validateClinicForm({ name, address } = {}) {
  const errors = {};
  const cleanName = typeof name === 'string' ? name.trim() : '';
  const cleanAddress = typeof address === 'string' && address.trim() ? address.trim() : null;
  if (!cleanName) errors.name = CLINIC_MESSAGES.nameRequired;
  else if (cleanName.length < CLINIC_LIMITS.nameMin || cleanName.length > CLINIC_LIMITS.nameMax) errors.name = CLINIC_MESSAGES.nameLength;
  else if (CONTROL.test(cleanName)) errors.name = CLINIC_MESSAGES.controlCharacters;
  if (cleanAddress !== null) {
    if (cleanAddress.length > CLINIC_LIMITS.addressMax) errors.address = CLINIC_MESSAGES.addressLength;
    else if (CONTROL.test(cleanAddress)) errors.address = CLINIC_MESSAGES.controlCharacters;
  }
  if (Object.keys(errors).length) return { ok: false, errors };
  return { ok: true, body: cleanAddress === null ? { name: cleanName } : { name: cleanName, address: cleanAddress } };
}

// Server field errors (ValidationProblemDetails) for the two form fields only.
function fieldErrors(body) {
  const errors = {};
  const source = body && typeof body.errors === 'object' && body.errors ? body.errors : {};
  for (const [key, messages] of Object.entries(source)) {
    const field = key.toLowerCase();
    if ((field === 'name' || field === 'address') && Array.isArray(messages) && typeof messages[0] === 'string') {
      errors[field] = messages[0].slice(0, 200);
    }
  }
  return errors;
}

// What the screen shows after POST /api/admin/clinics. refresh: reload the directory from the server.
function describeCreateResult(result) {
  const status = result?.status;
  if (status === 201) {
    const name = text(result.body?.name).trim() || 'The clinic';
    return { ok: true, kind: 'success', title: CLINIC_MESSAGES.created(name), refresh: true };
  }
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ok: false, kind: 'warning', title: CLINIC_MESSAGES.connection, refresh: true, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: CLINIC_MESSAGES.sessionEnded, refresh: false, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: CLINIC_MESSAGES.forbidden, refresh: false, forbidden: true };
    case 'invalid':
      return { ok: false, kind: 'warning', title: CLINIC_MESSAGES.invalid, refresh: false, invalid: true, errors: fieldErrors(result.body) };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: CLINIC_MESSAGES.unavailable, refresh: false, unavailable: true };
    default:
      if (status === 409) return { ok: false, kind: 'warning', title: CLINIC_MESSAGES.duplicate, refresh: true, duplicate: true, errors: { name: CLINIC_MESSAGES.duplicate } };
      return { ok: false, kind: 'danger', title: CLINIC_MESSAGES.createFailed, refresh: true };
  }
}

// One creation at a time; repeated taps while a request runs are ignored. submit(body) -> request result.
function createClinicSubmitter({ submit, refresh, onBusyChange } = {}) {
  let busy = false;
  const setBusy = (value) => {
    busy = value;
    if (typeof onBusyChange === 'function') onBusyChange(value);
  };
  return {
    get busy() {
      return busy;
    },
    async run(form) {
      if (busy) return { status: 'busy' };
      const checked = validateClinicForm(form);
      if (!checked.ok) return { status: 'invalid', errors: checked.errors };
      setBusy(true);
      try {
        let result;
        try {
          result = await submit(checked.body);
        } catch {
          result = { status: 0, body: null, networkError: 'request failed' };
        }
        const outcome = describeCreateResult(result);
        if (outcome.refresh && typeof refresh === 'function') {
          try {
            await refresh();
          } catch {
            // The message already says what happened.
          }
        }
        return { status: 'done', outcome };
      } finally {
        setBusy(false);
      }
    },
  };
}

module.exports = {
  CLINIC_LIMITS,
  CLINIC_MESSAGES,
  MANAGER_STATUSES,
  adminClinicsQuery,
  clinicPageLabel,
  clinicRows,
  clinicTone,
  createClinicSubmitter,
  describeCreateResult,
  emptyClinicMessage,
  pickClinic,
  pickClinicList,
  validateClinicForm,
};
