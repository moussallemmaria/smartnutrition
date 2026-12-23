// FR-077 Part 7A. System Administrator overview and user directory (read only). Matches
// Controllers/AdminOverviewController.cs (GET /api/admin/overview: counts only) and
// Controllers/AdminUsersController.cs (GET /api/admin/users: search, role, status, page, pageSize).
// Only the fields those endpoints return are read, and of those only what the screens need: the overview keeps
// counts; a listed user keeps display name, e-mail, role, account status and registration date (the id is used only
// as a list key). Nothing here changes an account; suspend and reactivate are not part of this screen.

const ROLES = Object.freeze(['User', 'Dietitian', 'ClinicAdmin', 'Admin']);
const ACCOUNT_STATUSES = Object.freeze(['Active', 'Suspended', 'DeletionRequested']);
const LIMITS = Object.freeze({ searchMax: 100, pageSize: 25, pageMax: 10000 });

const ROLE_LABELS = Object.freeze({ User: 'User', Dietitian: 'Dietitian', ClinicAdmin: 'Clinic administrator', Admin: 'System administrator' });
const STATUS_LABELS = Object.freeze({ Active: 'Active', Suspended: 'Suspended', DeletionRequested: 'Deletion requested' });

const ROLE_FILTERS = Object.freeze([{ value: null, label: 'All roles' }, ...ROLES.map((value) => ({ value, label: ROLE_LABELS[value] }))]);
const STATUS_FILTERS = Object.freeze([{ value: null, label: 'All statuses' }, ...ACCOUNT_STATUSES.map((value) => ({ value, label: STATUS_LABELS[value] }))]);

const ADMIN_MESSAGES = Object.freeze({
  forbidden: 'Only a System Administrator can open this page.',
  overviewFailed: 'The platform overview could not be loaded.',
  usersFailed: 'The user list could not be loaded.',
  searchTooLong: `Search for at most ${LIMITS.searchMax} characters.`,
  searchInvalid: 'Search can contain letters, numbers, spaces and punctuation only.',
  noUsers: 'No users yet.',
  noMatches: 'No users match this search or filter.',
});

// eslint-disable-next-line no-control-regex
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;

function validateSearch(text) {
  const value = typeof text === 'string' ? text.trim() : '';
  if (value.length > LIMITS.searchMax) return { ok: false, error: ADMIN_MESSAGES.searchTooLong };
  if (CONTROL.test(value)) return { ok: false, error: ADMIN_MESSAGES.searchInvalid };
  return { ok: true, value };
}

// Query string for GET /api/admin/users. Unknown roles or statuses and out-of-range pages are never sent.
function adminUsersQuery({ search, role, status, page, pageSize } = {}) {
  const parts = [];
  const checked = validateSearch(search);
  if (checked.ok && checked.value) parts.push(`search=${encodeURIComponent(checked.value)}`);
  if (ROLES.includes(role)) parts.push(`role=${encodeURIComponent(role)}`);
  if (ACCOUNT_STATUSES.includes(status)) parts.push(`status=${encodeURIComponent(status)}`);
  const safePage = Number.isInteger(page) && page >= 1 && page <= LIMITS.pageMax ? page : 1;
  parts.push(`page=${safePage}`);
  const size = Number.isInteger(pageSize) && pageSize >= 1 && pageSize <= 100 ? pageSize : LIMITS.pageSize;
  parts.push(`pageSize=${size}`);
  return `?${parts.join('&')}`;
}

const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);

function breakdown(raw, known) {
  const source = raw && typeof raw === 'object' ? raw : {};
  const byStatus = source.byStatus && typeof source.byStatus === 'object' ? source.byStatus : {};
  const keys = [...known, ...Object.keys(byStatus).filter((key) => !known.includes(key) && /^[A-Za-z]{1,40}$/.test(key))];
  return { total: count(source.total), byStatus: keys.map((key) => ({ key, count: count(byStatus[key]) })) };
}

// Counts only. Anything else in the response is ignored.
function pickOverview(body) {
  if (!body || typeof body !== 'object' || !body.users) return null;
  const generated = Date.parse(body.generatedAt);
  return {
    generatedAt: Number.isFinite(generated) ? new Date(generated).toISOString() : null,
    users: breakdown(body.users, ROLES),
    dietitians: breakdown(body.dietitians, ['Pending', 'Verified', 'Rejected']),
    clinics: count(body.clinics),
    appointments: breakdown(body.appointments, []),
    payments: breakdown(body.payments, []),
    pendingDietitianApplications: count(body.pendingDietitianApplications),
    clinicPlatformFees: breakdown(body.clinicPlatformFees, ['Due', 'Overdue', 'Paid', 'Waived']),
    notifications: {
      total: count(body.notifications?.total),
      sent: count(body.notifications?.sent),
      notSent: count(body.notifications?.notSent),
    },
  };
}

