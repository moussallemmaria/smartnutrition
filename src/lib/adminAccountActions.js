// FR-077 Part 7B. System Administrator suspend and reactivate controls for the user directory. They call
// POST /api/admin/users/{userId}/suspend and /reactivate (Controllers/AdminAccountStatusController.cs) with no body:
// the server takes the acting administrator from the access token, rechecks the stored role and active status,
// refuses self-suspension and the last active Admin, and audits each change.
//
// Frontend feature gate, OFF until activation (FR-077 Part 7C). While it is off no control is offered and no request
// can be sent, matching the backend switch (AdminAccountSuspensionGate in Program.cs, also off).
const ACCOUNT_ACTIONS_ENABLED = false;

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const ACTION_MESSAGES = Object.freeze({
  suspended: (name) => `${name} is suspended. Their information is kept.`,
  reactivated: (name) => `${name} is active again.`,
  forbidden: 'Only an active System Administrator can change account status.',
  ownSuspended: 'Your own account is suspended.',
  notFound: 'This account was not found, or account suspension is not switched on yet. Nothing was changed.',
  conflictSuspend: 'This account cannot be suspended right now. Nothing was changed.',
  conflictReactivate: 'This account is not suspended. Nothing was changed.',
  invalid: 'Choose a valid account.',
  unavailable: 'Account status changes are unavailable right now. Nothing was changed. Try again shortly.',
  connection: "The server could not be reached, so we can't tell whether the change was made. The list has been refreshed; check the account's status before trying again.",
  disabled: 'Account suspension is not switched on yet.',
  failed: 'The account status could not be changed.',
  sessionEnded: 'Your session has ended. Sign in again.',
});

const sameId = (a, b) => typeof a === 'string' && typeof b === 'string' && a.toLowerCase() === b.toLowerCase();

function isOwnAccount(user, currentUserId) {
  return sameId(user?.userId, currentUserId);
}

// The one action offered for a listed account, or null. Suspend only for Active accounts that are not the signed-in
// administrator's own (and never when the own id is unknown); Reactivate only for Suspended accounts. An account with
// an open deletion request (DeletionRequested) is left to the deletion process, so it gets no control.
function availableAction(user, currentUserId, enabled = ACCOUNT_ACTIONS_ENABLED) {
  if (!enabled || !user || !GUID.test(user.userId || '')) return null;
  if (!GUID.test(currentUserId || '') || isOwnAccount(user, currentUserId)) return null;
  if (user.accountStatus === 'Active') return 'suspend';
  if (user.accountStatus === 'Suspended') return 'reactivate';
  return null;
}

function accountActionPath(userId, action) {
  if (!GUID.test(userId || '') || (action !== 'suspend' && action !== 'reactivate')) return null;
  return `/api/admin/users/${encodeURIComponent(userId.toLowerCase())}/${action}`;
}

const nameOf = (user) => (user?.displayName && user.displayName !== 'Unnamed account' ? user.displayName : 'This account');

function confirmText(action, user) {
  const name = nameOf(user);
  if (action === 'suspend') {
    return {
      title: 'Suspend account?',
      body: `Suspend ${name}? They will not be able to use SmartNutrition until an administrator reactivates the account. Their information is kept.`,
      confirm: 'Suspend',
    };
  }
  return {
    title: 'Reactivate account?',
    body: `Reactivate ${name}? They can use SmartNutrition again straight away.`,
    confirm: 'Reactivate',
  };
}

const serverTitle = (body) => (body && typeof body.title === 'string' && body.title.trim() ? body.title.trim().slice(0, 200) : null);

// Turns the request result into what the screen shows. refresh: reload the list from the server (never patched
// locally, so deletion-request status and filters stay exactly as the server reports them).
function describeActionResult(action, user, result) {
  const name = nameOf(user);
  if (!result || result.disabled) return { ok: false, kind: 'warning', title: ACTION_MESSAGES.disabled, refresh: false };
  if (result.networkError || !Number.isInteger(result.status) || result.status === 0) {
    return { ok: false, kind: 'warning', title: ACTION_MESSAGES.connection, refresh: true, connection: true };
  }
  const { status, body } = result;
  if (status === 200) {
    return { ok: true, kind: 'success', title: action === 'suspend' ? ACTION_MESSAGES.suspended(name) : ACTION_MESSAGES.reactivated(name), refresh: true };
  }
  if (status === 401) return { ok: false, kind: 'warning', title: ACTION_MESSAGES.sessionEnded, refresh: false, unauthorized: true };
  if (status === 403) {
    const own = body?.code === 'account_suspended';
    return { ok: false, kind: 'warning', title: own ? ACTION_MESSAGES.ownSuspended : ACTION_MESSAGES.forbidden, refresh: false, forbidden: true };
  }
  if (status === 404) return { ok: false, kind: 'warning', title: ACTION_MESSAGES.notFound, refresh: true, notFound: true };
  if (status === 409) {
    // The server explains which rule refused it (own account, last active Admin, already suspended, not suspended).
    const fallback = action === 'suspend' ? ACTION_MESSAGES.conflictSuspend : ACTION_MESSAGES.conflictReactivate;
    return { ok: false, kind: 'warning', title: serverTitle(body) || fallback, refresh: true, conflict: true };
  }
  if (status === 400) return { ok: false, kind: 'warning', title: ACTION_MESSAGES.invalid, refresh: false, invalid: true };
  if (status === 503 || status === 429) {
    return { ok: false, kind: 'warning', title: ACTION_MESSAGES.unavailable, refresh: false, unavailable: true, retryAfterSeconds: result.retryAfterSeconds ?? null };
  }
  return { ok: false, kind: 'danger', title: ACTION_MESSAGES.failed, refresh: true };
}

// One action at a time: repeated taps while a confirmation is open or a request is running are ignored.
// confirm({ title, body, confirm }) -> Promise<boolean>; submit(userId, action) -> request result; refresh() -> Promise.
function createAccountActionRunner({ confirm, submit, refresh, enabled = ACCOUNT_ACTIONS_ENABLED, onBusyChange } = {}) {
  let busyId = null;
  const setBusy = (value) => {
    busyId = value;
    if (typeof onBusyChange === 'function') onBusyChange(value);
  };
  return {
    get busyId() {
      return busyId;
    },
    async run(action, user, currentUserId) {
      if (busyId) return { status: 'busy' };
      if (availableAction(user, currentUserId, enabled) !== action) return { status: 'notAllowed' };
      setBusy(user.userId);
      try {
        if (!(await confirm(confirmText(action, user)))) return { status: 'cancelled' };
        let result;
        try {
          result = await submit(user.userId, action);
        } catch {
          result = { status: 0, body: null, networkError: 'request failed' };
        }
        const outcome = describeActionResult(action, user, result);
        if (outcome.refresh && typeof refresh === 'function') {
          try {
            await refresh();
          } catch {
            // The message already says what happened; the list keeps its last server state.
          }
        }
        return { status: 'done', outcome };
      } finally {
        setBusy(null);
      }
    },
  };
}

module.exports = {
  ACCOUNT_ACTIONS_ENABLED,
  ACTION_MESSAGES,
  accountActionPath,
  availableAction,
  confirmText,
  createAccountActionRunner,
  describeActionResult,
  isOwnAccount,
};
