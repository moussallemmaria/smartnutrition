const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./clinicAdminUi');

const repoRoot = path.resolve(__dirname, '../..');
const read = (file) => fs.readFileSync(path.join(repoRoot, file), 'utf8');
const ID = '11111111-2222-4333-8444-555555555555';
const ID2 = '66666666-2222-4333-8444-555555555555';

test('FR-071 managed clinics: valid rows kept, malformed rows dropped, empty list is not an error', () => {
  assert.deepEqual(
    ui.pickManagedClinics({ clinics: [{ clinicId: ID, name: ' Clinic A ', address: '' }, { clinicId: 'x', name: 'Bad' }, { clinicId: ID2 }] }),
    [{ clinicId: ID, name: 'Clinic A', address: null }],
  );
  assert.deepEqual(ui.pickManagedClinics({ clinics: [] }), []);
  assert.equal(ui.pickManagedClinics({}), null);
  assert.equal(ui.pickManagedClinics(null), null);
});

test('FR-071 dashboard: only server counts are used; missing or invalid counts reject the payload', () => {
  const raw = {
    clinic: { clinicId: ID, name: 'Clinic A', address: 'Beirut' },
    overview: { dietitianCount: 2, verifiedDietitianCount: 1, upcomingBookedAppointmentCount: 3, asOf: '2026-12-15T08:00:00Z' },
  };
  const dashboard = ui.pickClinicDashboard(raw);
  assert.equal(dashboard.clinic.name, 'Clinic A');
  assert.deepEqual(
    ui.overviewRows(dashboard.overview).map((row) => [row.label, row.value, row.detail]),
    [
      ['Dietitians', '2', '1 verified'],
      ['Upcoming appointments', '3', 'Booked, from now on'],
    ],
  );
  assert.equal(ui.pickClinicDashboard({ ...raw, overview: { ...raw.overview, dietitianCount: -1 } }), null);
  assert.equal(ui.pickClinicDashboard({ ...raw, overview: { dietitianCount: 2 } }), null);
  assert.equal(ui.pickClinicDashboard({ overview: raw.overview }), null);
  assert.equal(ui.overviewRows({ dietitianCount: 0, verifiedDietitianCount: 0, upcomingBookedAppointmentCount: 0 })[0].detail, 'No dietitians linked yet');
});

test('FR-071 hub states: loading, error, no clinic and ready', () => {
  assert.equal(ui.describeHubState({ loading: true }).kind, 'loading');
  assert.equal(ui.describeHubState({ error: { title: 'x' } }).kind, 'error');
  assert.equal(ui.describeHubState({ clinics: null }).kind, 'error');
  const none = ui.describeHubState({ clinics: [] });
  assert.equal(none.kind, 'noClinic');
  assert.match(none.body, /no clinic lists you as its manager/);
  assert.equal(ui.describeHubState({ clinics: [{ clinicId: ID, name: 'A' }] }).kind, 'ready');
});

test('FR-071 clinic choice keeps a remembered clinic only while it is still managed', () => {
  const clinics = [{ clinicId: ID, name: 'A' }, { clinicId: ID2, name: 'B' }];
  assert.equal(ui.chooseClinic(clinics, ID2).clinicId, ID2);
  assert.equal(ui.chooseClinic(clinics, 'gone').clinicId, ID);
  assert.equal(ui.chooseClinic([], ID), null);
});

test('FR-071 form validation mirrors the server rules', () => {
  assert.equal(ui.validateClinicForm({ name: '', address: '' }).errors.name, 'Enter the clinic name.');
  assert.match(ui.validateClinicForm({ name: 'A' }).errors.name, /2 to 160/);
  assert.match(ui.validateClinicForm({ name: 'n'.repeat(161) }).errors.name, /2 to 160/);
  assert.match(ui.validateClinicForm({ name: 'Clinic\nA' }).errors.name, /control characters/);
  assert.match(ui.validateClinicForm({ name: 'Clinic', address: 'a'.repeat(301) }).errors.address, /300/);
  const ok = ui.validateClinicForm({ name: '  Clinic A ', address: '   ' });
  assert.equal(ok.ok, true);
  assert.deepEqual(ok.payload, { name: 'Clinic A', address: null });
  assert.equal(ui.validateClinicForm({ name: 'n'.repeat(160), address: 'a'.repeat(300) }).ok, true);
});

