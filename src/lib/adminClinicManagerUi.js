// FR-077 Part 8D2. Assign or change a clinic's manager (PUT /api/admin/clinics/{clinicId}/manager, Part 8C). The
// choices come from the user directory (GET /api/admin/users?role=ClinicAdmin&status=Active) and are filtered again
// here. Only { managerUserId } is ever sent; the server rechecks the stored role and active status, never changes a
// role, and audits the change in the same transaction.
const { MANAGER_STATUSES } = require('./adminClinicsUi.js');
const { adminUsersQuery } = require('./adminUi.js');

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const ELIGIBLE_ROLE = 'ClinicAdmin';
const ELIGIBLE_STATUS = 'Active';

const ASSIGN_MESSAGES = Object.freeze({
  assigned: (clinic, manager) => `${manager} now manages ${clinic}.`,
  noEligible: 'No active clinic administrators are available. A clinic administrator account is needed first.',
  noMatches: 'No active clinic administrators match this search.',
  chooseManager: 'Choose a clinic administrator.',
  invalid: 'Choose a clinic and a clinic administrator.',
  forbidden: 'Only an active System Administrator can assign clinic managers.',
  notFound: 'This clinic or account was not found. The list has been refreshed.',
  conflict: 'This clinic administrator cannot be assigned right now. Nothing was changed.',
  unavailable: 'The clinic manager could not be changed right now. Nothing was changed. Try again shortly.',
  connection: "The server could not be reached, so we can't tell whether the manager was changed. The list has been refreshed; check the clinic before trying again.",
  failed: 'The clinic manager could not be changed.',
  sessionEnded: 'Your session has ended. Sign in again.',
  managersFailed: 'The clinic administrators could not be loaded.',
});

const sameId = (a, b) => typeof a === 'string' && typeof b === 'string' && a.toLowerCase() === b.toLowerCase();

function assignmentAction(clinic) {
  if (!clinic || !GUID.test(clinic.clinicId || '')) return null;
  return clinic.managerStatus === MANAGER_STATUSES.assigned && clinic.manager ? 'change' : 'assign';
}

const actionLabel = (action) => (action === 'change' ? 'Change manager' : 'Assign manager');

// GET /api/admin/users for eligible managers only (the server filters too).
function eligibleManagersQuery({ search, page } = {}) {
  return adminUsersQuery({ search, role: ELIGIBLE_ROLE, status: ELIGIBLE_STATUS, page });
}

// Existing, Active ClinicAdmin accounts with a valid id, never the clinic's current manager. A System Administrator
// (such as the Part 8B placeholder) is never a ClinicAdmin, so it is never offered.
function eligibleManagers(list, clinic) {
  const items = Array.isArray(list?.items) ? list.items : [];
  return items.filter((user) => user
    && GUID.test(user.userId || '')
    && user.role === ELIGIBLE_ROLE
    && user.accountStatus === ELIGIBLE_STATUS
    && !sameId(user.userId, clinic?.manager?.userId))
    .map((user) => ({ userId: user.userId, displayName: user.displayName, email: user.email }));
}

function emptyManagersMessage(search) {
  return search ? ASSIGN_MESSAGES.noMatches : ASSIGN_MESSAGES.noEligible;
}

const currentManagerLabel = (clinic) => (clinic?.manager ? clinic.manager.displayName : MANAGER_STATUSES.unassigned);

function assignmentPath(clinicId) {
  return GUID.test(clinicId || '') ? `/api/admin/clinics/${encodeURIComponent(clinicId.toLowerCase())}/manager` : null;
}

// The request body: exactly { managerUserId }, or null when the id is not valid.
function assignmentBody(managerUserId) {
  return GUID.test(managerUserId || '') ? { managerUserId: managerUserId.toLowerCase() } : null;
}

function confirmAssignmentText(clinic, manager) {
  const change = assignmentAction(clinic) === 'change';
  return {
    title: change ? 'Change clinic manager?' : 'Assign clinic manager?',
    body: `${clinic.name}\nCurrent manager: ${currentManagerLabel(clinic)}\nNew manager: ${manager.displayName}\n\n${manager.displayName} will manage this clinic. No account role is changed.`,
    confirm: change ? 'Change manager' : 'Assign manager',
  };
}

const serverTitle = (body) => (body && typeof body.title === 'string' && body.title.trim() ? body.title.trim().slice(0, 200) : null);

// What the screen shows after the PUT. refresh: reload the clinic directory from the server.
function describeAssignResult(clinic, manager, result) {
  if (!result || result.networkError || !Number.isInteger(result.status) || result.status === 0) {
    return { ok: false, kind: 'warning', title: ASSIGN_MESSAGES.connection, refresh: true, connection: true };
  }
  const { status, body } = result;
  if (status === 200) {
    const managerName = (body?.manager && typeof body.manager.displayName === 'string' && body.manager.displayName) || manager.displayName;
    return { ok: true, kind: 'success', title: ASSIGN_MESSAGES.assigned(clinic.name, managerName), refresh: true };
  }
  if (status === 401) return { ok: false, kind: 'warning', title: ASSIGN_MESSAGES.sessionEnded, refresh: false, unauthorized: true };
  if (status === 403) return { ok: false, kind: 'warning', title: ASSIGN_MESSAGES.forbidden, refresh: false, forbidden: true };
  if (status === 404) return { ok: false, kind: 'warning', title: ASSIGN_MESSAGES.notFound, refresh: true, notFound: true };
  // The server says which rule refused it (not a ClinicAdmin, suspended, already the manager).
  if (status === 409) return { ok: false, kind: 'warning', title: serverTitle(body) || ASSIGN_MESSAGES.conflict, refresh: true, conflict: true };
  if (status === 400) return { ok: false, kind: 'warning', title: ASSIGN_MESSAGES.invalid, refresh: false, invalid: true };
  if (status === 503 || status === 429) return { ok: false, kind: 'warning', title: ASSIGN_MESSAGES.unavailable, refresh: false, unavailable: true };
  return { ok: false, kind: 'danger', title: ASSIGN_MESSAGES.failed, refresh: true };
}

// One assignment at a time: taps while the confirmation is open or the request runs are ignored.
// confirm(text) -> Promise<boolean>; submit(clinicId, managerUserId) -> request result; refresh() -> Promise.
function createAssignmentRunner({ confirm, submit, refresh, onBusyChange } = {}) {
  let busy = false;
  const setBusy = (value) => {
    busy = value;
    if (typeof onBusyChange === 'function') onBusyChange(value);
  };
  return {
    get busy() {
      return busy;
    },
    async run(clinic, manager) {
      if (busy) return { status: 'busy' };
      if (!assignmentAction(clinic) || !manager || !assignmentBody(manager.userId) || sameId(manager.userId, clinic.manager?.userId)) {
        return { status: 'invalid', title: ASSIGN_MESSAGES.chooseManager };
      }
      setBusy(true);
      try {
        if (!(await confirm(confirmAssignmentText(clinic, manager)))) return { status: 'cancelled' };
        let result;
        try {
          result = await submit(clinic.clinicId, manager.userId);
        } catch {
          result = { status: 0, body: null, networkError: 'request failed' };
        }
        const outcome = describeAssignResult(clinic, manager, result);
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
  ASSIGN_MESSAGES,
  actionLabel,
  assignmentAction,
  assignmentBody,
  assignmentPath,
  confirmAssignmentText,
  createAssignmentRunner,
  currentManagerLabel,
  describeAssignResult,
  eligibleManagers,
  eligibleManagersQuery,
  emptyManagersMessage,
};
