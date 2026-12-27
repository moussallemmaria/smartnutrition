const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACCOUNT_STATUSES,
  ADMIN_MESSAGES,
  LIMITS,
  ROLE_FILTERS,
  STATUS_FILTERS,
  STATUS_LABELS,
  adminUsersQuery,
  classifyAdminResponse,
  emptyListMessage,
  overviewSections,
  pageLabel,
  pickOverview,
  pickUserList,
  statusTone,
  userRows,
  validateSearch,
} = require('./adminUi.js');

const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');

// Shapes as Controllers/AdminOverviewController.cs and AdminUsersController.cs serialize them (camelCase properties,
// dictionary keys as stored).
const overviewBody = {
  generatedAt: '2026-12-20T18:00:00Z',
  users: { total: 8, byStatus: { User: 3, Dietitian: 3, ClinicAdmin: 1, Admin: 1 } },
  dietitians: { total: 3, byStatus: { Pending: 1, Verified: 2, Rejected: 0 } },
  clinics: 1,
  appointments: { total: 34, byStatus: { Pending: 2, Confirmed: 30, Cancelled: 2 } },
  payments: { total: 32, byStatus: { Paid: 30, Failed: 2 } },
  pendingDietitianApplications: 1,
  clinicPlatformFees: { total: 0, byStatus: { Due: 0, Paid: 0, Waived: 0, Overdue: 0 } },
  notifications: { total: 5, sent: 4, notSent: 1 },
};
const userBody = (overrides = {}) => ({
  items: [
    { userId: 'b0000000-0000-4000-8000-000000000001', displayName: 'Lina Haddad', email: 'lina@example.invalid', role: 'User', accountStatus: 'Active', registeredAt: '2026-11-01T08:00:00Z' },
    { userId: 'b0000000-0000-4000-8000-000000000002', displayName: 'Karim Saleh', email: 'karim@example.invalid', role: 'Dietitian', accountStatus: 'Suspended', registeredAt: '2026-10-01T08:00:00Z' },
    { userId: 'b0000000-0000-4000-8000-000000000003', displayName: 'Maya Aoun', email: 'maya@example.invalid', role: 'User', accountStatus: 'DeletionRequested', registeredAt: '2026-09-01T08:00:00Z' },
  ],
  page: 1,
  pageSize: 25,
  totalCount: 3,
  totalPages: 1,
  ...overrides,
});

// Query, search, filters, pagination.
test('the directory query sends only known filters, a valid search and a safe page', () => {
  assert.equal(adminUsersQuery(), '?page=1&pageSize=25');
  assert.equal(adminUsersQuery({ search: '  lina@example.invalid ', role: 'Dietitian', status: 'Suspended', page: 3 }),
    '?search=lina%40example.invalid&role=Dietitian&status=Suspended&page=3&pageSize=25');
  assert.equal(adminUsersQuery({ search: 'Ana & Bo', role: 'Owner', status: 'Banned', page: 0 }), '?search=Ana%20%26%20Bo&page=1&pageSize=25');
  assert.equal(adminUsersQuery({ page: 10001, pageSize: 500 }), '?page=1&pageSize=25');
  assert.equal(adminUsersQuery({ search: 'x'.repeat(101) }), '?page=1&pageSize=25');
  assert.ok(!adminUsersQuery({ role: 'Admin' }).includes('userId'));
});

test('search is trimmed, at most 100 characters and free of control characters', () => {
  assert.deepEqual(validateSearch('  karim '), { ok: true, value: 'karim' });
  assert.deepEqual(validateSearch(''), { ok: true, value: '' });
  assert.deepEqual(validateSearch('x'.repeat(LIMITS.searchMax)), { ok: true, value: 'x'.repeat(100) });
  assert.equal(validateSearch('x'.repeat(101)).error, ADMIN_MESSAGES.searchTooLong);
  assert.equal(validateSearch('lina\u0000').error, ADMIN_MESSAGES.searchInvalid);
  assert.equal(validateSearch('a\nb').error, ADMIN_MESSAGES.searchInvalid);
});

test('role and status filters match the backend values', () => {
  assert.deepEqual(ROLE_FILTERS.map((option) => option.value), [null, 'User', 'Dietitian', 'ClinicAdmin', 'Admin']);
  assert.deepEqual(STATUS_FILTERS.map((option) => option.value), [null, 'Active', 'Suspended', 'DeletionRequested']);
  assert.deepEqual(ACCOUNT_STATUSES, ['Active', 'Suspended', 'DeletionRequested']);
});

test('pagination flags and labels follow the server page counts', () => {
  const middle = pickUserList(userBody({ page: 2, totalPages: 3, totalCount: 60 }));
  assert.equal(middle.hasPrevious, true);
  assert.equal(middle.hasNext, true);
  assert.equal(pageLabel(middle), 'Page 2 of 3 · 60 users');
  const last = pickUserList(userBody({ page: 3, totalPages: 3, totalCount: 60 }));
  assert.equal(last.hasNext, false);
  const single = pickUserList(userBody({ items: [userBody().items[0]], totalCount: 1 }));
  assert.equal(pageLabel(single), 'Page 1 of 1 · 1 user');
  assert.equal(single.hasPrevious, false);
});