test('FR-071 save is enabled only when something changed', () => {
  const clinic = { clinicId: ID, name: 'Clinic A', address: null };
  assert.equal(ui.formChanged(clinic, { name: 'Clinic A ', address: '  ' }), false);
  assert.equal(ui.formChanged(clinic, { name: 'Clinic B', address: '' }), true);
  assert.equal(ui.formChanged(clinic, { name: 'Clinic A', address: 'Beirut' }), true);
  assert.equal(ui.formChanged(null, { name: 'x' }), false);
});

test('FR-071 clients: names and counts only, with honest empty values', () => {
  const page = ui.pickClinicClients({
    clinicId: ID,
    truncated: false,
    items: [
      { clientId: ID2, name: 'Rana', dietitianNames: ['Dr. Lina'], appointmentCount: 3, upcomingBookedAppointmentCount: 1, nextAppointmentAt: '2026-12-20T10:00:00Z', lastAppointmentAt: '2026-12-01T10:00:00Z', email: 'leak@x.test' },
      { clientId: ID, name: 'Assigned', dietitianNames: [], appointmentCount: 0, upcomingBookedAppointmentCount: 0 },
      { clientId: 'bad', name: 'Bad' },
    ],
  });
  assert.equal(page.items.length, 2);
  assert.equal('email' in page.items[0], false);
  const rana = ui.clientRow(page.items[0]);
  assert.equal(rana.summary, '3 appointments · 1 upcoming');
  assert.equal(rana.dietitians, 'With Dr. Lina');
  assert.match(rana.when, /^Next: /);
  const assigned = ui.clientRow(page.items[1]);
  assert.equal(assigned.summary, '0 appointments');
  assert.equal(assigned.dietitians, null);
  assert.equal(assigned.when, 'No appointments yet');
  assert.equal(ui.pickClinicClients({ clinicId: ID }), null);
});

test('FR-071 dashboard sections: built features open, later requirements are labelled and never navigable', () => {
  const byKey = Object.fromEntries(ui.CLINIC_SECTIONS.map((section) => [section.key, section]));
  assert.deepEqual(
    ui.CLINIC_SECTIONS.map((section) => section.key),
    ['information', 'clients', 'payments', 'dietitians', 'appointments', 'statistics', 'fee'],
  );
  for (const key of ['information', 'clients', 'payments', 'dietitians']) {
    assert.equal(byKey[key].available, true, key);
    assert.ok(byKey[key].route, key);
    assert.equal(ui.plannedLabel(byKey[key]), null);
  }
  assert.equal(byKey.payments.route, '/payments');
  // FR-072 activated the Dietitians tile.
  assert.equal(byKey.dietitians.route, '/clinic/dietitians');
  for (const [key, fr] of [['appointments', 'FR-073'], ['statistics', 'FR-074'], ['fee', 'FR-075']]) {
    assert.equal(byKey[key].available, false, key);
    assert.equal(byKey[key].route, undefined, key);
    assert.equal(ui.plannedLabel(byKey[key]), `Not available yet · planned under ${fr}`);
  }
});

test('FR-071 account kind: user first, then dietitian, then clinic administrator', () => {
  assert.equal(ui.accountKindFrom({ syncOk: true, dietitianOk: true, clinicAdminOk: true }), 'user');
  assert.equal(ui.accountKindFrom({ syncOk: false, dietitianOk: true, clinicAdminOk: true }), 'dietitian');
  assert.equal(ui.accountKindFrom({ syncOk: false, dietitianOk: false, clinicAdminOk: true }), 'clinicAdmin');
  assert.equal(ui.accountKindFrom({}), 'unknown');
});

