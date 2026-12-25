const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./adminDietitianVerificationUi');

const root = path.join(__dirname, '..');
const read = (relative) => fs.readFileSync(path.join(root, relative), 'utf8');

const pendingRaw = {
  dietitianId: '11111111-1111-1111-1111-111111111111',
  fullName: 'Amal Pending',
  email: 'amal@example.test',
  role: 'Dietitian',
  accountStatus: 'Active',
  verificationStatus: 'Pending',
  specialization: 'Sports Nutrition',
  languages: ['Arabic', 'English'],
  clinicName: 'Cedar Clinic',
  offersOnline: true,
  offersInPerson: false,
  consultationPrice: 40,
  consultationCurrency: 'USD',
  canDecide: true,
};
const verifiedRaw = { ...pendingRaw, dietitianId: '22222222-2222-2222-2222-222222222222', fullName: 'Vera Verified', verificationStatus: 'Verified', canDecide: false, clinicName: null };
const suspendedRaw = { ...pendingRaw, dietitianId: '33333333-3333-3333-3333-333333333333', fullName: 'Sami Suspended', accountStatus: 'Suspended', canDecide: false };

test('the list response is read safely and keeps only known statuses', () => {
  const list = ui.pickList({ items: [pendingRaw, verifiedRaw, { dietitianId: 'x', verificationStatus: 'Approved' }, null], pendingCount: 1 });
  assert.equal(list.items.length, 2);
  assert.equal(list.pendingCount, 1);
  assert.deepEqual(ui.STATUSES, ['Pending', 'Verified', 'Rejected']);
  assert.equal(ui.pickList(null), null);
  assert.equal(ui.pickList({ items: 'no' }), null);
  assert.equal(ui.pickList({ items: [], pendingCount: -3 }).pendingCount, 0);
});

test('Pending entries show their status and the Verify/Reject actions only when the server allows them', () => {
  const pending = ui.pickItem(pendingRaw);
  assert.equal(ui.statusTone(pending.verificationStatus), 'pending');
  assert.deepEqual(ui.actionsFor(pending), ['verify', 'reject']);
  assert.deepEqual(ui.actionsFor(ui.pickItem(verifiedRaw)), []);
  assert.deepEqual(ui.actionsFor(ui.pickItem(suspendedRaw)), []);
  assert.equal(ui.statusTone('Verified'), 'success');
  assert.equal(ui.statusTone('Rejected'), 'failed');
  // A forged canDecide on a decided item never shows actions.
  assert.deepEqual(ui.actionsFor(ui.pickItem({ ...verifiedRaw, canDecide: true })), []);
});

test('review rows show the existing details and never ids', () => {
  const rows = Object.fromEntries(ui.reviewRows(ui.pickItem(pendingRaw)));
  assert.equal(rows['E-mail'], 'amal@example.test');
  assert.equal(rows.Specialization, 'Sports Nutrition');
  assert.equal(rows.Languages, 'Arabic, English');
  assert.equal(rows['Visit modes'], 'Online');
  assert.equal(rows.Affiliation, 'Cedar Clinic');
  assert.equal(rows['Consultation price'], '40 USD');
  assert.equal(Object.fromEntries(ui.reviewRows(ui.pickItem(verifiedRaw))).Affiliation, 'Independent');
  assert.ok(!JSON.stringify(rows).includes(pendingRaw.dietitianId));
});

test('loading, forbidden, error, empty and list states', () => {
  assert.equal(ui.viewState({ loading: true, value: null, error: null }, 'Pending').kind, 'loading');
  assert.deepEqual(ui.viewState({ loading: false, value: null, error: { forbidden: true } }, 'Pending'), { kind: 'forbidden', message: ui.MESSAGES.forbidden });
  assert.equal(ui.viewState({ loading: false, value: null, error: { title: 'Down' } }, 'Pending').message, 'Down');
  assert.equal(ui.viewState({ loading: false, value: null, error: {} }, 'Pending').message, ui.MESSAGES.loadFailed);
  assert.equal(ui.viewState({ loading: false, value: { items: [], pendingCount: 0 } }, 'Pending').message, ui.MESSAGES.emptyPending);
  assert.equal(ui.viewState({ loading: false, value: { items: [], pendingCount: 0 } }, null).message, ui.MESSAGES.emptyFilter);
  assert.equal(ui.viewState({ loading: false, value: ui.pickList({ items: [pendingRaw], pendingCount: 1 }) }, 'Pending').kind, 'list');
});