// Statuses.
test('Active, Suspended and DeletionRequested are shown with their own labels and tones', () => {
  const list = pickUserList(userBody());
  assert.deepEqual(list.items.map((user) => user.accountStatus), ['Active', 'Suspended', 'DeletionRequested']);
  assert.deepEqual(list.items.map((user) => STATUS_LABELS[user.accountStatus]), ['Active', 'Suspended', 'Deletion requested']);
  assert.deepEqual(list.items.map((user) => statusTone(user.accountStatus)), ['success', 'failed', 'pending']);
});

// Only the returned, needed fields.
test('a listed user keeps only name, e-mail, role, status and registration date', () => {
  const body = userBody();
  Object.assign(body.items[0], {
    passwordHash: 'x', accessToken: 'eyJhbGciOi.x.y', phone: '+961 70 000 000', medicalNotes: 'diabetes', weightKg: 80,
    suspendedByUserId: 'a0000000-0000-4000-8000-000000000001', dateOfBirth: '1990-01-01',
  });
  const [user] = pickUserList(body).items;
  assert.deepEqual(Object.keys(user), ['userId', 'displayName', 'email', 'role', 'accountStatus', 'registeredAt']);
  const rows = userRows(user, { locale: 'en-US' });
  assert.deepEqual(rows, [['E-mail', 'lina@example.invalid'], ['Role', 'User'], ['Registered', 'Nov 1, 2026']]);
  assert.ok(!JSON.stringify(rows).includes(user.userId), 'the id is a list key only, never shown');
});

test('unexpected roles, statuses and items without an id are not trusted', () => {
  const list = pickUserList(userBody({ items: [{ userId: 'u1', displayName: '', email: 5, role: 'Root', accountStatus: 'Banned', registeredAt: 'soon' }, { displayName: 'No id' }] }));
  assert.equal(list.items.length, 1);
  assert.deepEqual(list.items[0], { userId: 'u1', displayName: 'Unnamed account', email: '', role: 'Unknown', accountStatus: 'Unknown', registeredAt: null });
  assert.equal(pickUserList({ items: 'nope' }), null);
  assert.equal(pickUserList(null), null);
});

test('the overview keeps counts only and ignores anything else', () => {
  const overview = pickOverview({ ...overviewBody, recentUsers: [{ email: 'x@example.invalid' }], connectionString: 'Host=x' });
  assert.ok(!JSON.stringify(overview).includes('example.invalid'));
  assert.ok(!JSON.stringify(overview).includes('Host='));
  assert.deepEqual(overview.users.byStatus, [
    { key: 'User', count: 3 }, { key: 'Dietitian', count: 3 }, { key: 'ClinicAdmin', count: 1 }, { key: 'Admin', count: 1 },
  ]);
  assert.equal(overview.users.total, 8);
  assert.equal(overview.clinics, 1);
  assert.deepEqual(overview.notifications, { total: 5, sent: 4, notSent: 1 });
  const sections = overviewSections(overview);
  assert.deepEqual(sections.map((section) => [section.title, section.total]), [
    ['Users', 8], ['Dietitians', 3], ['Clinics', 1], ['Appointments', 34], ['Payments', 32], ['Clinic platform fees', 0], ['Notifications', 5],
  ]);
  assert.deepEqual(sections[0].rows, [['User', 3], ['Dietitian', 3], ['Clinic administrator', 1], ['System administrator', 1]]);
  assert.deepEqual(sections[1].rows.at(-1), ['Applications waiting for review', 1]);
  assert.deepEqual(sections[5].rows.map(([label]) => label), ['Due', 'Overdue', 'Paid', 'Waived']);
});

test('bad counts become zero and odd keys are dropped', () => {
  const overview = pickOverview({ users: { total: -4, byStatus: { User: 2.5, Admin: '1', 'drop table': 3, Legacy: 2 } } });
  assert.equal(overview.users.total, 0);
  assert.deepEqual(overview.users.byStatus.map(({ key, count }) => [key, count]), [['User', 0], ['Dietitian', 0], ['ClinicAdmin', 0], ['Admin', 0], ['Legacy', 2]]);
  assert.equal(pickOverview({}), null);
  assert.equal(pickOverview(null), null);
});