const text = (value, max) => (typeof value === 'string' ? value.slice(0, max) : '');

function pickUser(raw) {
  if (!raw || typeof raw !== 'object' || typeof raw.userId !== 'string' || !raw.userId) return null;
  const registered = Date.parse(raw.registeredAt);
  return {
    userId: raw.userId,
    displayName: text(raw.displayName, 120) || 'Unnamed account',
    email: text(raw.email, 254),
    role: ROLES.includes(raw.role) ? raw.role : 'Unknown',
    accountStatus: ACCOUNT_STATUSES.includes(raw.accountStatus) ? raw.accountStatus : 'Unknown',
    registeredAt: Number.isFinite(registered) ? new Date(registered).toISOString() : null,
  };
}

function pickUserList(body) {
  if (!body || typeof body !== 'object' || !Array.isArray(body.items)) return null;
  const page = Number.isInteger(body.page) && body.page >= 1 ? body.page : 1;
  const totalPages = count(body.totalPages);
  return {
    items: body.items.map(pickUser).filter(Boolean),
    page,
    pageSize: Number.isInteger(body.pageSize) && body.pageSize >= 1 ? body.pageSize : LIMITS.pageSize,
    totalCount: count(body.totalCount),
    totalPages,
    hasPrevious: page > 1,
    hasNext: page < totalPages,
  };
}

function pageLabel(list) {
  if (!list || list.totalCount === 0) return 'No users';
  return `Page ${list.page} of ${Math.max(list.totalPages, 1)} · ${list.totalCount} ${list.totalCount === 1 ? 'user' : 'users'}`;
}

function statusTone(accountStatus) {
  if (accountStatus === 'Active') return 'success';
  if (accountStatus === 'Suspended') return 'failed';
  return 'pending';
}

function formatDate(iso, locale) {
  if (!iso) return 'Unknown';
  try {
    return new Date(iso).toLocaleDateString(locale || undefined, { year: 'numeric', month: 'short', day: 'numeric' });
  } catch {
    return iso.slice(0, 10);
  }
}

const label = (key) => ROLE_LABELS[key] || STATUS_LABELS[key] || key.replace(/([a-z])([A-Z])/g, '$1 $2');

// The overview's sections as [title, total, rows] for the screen.
function overviewSections(overview) {
  if (!overview) return [];
  const rows = (part) => part.byStatus.map(({ key, count: n }) => [label(key), n]);
  return [
    { title: 'Users', total: overview.users.total, rows: rows(overview.users) },
    { title: 'Dietitians', total: overview.dietitians.total, rows: [...rows(overview.dietitians), ['Applications waiting for review', overview.pendingDietitianApplications]] },
    { title: 'Clinics', total: overview.clinics, rows: [] },
    { title: 'Appointments', total: overview.appointments.total, rows: rows(overview.appointments) },
    { title: 'Payments', total: overview.payments.total, rows: rows(overview.payments) },
    { title: 'Clinic platform fees', total: overview.clinicPlatformFees.total, rows: rows(overview.clinicPlatformFees) },
    { title: 'Notifications', total: overview.notifications.total, rows: [['Sent', overview.notifications.sent], ['Not sent', overview.notifications.notSent]] },
  ];
}

function userRows(user, { locale } = {}) {
  return [
    ['E-mail', user.email || 'Not provided'],
    ['Role', ROLE_LABELS[user.role] || user.role],
    ['Registered', formatDate(user.registeredAt, locale)],
  ];
}

// How the screens treat a response of either endpoint. Network failures are 'connection', never 'forbidden'.
function classifyAdminResponse({ status, networkError } = {}) {
  if (networkError || !Number.isInteger(status) || status === 0) return 'connection';
  if (status === 401) return 'unauthorized';
  if (status === 403) return 'forbidden';
  if (status === 400) return 'invalid';
  if (status === 429) return 'rateLimited';
  if (status === 503) return 'unavailable';
  if (status === 200) return 'ok';
  return 'failed';
}

function emptyListMessage({ search, role, status } = {}) {
  return (search && search.trim()) || role || status ? ADMIN_MESSAGES.noMatches : ADMIN_MESSAGES.noUsers;
}

module.exports = {
  ACCOUNT_STATUSES,
  ADMIN_MESSAGES,
  LIMITS,
  ROLES,
  ROLE_FILTERS,
  ROLE_LABELS,
  STATUS_FILTERS,
  STATUS_LABELS,
  adminUsersQuery,
  classifyAdminResponse,
  emptyListMessage,
  formatDate,
  overviewSections,
  pageLabel,
  pickOverview,
  pickUserList,
  statusTone,
  userRows,
  validateSearch,
};
