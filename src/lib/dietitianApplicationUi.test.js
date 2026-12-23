const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./dietitianApplicationUi');

const root = path.join(__dirname, '..');
const read = (relative) => fs.readFileSync(path.join(root, relative), 'utf8');

const valid = {
  fullName: '  Dana   Haddad ',
  specialization: 'Clinical nutrition',
  languages: 'English, arabic, english',
  offersOnline: true,
  offersInPerson: false,
  professionalDescription: 'Registered dietitian.\nTen years.',
};

test('validateApplication normalizes and sends only professional details', () => {
  const result = ui.validateApplication(valid);
  assert.equal(result.ok, true);
  assert.deepEqual(Object.keys(result.payload).sort(), [
    'fullName', 'languages', 'offersInPerson', 'offersOnline', 'professionalDescription', 'specialization',
  ]);
  assert.equal(result.payload.fullName, 'Dana Haddad');
  assert.deepEqual(result.payload.languages, ['English', 'arabic']);
  for (const forbidden of ['email', 'role', 'status', 'verificationStatus', 'clinicId', 'userId']) {
    assert.equal(forbidden in result.payload, false, forbidden);
  }
});

test('validateApplication reports every invalid field', () => {
  const result = ui.validateApplication({ fullName: 'A', specialization: '', languages: '', offersOnline: false, offersInPerson: false,
    professionalDescription: 'x'.repeat(1001) });
  assert.equal(result.ok, false);
  assert.deepEqual(Object.keys(result.errors).sort(), ['fullName', 'languages', 'modes', 'professionalDescription', 'specialization']);
});

test('validateApplication rejects control characters but keeps newlines in the description', () => {
  assert.equal(ui.validateApplication({ ...valid, professionalDescription: 'tab\there' }).errors.professionalDescription, ui.MESSAGES.control);
  assert.equal(ui.validateApplication({ ...valid, fullName: 'Dana\u0007' }).errors.fullName, ui.MESSAGES.control);
  assert.equal(ui.validateApplication({ ...valid, professionalDescription: '   ' }).payload.professionalDescription, null);
});

test('parseLanguages enforces letters, length, de-duplication and the 10 language limit', () => {
  assert.deepEqual(ui.parseLanguages("English, O'odham, Haitian-Creole,  French  Creole ").languages,
    ['English', "O'odham", 'Haitian-Creole', 'French Creole']);
  assert.equal(ui.parseLanguages('Eng1ish').error, ui.MESSAGES.languageInvalid);
  assert.equal(ui.parseLanguages('E').error, ui.MESSAGES.languageInvalid);
  assert.equal(ui.parseLanguages(' , ').error, ui.MESSAGES.languages);
  const eleven = Array.from({ length: 11 }, (_, i) => `Lang${String.fromCharCode(97 + i).repeat(2)}`);
  assert.equal(ui.parseLanguages(eleven).error, ui.MESSAGES.languages);
  assert.equal(ui.parseLanguages(eleven.slice(0, 10)).error, null);
});

test('validateProfileUpdate allows only specialization, languages and modes', () => {
  const result = ui.validateProfileUpdate({ specialization: 'Sports', languages: 'Spanish', offersOnline: false, offersInPerson: true,
    clinicId: 'x', verificationStatus: 'Verified', role: 'Admin' });
  assert.equal(result.ok, true);
  assert.deepEqual(Object.keys(result.payload).sort(), ['languages', 'offersInPerson', 'offersOnline', 'specialization']);
  assert.equal(ui.validateProfileUpdate({ specialization: 'Sports', languages: 'Spanish' }).errors.modes, ui.MESSAGES.modes);
});

test('validateRejectionReason requires 3 to 500 characters', () => {
  assert.equal(ui.validateRejectionReason('').ok, false);
  assert.equal(ui.validateRejectionReason('no').ok, false);
  assert.equal(ui.validateRejectionReason('x'.repeat(501)).ok, false);
  assert.equal(ui.validateRejectionReason('bad\u0001reason').error, ui.MESSAGES.control);
  assert.deepEqual(ui.validateRejectionReason('  Missing licence  '), { ok: true, reason: 'Missing licence' });
});

