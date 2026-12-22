// FR-078 Dietitian Verification: pure helpers for the System Administrator review screen. No network, no storage.
// Statuses and transitions match Admin/AdminDietitianVerificationService.cs; the server re-checks everything.

const STATUSES = Object.freeze(['Pending', 'Verified', 'Rejected']);

const FILTERS = Object.freeze([
  Object.freeze({ value: 'Pending', label: 'Pending' }),
  Object.freeze({ value: 'Verified', label: 'Verified' }),
  Object.freeze({ value: 'Rejected', label: 'Rejected' }),
  Object.freeze({ value: null, label: 'All' }),
]);

const MESSAGES = Object.freeze({
  forbidden: 'Only a System Administrator can open this page.',
  loadFailed: 'The dietitian list could not be loaded. Try again.',
  notFound: 'This dietitian was not found. Refresh the list.',
  verifyFailed: 'The dietitian could not be verified.',
  rejectFailed: 'The dietitian could not be rejected.',
  emptyPending: 'No dietitians are waiting for verification.',
  emptyFilter: 'No dietitians match this filter.',
  cannotDecide: 'This account cannot be decided here: it is suspended or does not have the Dietitian role.',
});

const text = (value) => (typeof value === 'string' ? value : '');

function pickItem(raw) {
  if (!raw || typeof raw !== 'object' || typeof raw.dietitianId !== 'string') return null;
  const status = STATUSES.includes(raw.verificationStatus) ? raw.verificationStatus : null;
  if (!status) return null;
  return {
    dietitianId: raw.dietitianId,
    fullName: text(raw.fullName) || 'Unnamed dietitian',
    email: text(raw.email),
    role: text(raw.role),
    accountStatus: text(raw.accountStatus),
    verificationStatus: status,
    specialization: text(raw.specialization) || null,
    languages: Array.isArray(raw.languages) ? raw.languages.filter((item) => typeof item === 'string' && item.trim()) : [],
    clinicName: text(raw.clinicName) || null,
    offersOnline: raw.offersOnline === true,
    offersInPerson: raw.offersInPerson === true,
    consultationPrice: typeof raw.consultationPrice === 'number' ? raw.consultationPrice : null,
    consultationCurrency: text(raw.consultationCurrency) || null,
    // Only the server decides whether a decision is allowed.
    canDecide: raw.canDecide === true && status === 'Pending',
  };
}

function pickList(body) {
  if (!body || typeof body !== 'object' || !Array.isArray(body.items)) return null;
  return {
    items: body.items.map(pickItem).filter(Boolean),
    pendingCount: Number.isInteger(body.pendingCount) && body.pendingCount >= 0 ? body.pendingCount : 0,
  };
}

function statusTone(status) {
  if (status === 'Verified') return 'success';
  if (status === 'Rejected') return 'failed';
  return 'pending';
}

function modesLabel(item) {
  if (item.offersOnline && item.offersInPerson) return 'Online and in person';
  if (item.offersOnline) return 'Online';
  if (item.offersInPerson) return 'In person';
  return 'Not set';
}

/** The review details shown on each card, as [label, value] pairs. Never shows ids. */
function reviewRows(item) {
  const rows = [
    ['E-mail', item.email || 'Not available'],
    ['Specialization', item.specialization || 'Not set'],
    ['Languages', item.languages.length ? item.languages.join(', ') : 'Not set'],
    ['Visit modes', modesLabel(item)],
    ['Affiliation', item.clinicName || 'Independent'],
    ['Consultation price',
      item.consultationPrice != null && item.consultationCurrency
        ? `${item.consultationPrice} ${item.consultationCurrency}`
        : 'Not set'],
    ['Account', item.accountStatus || 'Unknown'],
  ];
  return rows;
}

/** What the screen shows for the current load state: one of loading, forbidden, error, empty, list. */
function viewState(data, filter) {
  if (data.error?.forbidden) return { kind: 'forbidden', message: MESSAGES.forbidden };
  if (data.error) return { kind: 'error', message: data.error.title || MESSAGES.loadFailed };
  if (!data.value) return { kind: 'loading' };
  if (data.value.items.length === 0) return { kind: 'empty', message: filter === 'Pending' ? MESSAGES.emptyPending : MESSAGES.emptyFilter };
  return { kind: 'list' };
}

/** The decision actions available for an item (none unless the server allows a decision). */
function actionsFor(item) {
  return item && item.canDecide ? ['verify', 'reject'] : [];
}

function confirmText(item, decision) {
  return decision === 'verify'
    ? `Verify ${item.fullName}? They will appear in the dietitian directory and can be booked. This decision is final.`
    : `Reject ${item.fullName}? They will stay out of the directory and booking. This decision is final.`;
}

function successText(item, decision) {
  return decision === 'verify' ? `${item.fullName} is now verified.` : `${item.fullName} was rejected.`;
}

/**
 * Applies a successful decision to the list shown, before the refresh: the item takes the server's status and loses
 * its actions; if the filter no longer matches it, it leaves the list. pendingCount drops by one.
 */
function applyDecision(list, decided, filter) {
  if (!list || !decided) return list;
  const items = list.items
    .map((item) => (item.dietitianId === decided.dietitianId ? decided : item))
    .filter((item) => !filter || item.verificationStatus === filter);
  return { items, pendingCount: Math.max(0, list.pendingCount - 1) };
}

module.exports = {
  FILTERS,
  MESSAGES,
  STATUSES,
  actionsFor,
  applyDecision,
  confirmText,
  modesLabel,
  pickItem,
  pickList,
  reviewRows,
  statusTone,
  successText,
  viewState,
};