test('a successful decision updates the list before the refresh', () => {
  const list = ui.pickList({ items: [pendingRaw, suspendedRaw], pendingCount: 2 });
  const decided = ui.pickItem({ ...pendingRaw, verificationStatus: 'Verified', canDecide: false });

  const pendingView = ui.applyDecision(list, decided, 'Pending');
  assert.deepEqual(pendingView.items.map((item) => item.fullName), ['Sami Suspended']);
  assert.equal(pendingView.pendingCount, 1);

  const allView = ui.applyDecision(list, decided, null);
  assert.equal(allView.items[0].verificationStatus, 'Verified');
  assert.deepEqual(ui.actionsFor(allView.items[0]), []);
  assert.equal(ui.successText(decided, 'verify'), 'Amal Pending is now verified.');
  assert.equal(ui.successText(decided, 'reject'), 'Amal Pending was rejected.');
  assert.match(ui.confirmText(decided, 'verify'), /final/);
});

test('API client sends no body, never retries a decision and uses only the FR-078 routes', () => {
  const api = read('api/adminDietitianVerification.js');
  assert.ok(api.includes('/api/admin/dietitian-verification'));
  assert.equal((api.match(/\bretry: false \}/g) || []).length, 1);
  assert.doesNotMatch(api, /\bbody: /);
  assert.match(api, /\{ method: 'POST', token, retry: false \}/);
  assert.match(api, /if \(status === 403\) return failure\(status, body, MESSAGES\.forbidden, \{ forbidden: true/);
  assert.match(api, /decision !== 'verify' && decision !== 'reject'/);
});

test('the screen handles every state, blocks repeated submissions and refreshes after a decision', () => {
  const screen = read('app/admin/dietitian-verification.js');
  assert.match(screen, /<ActivityIndicator/);
  assert.match(screen, /view\.kind === 'forbidden' \? <MessageBox kind="warning" title=\{MESSAGES\.forbidden\} \/>/);
  assert.match(screen, /<GhostButton title="Try again" onPress=\{load\} \/>/);
  assert.match(screen, /view\.kind === 'empty'/);
  assert.match(screen, /result\.unauthorized\) \{\n\s+await expired\(\);/);
  assert.match(screen, /if \(busy\.current\) return;/);
  assert.match(screen, /disabled=\{Boolean\(busyId\)\}/);
  assert.match(screen, /applyDecision\(current\.value, result\.value, filter\)/);
  assert.match(screen, /successText\(result\.value, decision\)[^]*await load\(\);/);
  assert.match(screen, /confirmAction\(title, confirmText\(item, decision\), action\)/);
  // Non-admins: the server answers 403 and the screen shows only the forbidden message, never a list.
  assert.match(screen, /view\.kind === 'list' \? list\.items\.map/);
  assert.equal(ui.viewState({ loading: false, value: null, error: { forbidden: true } }, null).kind, 'forbidden');
});

test('the System Administrator side menu links to the verification screen, keeping the applications entry', () => {
  const home = read('components/SystemAdminHome.js');
  assert.match(home, /<SideMenu visible=\{menuOpen\}[^\n]*sections=\{ADMIN_MENU_SECTIONS\}/);
  assert.match(home, /key: 'dietitians',\s+title: 'Dietitian management'/);
  assert.ok(home.includes("label: 'Dietitian verification', href: '/admin/dietitian-verification'"));
  assert.ok(home.includes("label: 'Dietitian applications', href: '/admin/dietitian-applications'"));
});