const application = (overrides = {}) => ({
  applicationId: 'a1', fullName: 'Dana', email: 'd@x.test', specialization: 'Clinical', languages: ['English'],
  offersOnline: true, offersInPerson: true, professionalDescription: null, status: 'Pending',
  submittedAt: '2026-12-16T10:00:00Z', reviewedAt: null, reviewedByName: null, rejectionReason: null, ...overrides,
});

test('pickStatus and pickApplication accept only known shapes', () => {
  assert.equal(ui.pickStatus(null), null);
  assert.equal(ui.pickStatus({ accountState: 'Hacker' }), null);
  const status = ui.pickStatus({ accountState: 'Application', canApply: false, application: application() });
  assert.equal(status.application.status, 'Pending');
  assert.equal(ui.pickApplication({ applicationId: 'a', status: 'Deleted' }), null);
  assert.equal(ui.pickStatus({ AccountState: 'None', CanApply: true }).canApply, true);
});

test('statusView covers pending, approved, rejected with reason, regular and none', () => {
  assert.equal(ui.statusView({ accountState: 'Application', application: application() }).key, 'pending');
  const rejected = ui.statusView({ accountState: 'Application', application: application({ status: 'Rejected', rejectionReason: 'No licence' }) });
  assert.equal(rejected.key, 'rejected');
  assert.match(rejected.body, /No licence/);
  assert.equal(ui.statusView({ accountState: 'DietitianAccount', application: application({ status: 'Approved' }) }).key, 'approved');
  assert.equal(ui.statusView({ accountState: 'RegularAccount' }).key, 'regular');
  assert.equal(ui.statusView({ accountState: 'None', application: null }).key, 'none');
  assert.equal(ui.statusView(null).key, 'unknown');
});

test('applicationRows shows the decision, reviewer (admin only), time and reason', () => {
  const decided = application({ status: 'Rejected', reviewedAt: '2026-12-16T11:00:00Z', reviewedByName: 'Platform Admin', rejectionReason: 'No licence' });
  const admin = Object.fromEntries(ui.applicationRows(decided, { admin: true }));
  const own = Object.fromEntries(ui.applicationRows(decided));
  assert.equal(admin.Decision, 'Rejected');
  assert.equal(admin['Reviewed by'], 'Platform Admin');
  assert.equal(admin.Reason, 'No licence');
  assert.ok(admin.Reviewed);
  assert.equal('Reviewed by' in own, false);
  assert.equal('Decision' in Object.fromEntries(ui.applicationRows(application())), false);
});

test('pickAdminList and pickProfile', () => {
  const list = ui.pickAdminList({ applications: [application(), { bad: true }], pendingCount: 1 });
  assert.equal(list.applications.length, 1);
  assert.equal(list.pendingCount, 1);
  assert.equal(ui.pickAdminList({}), null);
  const independent = ui.pickProfile({ dietitianId: 'd', affiliation: 'Independent', verificationStatus: 'Verified', canEdit: true, languages: ['English'] });
  assert.equal(independent.affiliationLabel, 'Independent dietitian');
  const member = ui.pickProfile({ dietitianId: 'd', affiliation: 'ClinicMember', clinicName: 'Cedar Clinic' });
  assert.equal(member.affiliationLabel, 'Member of Cedar Clinic');
  assert.equal(member.canEdit, false);
});

test('labels for affiliation, directory and modes', () => {
  assert.equal(ui.affiliationLabel(null), 'Independent dietitian');
  assert.equal(ui.affiliationLabel('Cedar'), 'Member of Cedar');
  assert.equal(ui.directoryAffiliation(null), 'Independent');
  assert.equal(ui.directoryAffiliation('Cedar'), 'Clinic: Cedar');
  assert.equal(ui.modesLabel({ offersOnline: true, offersInPerson: true }), 'Online and in person');
  assert.equal(ui.modesLabel({ offersInPerson: true }), 'In person');
  assert.match(ui.approveConfirmText({ fullName: 'Dana' }), /independent dietitian/);
  assert.match(ui.rejectConfirmText({ fullName: 'Dana' }), /No account is created/);
});