test('Home routes clinic administrators to the clinic dashboard, after the dietitian check, never to Today', () => {
  const home = read('src/app/home.js');
  const dietitianProbe = home.indexOf('listDietitianClients(session.accessToken');
  const clinicProbe = home.indexOf('listManagedClinics(session.accessToken)');
  assert.ok(dietitianProbe > 0 && clinicProbe > dietitianProbe);
  assert.match(home, /status: 'clinicAdmin', session, clinics: clinicsResult\.clinics/);
  assert.match(home, /if \(state\.status === 'clinicAdmin'\) \{\s*return <ClinicAdminHome /);
  // The clinic branch returns before the Regular User Today summary is built.
  assert.ok(home.indexOf("state.status === 'clinicAdmin'") < home.indexOf('buildTodaySummary(today, assessment)'));
  // Regular User and Dietitian paths are unchanged.
  assert.match(home, /getSync\(session\.accessToken,\s*\{\s*force:\s*true\s*\}\)/);
  assert.match(home, /status: 'dietitian'/);
  assert.match(home, /Open My clients/);
});

test('Profile shows a clinic administrator account view instead of the Regular User error', () => {
  const profile = read('src/app/profile/index.js');
  assert.match(profile, /listManagedClinics\(session\.accessToken\)/);
  assert.match(profile, /status: 'clinicAdmin'/);
  assert.match(profile, /Clinic administrator account/);
  assert.match(profile, /title="Clinic dashboard"/);
  assert.match(profile, /title="Clinic information"/);
  assert.match(profile, /title="Clinic clients"/);
  assert.ok((profile.match(/router\.push\('\/payments'\)/g) || []).length >= 3);
  assert.ok(profile.indexOf('listDietitianClients(session.accessToken') < profile.indexOf('listManagedClinics(session.accessToken)'));
});

test('Clinic dashboard component: server data only, planned sections not pressable, all states handled', () => {
  const hub = read('src/components/ClinicAdminHome.js');
  assert.match(hub, /getClinicDashboard\(session\.accessToken, clinicId\)/);
  assert.match(hub, /hub\.kind === 'noClinic'/);
  assert.match(hub, /ActivityIndicator/);
  assert.match(hub, /state\.error && !dashboard/);
  assert.match(hub, /onPress=\{section\.available \? open : undefined\}/);
  assert.match(hub, /\/sign-in\?expired=1/);
  assert.equal(/getSync|buildTodaySummary|getCurrentMealPlan/.test(hub), false);
  assert.equal(/Math\.random|placeholder/i.test(hub), false);
});

test('Clinic API client never sends a user id and does not retry the edit', () => {
  const api = read('src/api/clinicAdmin.js');
  assert.match(api, /'\/api\/clinic-admin\/clinics'/);
  assert.match(api, /method: 'PUT', body: payload, retry: false/);
  assert.equal(/userId|UserID|managerUserId/i.test(api), false);
  for (const status of ['401', '403', '404', '503']) assert.match(api, new RegExp(`status === ${status}`));
});

test('Clinic screens keep session gates and handle errors and missing clinics', () => {
  for (const file of ['src/app/clinic/edit.js', 'src/app/clinic/clients.js']) {
    const source = read(file);
    assert.match(source, /loadSession/, file);
    assert.match(source, /unauthorized/, file);
    assert.match(source, /\/sign-in\?expired=1/, file);
    assert.match(source, /noClinic/, file);
    assert.match(source, /Try again/, file);
  }
  const edit = read('src/app/clinic/edit.js');
  assert.match(edit, /validateClinicForm\(form\)/);
  assert.match(edit, /disabled=\{busy \|\| !changed\}/);
});

// ---- FR-072 Dietitian Management Within Clinic ----

const DIET = '11111111-2222-4333-8444-555555555555';
const CLINIC = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee';

test('FR-072 roster parsing keeps professional fields only and drops malformed rows', () => {
  const roster = ui.pickDietitianRoster({
    clinicId: CLINIC,
    items: [
      { dietitianId: DIET, name: ' Dr. Lina ', specialization: 'Diabetes', verificationStatus: 'Verified', languages: ['Arabic', 7, 'French'], offersOnline: true, offersInPerson: 'yes', upcomingAppointmentCount: 2, email: 'x@y.z' },
      { dietitianId: 'nope', name: 'Bad' },
      { dietitianId: DIET, name: '' },
    ],
  });
  assert.equal(roster.items.length, 1);
  const lina = roster.items[0];
  assert.equal(lina.name, 'Dr. Lina');
  assert.deepEqual(lina.languages, ['Arabic', 'French']);
  assert.equal(lina.offersInPerson, false);
  assert.equal(lina.upcomingAppointmentCount, 2);
  assert.equal('email' in lina, false);
  assert.equal(ui.pickDietitianRoster({ clinicId: 'x', items: [] }), null);
  assert.equal(ui.pickDietitianRoster({ clinicId: CLINIC }), null);
});

test('FR-072 candidate and change parsing', () => {
  const candidates = ui.pickDietitianCandidates({ clinicId: CLINIC, items: [{ dietitianId: DIET, name: 'Fadi' }], hasMore: true });
  assert.equal(candidates.items[0].upcomingAppointmentCount, 0);
  assert.equal(candidates.hasMore, true);
  const change = ui.pickDietitianChange({ clinicId: CLINIC, dietitianId: DIET, message: 'Dietitian added to your clinic.', items: [] });
  assert.deepEqual(change, { clinicId: CLINIC, items: [], dietitianId: DIET, message: 'Dietitian added to your clinic.' });
  assert.equal(ui.pickDietitianChange({ clinicId: CLINIC, items: [] }), null);
});

test('FR-072 roster rows describe specialization, visit modes, languages, verification and upcoming appointments', () => {
  const base = { dietitianId: DIET, name: 'Dr. Lina', specialization: 'Diabetes', verificationStatus: 'Verified', languages: ['Arabic'], offersOnline: true, offersInPerson: true, upcomingAppointmentCount: 1 };
  const row = ui.dietitianRow(base);
  assert.equal(row.details, 'Diabetes · Online & In person · Arabic');
  assert.equal(row.status, 'Verified');
  assert.equal(row.upcoming, '1 upcoming appointment');
  const bare = ui.dietitianRow({ ...base, specialization: null, languages: [], offersOnline: false, offersInPerson: false, verificationStatus: 'Pending', upcomingAppointmentCount: 0 });
  assert.equal(bare.details, null);
  assert.equal(bare.status, 'Verification: Pending');
  assert.equal(bare.upcoming, 'No upcoming appointments');
});

test('FR-072 removal confirmation: blocked with upcoming appointments, otherwise explains what is kept', () => {
  const blocked = ui.describeRemoval({ name: 'Dr. Lina', upcomingAppointmentCount: 3 });
  assert.equal(blocked.blocked, true);
  assert.match(blocked.title, /3 upcoming appointments/);
  assert.match(blocked.body, /not moved or cancelled/);
  const allowed = ui.describeRemoval({ name: 'Dr. Lina', upcomingAppointmentCount: 0 });
  assert.equal(allowed.blocked, false);
  assert.equal(allowed.title, 'Remove Dr. Lina from your clinic?');
  assert.match(allowed.body, /account, past appointments, payments and clients are kept/);
  assert.equal(ui.describeRemoval(null), null);
});

test('FR-072 search validation', () => {
  assert.deepEqual(ui.validateDietitianSearch('  '), { ok: true, query: '' });
  assert.deepEqual(ui.validateDietitianSearch(' Li '), { ok: true, query: 'Li' });
  assert.equal(ui.validateDietitianSearch('L').ok, false);
  assert.equal(ui.validateDietitianSearch('x'.repeat(81)).error, ui.CLINIC_ADMIN_MESSAGES.searchLength);
});

test('FR-072 API client: server-side endpoints, no user id, changes are never retried', () => {
  const api = read('src/api/clinicAdmin.js');
  assert.match(api, /\$\{clinicPath\(clinicId\)\}\/dietitians/);
  assert.match(api, /\/candidates\$\{suffix\}/);
  assert.match(api, /method: 'POST', body: \{ dietitianId \}, retry: false/);
  assert.match(api, /method: 'DELETE', retry: false/);
  assert.match(api, /status === 409/);
  assert.equal(/userId|managerUserId/i.test(api), false);
});

test('FR-072 dietitians screen: session gate, states, confirmation before removal, add from candidates', () => {
  const screen = read('src/app/clinic/dietitians.js');
  for (const pattern of [/loadSession/, /unauthorized/, /\/sign-in\?expired=1/, /noClinic/, /Try again/, /ActivityIndicator/, /noDietitians/, /noCandidates/]) {
    assert.match(screen, pattern);
  }
  // Removal only from the confirmation panel, and never when blocked.
  assert.match(screen, /removal\.blocked \? null : \(/);
  assert.equal((screen.match(/onPress=\{\(\) => remove\(item\)\}/g) || []).length, 1);
  assert.match(screen, /describeRemoval\(confirming\)/);
  assert.match(screen, /addClinicDietitian\(token, clinicId, candidate\.dietitianId\)/);
  assert.match(screen, /disabled=\{Boolean\(busyId\)\}/);
  assert.equal(/Math\.random|placeholder/i.test(screen), false);
  const profile = read('src/app/profile/index.js');
  assert.match(profile, /title="Clinic dietitians"/);
});
