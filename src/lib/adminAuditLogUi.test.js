const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  AUDIT_MESSAGES,
  auditLogQuery,
  auditPageLabel,
  describeAuditResult,
  entryRows,
  formatTimestamp,
  pickAuditList,
  validateAuditFilters,
} = require('./adminAuditLogUi.js');

const root = path.join(__dirname, '..', '..');
const read = (file) => fs.readFileSync(path.join(root, file), 'utf8');
const id = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

// Same shape as AdminAuditLogItem / AdminAuditLogResponse (camelCase JSON).
const entry = (overrides = {}) => ({
  auditEntryId: id(1), occurredAt: '2026-12-01T09:05:00Z', action: 'catalog.food.retire', resourceType: 'Food',
  resourceId: id(7), actorUserId: id(2), actorName: 'Admin Person', changedFields: ['CatalogStatus'], ...overrides,
});
const page = (items, extra = {}) => ({ items, page: 1, pageSize: 25, totalCount: items.length, totalPages: 1, ...extra });

test('filters are checked like the server and become exactly the query', () => {
  const checked = validateAuditFilters({ action: ' user.suspend ', resourceType: 'User', resourceId: ' abc ', actor: { userId: id(2), name: 'A' }, from: '2026-12-01', to: '2026-12-21' });
  assert.equal(checked.ok, true);
  assert.equal(auditLogQuery(checked.filters, 2),
    `?action=user.suspend&resourceType=User&resourceId=abc&actorUserId=${id(2)}&from=2026-12-01&to=2026-12-21&page=2&pageSize=25`);
  assert.equal(auditLogQuery({}, 0), '?page=1&pageSize=25');
  assert.equal(auditLogQuery({ resourceType: 'Payment', action: 'DROP TABLE', from: '2026-02-30' }), '?page=1&pageSize=25');
});

test('invalid filters return field errors and load nothing', () => {
  const bad = validateAuditFilters({ action: 'Catalog Food', resourceId: 'x'.repeat(101), from: '21/12/2026', to: '2026-02-30' });
  assert.deepEqual(Object.keys(bad.errors).sort(), ['action', 'from', 'resourceId', 'to']);
  assert.equal(validateAuditFilters({ from: '2026-12-05', to: '2026-12-01' }).errors.to, AUDIT_MESSAGES.order);
  assert.equal(validateAuditFilters({ from: '2025-01-01', to: '2026-12-01' }).errors.to, AUDIT_MESSAGES.range);
});

test('entries parse safely and show only safe fields', () => {
  const list = pickAuditList(page([entry({ beforeValues: { Name: 'secret value' }, actorEmail: 'a@b.c' }), { auditEntryId: 'bad' }], { totalCount: 30, totalPages: 2 }));
  assert.equal(list.items.length, 1);
  assert.deepEqual(Object.keys(list.items[0]).sort(), ['action', 'actorName', 'actorUserId', 'auditEntryId', 'changedFields', 'occurredAt', 'resourceId', 'resourceType']);
  assert.equal(list.hasNext, true);
  assert.equal(auditPageLabel(list), 'Page 1 of 2 · 30 entries');
  const rows = entryRows(list.items[0]);
  assert.deepEqual(rows[0], ['When', '2026-12-01 09:05 UTC']);
  assert.deepEqual(rows[2], ['Item', `Food · ${id(7)}`]);
  assert.ok(!JSON.stringify(rows).includes('secret value'));
  assert.equal(formatTimestamp('nonsense'), 'Unknown time');
  assert.equal(pickAuditList({}), null);
});

test('results map ok, empty, session, forbidden, invalid, unavailable, connection and server error', () => {
  assert.equal(describeAuditResult({ status: 200, body: page([]) }).value.items.length, 0);
  assert.equal(describeAuditResult({ status: 200, body: null }).title, AUDIT_MESSAGES.listFailed);
  assert.equal(describeAuditResult({ status: 401 }).unauthorized, true);
  assert.equal(describeAuditResult({ status: 403 }).title, AUDIT_MESSAGES.forbidden);
  const invalid = describeAuditResult({ status: 400, body: { errors: { ActorUserId: ['The administrator id is not valid.'], to: ['Choose a range of up to 366 days.'] } } });
  assert.deepEqual(invalid.errors, { actor: 'The administrator id is not valid.', to: 'Choose a range of up to 366 days.' });
  assert.equal(describeAuditResult({ status: 503 }).title, AUDIT_MESSAGES.unavailable);
  assert.equal(describeAuditResult({ status: 0, networkError: 'offline' }).connection, true);
  assert.equal(describeAuditResult({ status: 500 }).kind, 'danger');
});

test('viewer is read-only and linked from the System Admin home', () => {
  const api = read('src/api/adminAuditLog.js');
  assert.doesNotMatch(api, /method:/);
  assert.match(api, /\/api\/admin\/audit-log/);
  const screen = read('src/app/admin/audit-log.js');
  assert.doesNotMatch(screen, /Delete|Edit entry|PUT|POST/);
  const home = read('src/components/SystemAdminHome.js');
  // Opened from the System Admin side menu (Platform operations), not a Home tile.
  assert.match(home, /<SideMenu visible=\{menuOpen\}[^\n]*sections=\{ADMIN_MENU_SECTIONS\}/);
  assert.match(home, /onPress=\{\(\) => setMenuOpen\(true\)\}/);
  assert.match(home, /key: 'operations',\s+title: 'Platform operations'/);
  assert.match(home, /label: 'Audit log', href: '\/admin\/audit-log'/);
  assert.doesNotMatch(home, /title="Audit log"/);
});