test('drafts keep only valid professional details', () => {
  const text = ui.serializeDraft(valid);
  assert.ok(text);
  assert.equal(text.includes('password'), false);
  assert.deepEqual(ui.parseDraft(text).languages, ['English', 'arabic']);
  assert.equal(ui.serializeDraft({ ...valid, specialization: '' }), null);
  assert.equal(ui.parseDraft('{"v":2}'), null);
  assert.equal(ui.parseDraft('not json'), null);
});

test('directory summaries label independent dietitians', () => {
  const browse = require('./dietitianBrowseUi');
  const independent = browse.pickDietitianList({ items: [{ dietitianId: 'd1', fullName: 'A', clinicName: null }] }).items[0];
  const member = browse.pickDietitianList({ items: [{ dietitianId: 'd2', fullName: 'B', clinicName: 'Cedar' }] }).items[0];
  assert.equal(independent.affiliationLabel, 'Independent');
  assert.equal(member.affiliationLabel, 'Clinic: Cedar');
  assert.match(read('app/dietitians/index.js'), /item\.affiliationLabel/);
  assert.match(read('app/dietitians/[dietitianId].js'), /'Independent dietitian'/);
});

test('API client never sends identity, role, status or clinic and does not retry decisions', () => {
  const api = read('api/dietitianApplications.js');
  for (const route of ['/api/account/dietitian-application', '/api/admin/dietitian-applications', '/api/account/dietitian-profile']) {
    assert.ok(api.includes(route), route);
  }
  assert.equal((api.match(/\bretry: false(?=\s*[,}])/g) || []).length, 4);
  assert.doesNotMatch(api, /body: \{[^}]*(role|verificationStatus|clinicId|userId|reviewedBy)/);
  assert.match(api, /body: \{ reason \}/);
});

test('screens: register, status, admin review and professional profile are wired', () => {
  const register = read('app/dietitian-application/register.js');
  assert.match(register, /signUp\(values\)/);
  assert.match(register, /saveApplicationDraft/);
  assert.match(register, /Register as a Dietitian/);
  const status = read('app/dietitian-application/index.js');
  assert.match(status, /getDietitianApplicationStatus/);
  assert.match(status, /clearApplicationDraft/);
  const admin = read('app/admin/dietitian-applications.js');
  assert.match(admin, /Approve & Verify/);
  assert.match(admin, /validateRejectionReason/);
  assert.match(admin, /confirmAction\('Approve & Verify\?'/);
  assert.match(admin, /confirmAction\('Reject application\?'/);
  assert.match(admin, /No applications are waiting for review\./);
  const profile = read('app/dietitian-profile/index.js');
  assert.match(profile, /updateDietitianProfile/);
  assert.match(profile, /profile\.canEdit/);
  assert.match(read('components/SystemAdminHome.js'), /\/admin\/dietitian-applications/);
  assert.match(read('app/sign-up.js'), /\/dietitian-application\/register/);
  const home = read('app/home.js');
  assert.match(home, /getDietitianApplicationStatus/);
  assert.match(home, /router\.replace\('\/dietitian-application'\)/);
  // 2026-12-23: the dietitian Home (with its My profile shortcut) moved to components/DietitianHome.js.
  assert.match(read('components/DietitianHome.js'), /\/dietitian-profile/);
  assert.match(read('app/profile/index.js'), /\/dietitian-profile/);
});

test('draft store is tied to the registered e-mail and holds no secrets', () => {
  const store = read('lib/dietitianApplicationDraftStore.js');
  const code = store.replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/[^\n]*/g, '');
  assert.match(code, /raw\.email !== String\(email\)\.toLowerCase\(\)/);
  assert.doesNotMatch(code, /password|accessToken|refreshToken/i);
});