// Loading, empty, error, unauthorized.
test('responses are classified for the screens; a network failure is never "forbidden"', () => {
  assert.equal(classifyAdminResponse({ status: 200 }), 'ok');
  assert.equal(classifyAdminResponse({ status: 401 }), 'unauthorized');
  assert.equal(classifyAdminResponse({ status: 403 }), 'forbidden');
  assert.equal(classifyAdminResponse({ status: 400 }), 'invalid');
  assert.equal(classifyAdminResponse({ status: 429 }), 'rateLimited');
  assert.equal(classifyAdminResponse({ status: 503 }), 'unavailable');
  assert.equal(classifyAdminResponse({ status: 500 }), 'failed');
  assert.equal(classifyAdminResponse({ status: 0, networkError: 'Cannot reach the server.' }), 'connection');
  assert.equal(classifyAdminResponse({ status: 403, networkError: 'x' }), 'connection');
  assert.equal(classifyAdminResponse(undefined), 'connection');
});

test('empty lists explain whether there are no users or no matches', () => {
  assert.equal(emptyListMessage({ search: '', role: null, status: null }), 'No users yet.');
  assert.equal(emptyListMessage({ search: 'zz' }), 'No users match this search or filter.');
  assert.equal(emptyListMessage({ status: 'Suspended' }), 'No users match this search or filter.');
  assert.equal(pageLabel(pickUserList(userBody({ items: [], totalCount: 0, totalPages: 0 }))), 'No users');
});

// Wiring.
test('the overview and directory calls are plain GETs with the token only', () => {
  const api = read('api/admin.js');
  assert.match(api, /request\('\/api\/admin\/overview', \{ token \}\)/);
  assert.match(api, /request\(`\/api\/admin\/users\$\{adminUsersQuery\(filters\)\}`, \{ token \}\)/);
  // The only POSTs are the gated Part 7B account action (adminAccountActions.test.js) and the Part 8D1 clinic
  // creation (adminClinicsUi.test.js).
  assert.equal((api.match(/method: 'POST'/g) || []).length, 2);
  assert.match(api, /return request\(path, \{ method: 'POST', token, retry: false \}\);/);
  assert.match(api, /request\('\/api\/admin\/clinics', \{ method: 'POST', token, body:/);
  assert.match(api, /case 'unauthorized':\n\s+return failure\(status, body, 'Your session has ended\. Sign in again\.', \{ unauthorized: true \}\);/);
  assert.match(api, /case 'forbidden':\n\s+return failure\(status, body, ADMIN_MESSAGES\.forbidden, \{ forbidden: true, kind: 'warning' \}\);/);
});

test('both screens handle loading, empty, error, forbidden and signed-out states', () => {
  for (const file of ['app/admin/overview.js', 'app/admin/users.js']) {
    const screen = read(file);
    assert.match(screen, /<ActivityIndicator/, `${file} loading`);
    assert.match(screen, /result\.unauthorized\) \{\n\s+await expired\(\);/, `${file} signed out`);
    assert.match(screen, /router\.replace\('\/sign-in\?expired=1'\)/, `${file} signed out`);
    assert.match(screen, /forbidden \? <MessageBox kind="warning" title=\{ADMIN_MESSAGES\.forbidden\} \/>/, `${file} forbidden`);
    assert.match(screen, /<GhostButton title="Try again" onPress=\{load\} \/>/, `${file} error retry`);
    if (file === 'app/admin/overview.js') assert.ok(!/suspend|reactivate/i.test(screen.replace(/Suspended/g, '')), 'the overview has no suspension action');
    assert.ok(!/\{user\.userId\}|\{item\.userId\}/.test(screen.replace(/key=\{user\.userId\}/g, '')), `${file} never shows ids`);
  }
  assert.match(read('app/admin/users.js'), /emptyListMessage\(query\)/);
});

test('the System Administrator home links to the overview and the user directory, keeping the existing tiles', () => {
  const home = read('components/SystemAdminHome.js');
  assert.ok(home.includes("router.push('/admin/overview')"));
  // Users and Profile are bottom tabs; the drawer also pins Profile and Sign out at the bottom.
  const nav = require('./bottomNav');
  assert.deepEqual(
    nav.SYSTEM_ADMIN_NAV_TABS.map((tab) => [tab.label, tab.href]),
    [['Home', '/home'], ['Users', '/admin/users'], ['Clinics', '/admin/clinics'], ['Restaurants', '/admin/restaurants'], ['Profile', '/profile']],
  );
  assert.match(home, /sections=\{ADMIN_MENU_SECTIONS\} footer=\{ADMIN_MENU_FOOTER\}/);
  assert.match(home, /key: 'profile', label: 'Profile'[^\n]*href: '\/profile'/);
  assert.match(home, /key: 'signout'[\s\S]*?await signOutSession\(\);\s+router\.replace\('\/welcome'\)/);
  assert.match(home, /label: 'Dietitian applications', href: '\/admin\/dietitian-applications'/);
  assert.match(read('app/home.js'), /setAccountKind\('systemAdmin', session\.user\?\.id \?\? null\)/);
  // Platform fees moved to the side menu's Platform operations section.
  assert.match(home, /<SideMenu visible=\{menuOpen\}[^\n]*sections=\{ADMIN_MENU_SECTIONS\}/);
  assert.match(home, /label: 'Platform fees', href: '\/admin\/platform-fees'/);
});
