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
      { clientId: ID, name: 'Assigned', dietitianNames: ['Dr. Omar'], appointmentCount: 0, upcomingBookedAppointmentCount: 0, hasCurrentAssignment: true, assignedDietitianNames: ['Dr. Omar'] },
      { clientId: 'bad', name: 'Bad' },
    ],
  });
  assert.equal(page.items.length, 2);
  assert.equal('email' in page.items[0], false);
  const rana = ui.clientRow(page.items[0]);
  assert.equal(rana.summary, '3 appointments · 1 upcoming');
  assert.equal(rana.dietitians, 'With Dr. Lina');
  assert.match(rana.when, /^Next: /);
  assert.equal(rana.relationship, null);
  // FR-073: a current assignment is shown as a current relationship, separate from clinic appointment history.
  const assigned = ui.clientRow(page.items[1]);
  assert.equal(assigned.summary, '0 appointments');
  assert.equal(assigned.dietitians, 'With Dr. Omar');
  assert.equal(assigned.relationship, 'Current client of Dr. Omar');
  assert.equal(assigned.when, 'No clinic appointments yet');
  assert.equal(ui.pickClinicClients({ clinicId: ID }), null);
});

test('FR-071 dashboard sections: built features open, later requirements are labelled and never navigable', () => {
  const byKey = Object.fromEntries(ui.CLINIC_SECTIONS.map((section) => [section.key, section]));
  assert.deepEqual(
    ui.CLINIC_SECTIONS.map((section) => section.key),
    ['information', 'clients', 'payments', 'dietitians', 'appointments', 'statistics', 'fee'],
  );
  for (const key of ['information', 'clients', 'payments', 'dietitians', 'appointments', 'statistics', 'fee']) {
    assert.equal(byKey[key].available, true, key);
    assert.ok(byKey[key].route, key);
    assert.equal(ui.plannedLabel(byKey[key]), null);
  }
  assert.equal(byKey.payments.route, '/payments');
  // FR-072 activated the Dietitians tile; FR-073 the Appointments & availability tile.
  assert.equal(byKey.dietitians.route, '/clinic/dietitians');
  assert.equal(byKey.appointments.route, '/clinic/appointments');
  // FR-074 activated the Statistics & finances tile.
  assert.equal(byKey.statistics.route, '/clinic/statistics');
  // FR-075 activated the Platform fee tile; no tile is left as planned.
  assert.equal(byKey.fee.route, '/clinic/fees');
  assert.equal(ui.CLINIC_SECTIONS.filter((section) => !section.available).length, 0);
  assert.equal(ui.plannedLabel({ available: false, fr: 'FR-0XX' }), 'Not available yet · planned under FR-0XX');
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
  // 2026-12-23: the dietitian Home moved to components/DietitianHome.js, and My clients,
  // My appointments, My availability and Profile became dietitian bottom-bar tabs (lib/bottomNav.js).
  assert.match(home, /return <DietitianHome /);
});

test('Profile shows a clinic administrator account view instead of the Regular User error', () => {
  const profile = read('src/app/profile/index.js');
  assert.match(profile, /listManagedClinics\(session\.accessToken\)/);
  assert.match(profile, /status: 'clinicAdmin'/);
  assert.match(profile, /Clinic administrator account/);
  // Clinic tools sheet: exactly these four entries, in this order.
  const sheet = profile.slice(profile.indexOf("visible={sheet === 'clinicTools'}"), profile.indexOf('</BottomSheet>', profile.indexOf("visible={sheet === 'clinicTools'}")));
  assert.deepEqual([...sheet.matchAll(/\btitle="([^"]+)"/g)].map((m) => m[1]).slice(1), [
    'Clinic information',
    'Clinic availability',
    'Clinic statistics',
    'Payments',
  ]);
  assert.match(sheet, /withClinic\('\/clinic\/edit'\)/);
  assert.match(sheet, /withClinic\('\/clinic\/availability'\)/);
  assert.match(sheet, /router\.push\('\/payments'\)/);
  // The dashboard, clients, dietitians and appointments are reached from Home and the bottom navigation instead.
  const home = read('src/components/ClinicAdminHome.js');
  assert.match(home, /const QUICK_KEYS = \['dietitians', 'clients', 'appointments', 'statistics'\]/);
  const nav = read('src/lib/bottomNav.js');
  assert.match(nav, /key: 'clinicAppointments'[^\n]*href: '\/clinic\/appointments'/);
  assert.match(nav, /key: 'clinicDietitians', href: '\/clinic\/dietitians'/);
  // Profile keeps Sign out; the drawer pins Profile and Sign out at the bottom.
  assert.match(profile, /if \(state\.status === 'clinicAdmin'\)[\s\S]*?right=\{signOutButton\}/);
  assert.match(home, /key: 'profile', label: 'Profile'[^\n]*href: '\/profile'/);
  assert.match(home, /key: 'signout'[\s\S]*?await signOutSession\(\);\s+router\.replace\('\/welcome'\)/);
  assert.equal((home.match(/footer=\{MENU_FOOTER\}/g) || []).length, 2);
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
  assert.match(allowed.body, /account and history are kept/);
  // FR-073: their appointments booked with the clinic stay with the clinic.
  assert.match(allowed.body, /stay in its appointments, clients and payments, marked as a former dietitian/);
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
  // Opened from the Home quick actions and the Dietitians tab (no longer from the Profile's Clinic tools).
  assert.match(read('src/components/ClinicAdminHome.js'), /QUICK_KEYS = \[[^\]]*'dietitians'/);
  assert.match(read('src/lib/bottomNav.js'), /key: 'clinicDietitians', href: '\/clinic\/dietitians'/);
});

// ---- FR-073 Clinic Appointments and Availability ----

const ID3 = '77777777-2222-4333-8444-555555555555';

test('FR-073 appointments: pick rows, keep only safe fields, mark former dietitians', () => {
  const page = ui.pickClinicAppointments({
    clinicId: ID,
    scope: 'upcoming',
    nextCursor: '50',
    items: [
      { appointmentId: ID2, startsAt: '2026-12-20T10:00:00Z', endsAt: '2026-12-20T11:00:00Z', mode: 'InPerson', status: 'Booked', isPast: false, clientName: 'Rana', dietitianId: ID3, dietitianName: 'Dr. Lina', dietitianInClinic: false, email: 'leak@x.test', consultationPriceSnapshot: 55 },
      { appointmentId: 'bad', startsAt: '2026-12-20T10:00:00Z', endsAt: '2026-12-20T11:00:00Z', dietitianId: ID3 },
      { appointmentId: ID3, startsAt: 'not a date', endsAt: '2026-12-20T11:00:00Z', dietitianId: ID3 },
    ],
    dietitians: [{ dietitianId: ID3, name: 'Dr. Lina', inClinic: false }, { dietitianId: 'bad', name: 'X' }],
  });
  assert.equal(page.items.length, 1);
  assert.equal(page.nextCursor, '50');
  const item = page.items[0];
  for (const leaked of ['email', 'consultationPriceSnapshot']) assert.equal(leaked in item, false, leaked);
  const row = ui.appointmentRow(item);
  assert.equal(row.client, 'Rana');
  assert.equal(row.dietitian, 'With Dr. Lina (former dietitian)');
  assert.equal(row.former, true);
  assert.equal(row.mode, 'In person');
  assert.equal(row.status, 'Booked');
  assert.match(row.title, /–/);
  assert.deepEqual(
    ui.dietitianFilterOptions(page.dietitians).map((option) => option.label),
    ['All dietitians', 'Dr. Lina (former)'],
  );
  assert.equal(ui.pickClinicAppointments({ clinicId: ID, scope: 'later', items: [] }), null);
  assert.equal(ui.pickClinicAppointments({ clinicId: ID, scope: 'past', items: [], nextCursor: 'abc' }).nextCursor, null);
  assert.equal(ui.appointmentRow({ ...item, status: 'PendingDeposit', dietitianInClinic: true }).status, 'Awaiting deposit');
  assert.equal(ui.appointmentRow({ ...item, dietitianInClinic: true }).dietitian, 'With Dr. Lina');
});

test('FR-073 appointments: pages merge without repeats and empty states name the scope', () => {
  const first = { items: [{ appointmentId: ID }, { appointmentId: ID2 }], nextCursor: '50' };
  const second = { items: [{ appointmentId: ID2 }, { appointmentId: ID3 }], nextCursor: null };
  const merged = ui.mergeAppointmentPages(first, second);
  assert.deepEqual(merged.items.map((item) => item.appointmentId), [ID, ID2, ID3]);
  assert.equal(merged.nextCursor, null);
  assert.equal(ui.mergeAppointmentPages(null, second), second);
  assert.equal(ui.emptyAppointmentsMessage('upcoming'), ui.CLINIC_ADMIN_MESSAGES.noUpcomingAppointments);
  assert.equal(ui.emptyAppointmentsMessage('past'), ui.CLINIC_ADMIN_MESSAGES.noPastAppointments);
  assert.equal(ui.CLINIC_ADMIN_MESSAGES.unresolvedNotice, 'Appointments booked before clinic records began are not shown here.');
  assert.equal(/\d/.test(ui.CLINIC_ADMIN_MESSAGES.unresolvedNotice), false);
});

test('FR-073 availability: windows, edit and removal flags, expected values exactly as loaded', () => {
  const page = ui.pickClinicAvailability({
    clinicId: ID,
    truncated: false,
    dietitians: [{ dietitianId: ID3, name: 'Dr. Lina', offersOnline: true, offersInPerson: false }],
    items: [
      { availabilityId: ID2, dietitianId: ID3, dietitianName: 'Dr. Lina', startsAt: '2026-12-20T10:00:00.000Z', endsAt: '2026-12-20T12:00:00Z', mode: 'Online', status: 'Open', hasBlockingAppointment: true, canEdit: false, canRemove: false },
      { availabilityId: 'bad', dietitianId: ID3, startsAt: '2026-12-20T10:00:00Z', endsAt: '2026-12-20T12:00:00Z' },
    ],
  });
  assert.equal(page.items.length, 1);
  const row = ui.availabilityRow(page.items[0]);
  assert.equal(row.canEdit, false);
  assert.equal(row.canRemove, false);
  assert.match(row.note, /cannot be changed or removed/);
  assert.deepEqual(ui.expectedFromWindow(page.items[0]), {
    startsAt: '2026-12-20T10:00:00.000Z',
    endsAt: '2026-12-20T12:00:00Z',
    mode: 'Online',
    status: 'Open',
  });
  assert.deepEqual(ui.modesForDietitian(page.dietitians[0]).map((option) => option.value), ['Online']);
  assert.deepEqual(ui.modesForDietitian({ offersOnline: true, offersInPerson: true }).map((option) => option.value), ['Online', 'InPerson', 'Either']);
  assert.deepEqual(ui.modesForDietitian({ offersOnline: false, offersInPerson: false }), []);
  assert.equal(ui.pickClinicAvailability({ clinicId: ID, items: [] }), null);
  assert.equal(ui.pickAvailabilityChange({ message: 'Availability added.', window: page.items[0] }).message, 'Availability added.');
  assert.equal(ui.pickAvailabilityChange({ window: null }), null);
});

test('FR-073 API client: read-only appointments, availability changes never retried, no actor in requests', () => {
  const api = read('src/api/clinicAdmin.js');
  assert.match(api, /\/appointments\?\$\{query\.join\('&'\)\}/);
  assert.equal(/listClinicAppointments[\s\S]*?method:/.test(api.slice(api.indexOf('listClinicAppointments'), api.indexOf('const availabilityPath'))), false);
  assert.match(api, /method: 'POST',\s+body: \{ expected \},\s+retry: false/);
  assert.match(api, /method: 'PUT',\s+body: payload,\s+retry: false/);
  assert.match(api, /availabilityPath\(clinicId\), \{ token, method: 'POST', body: payload, retry: false \}/);
  const code = api.replace(/\/\/.*$/gm, '').replace(/\/\*\*[\s\S]*?\*\//g, '');
  assert.equal(/actor|userId|managerUserId/i.test(code), false);
  assert.equal(/URLSearchParams/.test(code), false);
});

test('FR-073 screens: read-only appointments, notice, filters, states, and availability with confirmation', () => {
  const appointments = read('src/app/clinic/appointments.js');
  for (const pattern of [/loadSession/, /unauthorized/, /\/sign-in\?expired=1/, /noClinic/, /Try again/, /ActivityIndicator/, /unresolvedNotice/, /dietitianFilterOptions/, /emptyAppointmentsMessage/, /Show more/, /nextCursor/]) {
    assert.match(appointments, pattern);
  }
  // Read-only: no cancel, reschedule, price, deposit or contact details.
  assert.equal(/cancel|reschedul|price|deposit|email|phone/i.test(appointments.replace(/\/\/.*$/gm, '').replace(/contact details, prices and payments are not\s+shown, and appointments cannot be changed here/, '')), false);

  const availability = read('src/app/clinic/availability.js');
  for (const pattern of [/loadSession/, /unauthorized/, /noClinic/, /Try again/, /Remove this availability\?/, /expectedFromWindow\(item\)/, /canEdit/]) {
    assert.match(availability, pattern);
  }
  assert.equal((availability.match(/onPress=\{\(\) => remove\(item\)\}/g) || []).length, 1);

  const editor = read('src/app/clinic/availability-edit.js');
  assert.match(editor, /expected: expectedFromWindow\(loaded\)/);
  assert.match(editor, /validateAvailabilityWindow/);
  assert.match(editor, /modesForDietitian/);

  const profile = read('src/app/profile/index.js');
  // Appointments open from the Appointments tab and the Home quick actions; availability stays in Clinic tools.
  assert.match(read('src/lib/bottomNav.js'), /key: 'clinicAppointments'[^\n]*href: '\/clinic\/appointments'/);
  assert.match(read('src/components/ClinicAdminHome.js'), /QUICK_KEYS = \[[^\]]*'appointments'/);
  assert.match(profile, /title="Clinic availability"/);
  assert.match(read('src/app/clinic/clients.js'), /unresolvedNotice/);
  assert.match(read('src/app/payments/index.js'), /role === 'ClinicAdmin' \? <Text style=\{styles\.lead\}>\{CLINIC_ADMIN_MESSAGES\.unresolvedNotice\}/);
});

// ---- FR-074 Clinic Statistics and Financial Information ----

const counts = (overrides = {}) => ({
  total: 13, pendingDeposit: 1, upcomingBooked: 5, pastBooked: 2, completed: 1, cancelled: 3, rescheduled: 1, other: 0, ...overrides,
});
const money = (amount, n) => ({ amount, count: n });
const LABELS = {
  pastBooked: 'Past Booked — completion not confirmed',
  bookedConsultationValue: 'Booked Consultation Value — Not Amount Collected',
  dateBasis: 'Financial totals relate to appointments scheduled in the selected period, not necessarily payments received during that period.',
  testPayments: 'TEST PAYMENTS — NO MONEY MOVED',
  formerDietitian: 'Former',
};
const currencyRaw = (currency, expected, extra = {}) => ({
  currency,
  isExpectedCurrency: expected,
  bookedConsultationValue: money(300, 5),
  receivedDeposits: money(120, 4),
  refundedDeposits: money(30, 1),
  beingReturned: money(30, 1),
  notReceived: { reversed: 1, failed: 1, pending: 1, other: 0 },
  testPaymentCount: 8,
  ...extra,
});
const statisticsRaw = (overrides = {}) => ({
  clinicId: ID,
  clinicName: 'Clinic A',
  period: { kind: 'month', month: '2026-12', from: '2026-12-01', to: '2026-12-31', startsFromUtc: '2026-11-30T22:00:00Z', startsBeforeUtc: '2026-12-31T22:00:00Z', timeZone: 'Asia/Beirut' },
  asOf: '2026-12-13T10:00:00Z',
  labels: LABELS,
  appointments: counts(),
  distinctClientCount: 3,
  dietitians: [
    { dietitianId: ID2, name: 'Alice Current', isFormer: false, appointments: counts({ total: 11 }), distinctClientCount: 3 },
    { dietitianId: '77777777-2222-4333-8444-555555555555', name: 'Bea Current', isFormer: false, appointments: counts({ total: 0, pendingDeposit: 0, upcomingBooked: 0, pastBooked: 0, completed: 0, cancelled: 0, rescheduled: 0 }), distinctClientCount: 0 },
    { dietitianId: '88888888-2222-4333-8444-555555555555', name: 'Dana Former', isFormer: true, appointments: counts({ total: 2 }), distinctClientCount: 2 },
  ],
  currencies: [currencyRaw('USD', true), currencyRaw('LBP', true, { receivedDeposits: money(2250000, 1) }), currencyRaw('EUR', false)],
  unexpectedCurrencies: ['EUR'],
  includesTestPayments: true,
  ...overrides,
});

test('FR-074 statistics payload: complete payloads only; server figures kept exactly', () => {
  const stats = ui.pickClinicStatistics(statisticsRaw());
  assert.equal(stats.clinicId, ID);
  assert.deepEqual(stats.period, { kind: 'month', month: '2026-12', from: '2026-12-01', to: '2026-12-31', timeZone: 'Asia/Beirut' });
  assert.deepEqual(stats.appointments, counts());
  assert.equal(stats.distinctClientCount, 3);
  assert.deepEqual(stats.dietitians.map((item) => [item.name, item.isFormer, item.appointments.total, item.distinctClientCount]), [
    ['Alice Current', false, 11, 3],
    ['Bea Current', false, 0, 0],
    ['Dana Former', true, 2, 2],
  ]);
  assert.deepEqual(stats.currencies.map((item) => [item.currency, item.isExpectedCurrency, item.receivedDeposits.amount]), [
    ['USD', true, 120],
    ['LBP', true, 2250000],
    ['EUR', false, 120],
  ]);
  assert.deepEqual(stats.unexpectedCurrencies, ['EUR']);
  assert.equal(stats.includesTestPayments, true);
  assert.equal(stats.labels.testPayments, 'TEST PAYMENTS — NO MONEY MOVED');
  // A missing count, amount, label or the wrong calendar rejects the whole payload: nothing is guessed.
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ appointments: counts({ pastBooked: undefined }) })), null);
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ distinctClientCount: -1 })), null);
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ labels: { ...LABELS, testPayments: '' } })), null);
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ currencies: [currencyRaw('USD', true, { receivedDeposits: { count: 1 } })] })), null);
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ currencies: [currencyRaw('USD', true, { notReceived: { reversed: 1 } })] })), null);
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ period: { kind: 'month', month: '2026-12', from: '2026-12-01', to: '2026-12-31', timeZone: 'UTC' } })), null);
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ clinicId: 'x' })), null);
  // All time has no days.
  const all = ui.pickClinicStatistics(statisticsRaw({ period: { kind: 'all', timeZone: 'Asia/Beirut' } }));
  assert.deepEqual(all.period, { kind: 'all', month: null, from: null, to: null, timeZone: 'Asia/Beirut' });
  // The test notice follows the server, not an assumption.
  assert.equal(ui.pickClinicStatistics(statisticsRaw({ includesTestPayments: false })).includesTestPayments, false);
});

test('FR-074 period selection: query, months and custom range checks', () => {
  assert.equal(ui.statisticsQuery({ kind: 'month', month: null }), 'period=month');
  assert.equal(ui.statisticsQuery({ kind: 'month', month: '2026-11' }), 'period=month&month=2026-11');
  assert.equal(ui.statisticsQuery({ kind: 'range', from: '2026-12-01', to: '2026-12-09' }), 'period=range&from=2026-12-01&to=2026-12-09');
  assert.equal(ui.statisticsQuery({ kind: 'all' }), 'period=all');
  assert.equal(ui.statisticsQuery(undefined), 'period=month');
  assert.equal(ui.shiftMonth('2026-12', -1), '2026-11');
  assert.equal(ui.shiftMonth('2026-01', -1), '2025-12');
  assert.equal(ui.shiftMonth('2026-12', 1), '2027-01');
  assert.equal(ui.shiftMonth('2000-01', -1), null);
  assert.equal(ui.shiftMonth('2026-13', -1), null);
  assert.equal(ui.monthTitle('2026-11'), 'November 2026');
  assert.deepEqual(ui.validateStatisticsRange({ from: ' 2026-12-01 ', to: '2026-12-09' }), { ok: true, from: '2026-12-01', to: '2026-12-09' });
  assert.equal(ui.validateStatisticsRange({ from: '2026-12-01', to: '2026-12-01' }).ok, true);
  for (const [from, to] of [
    ['2026-12-10', '2026-12-09'],
    ['2026-02-30', '2026-03-01'],
    ['2026-12-1', '2026-12-09'],
    ['1999-12-31', '2026-12-09'],
    ['2026-12-01', '2101-01-01'],
    ['', '2026-12-09'],
  ]) {
    const result = ui.validateStatisticsRange({ from, to });
    assert.equal(result.ok, false, `${from}..${to}`);
    assert.equal(result.error, ui.CLINIC_ADMIN_MESSAGES.statisticsRangeInvalid);
  }
  assert.deepEqual(ui.statisticsPeriodTitle({ kind: 'month', month: '2026-12', timeZone: 'Asia/Beirut' }), {
    title: 'December 2026',
    detail: 'By appointment start time · calendar days in Beirut (Asia/Beirut)',
  });
  assert.equal(ui.statisticsPeriodTitle({ kind: 'range', from: '2026-12-01', to: '2026-12-09', timeZone: 'Asia/Beirut' }).title, '1 Dec 2026 – 9 Dec 2026');
  assert.equal(ui.statisticsPeriodTitle({ kind: 'range', from: '2026-12-10', to: '2026-12-10', timeZone: 'Asia/Beirut' }).title, '10 Dec 2026');
  assert.equal(ui.statisticsPeriodTitle({ kind: 'all', timeZone: 'Asia/Beirut' }).title, 'All time');
});

test('FR-074 appointment and dietitian rows: approved Past Booked wording, Former marked, zero rows kept', () => {
  const stats = ui.pickClinicStatistics(statisticsRaw());
  const rows = ui.appointmentStatusRows(stats.appointments, stats.labels);
  assert.deepEqual(rows.map((row) => [row.label, row.value]), [
    ['Upcoming Booked', '5'],
    ['Past Booked — completion not confirmed', '2'],
    ['Completed', '1'],
    ['Awaiting deposit', '1'],
    ['Cancelled', '3'],
    ['Rescheduled (original replaced)', '1'],
  ]);
  assert.equal(ui.appointmentStatusRows(counts({ other: 2 }), stats.labels).at(-1).label, 'Other status');
  const [alice, bea, dana] = stats.dietitians.map((item) => ui.dietitianStatisticsRow(item, stats.labels));
  assert.equal(alice.tag, null);
  assert.equal(alice.summary, '11 appointments · 3 clients');
  assert.equal(bea.summary, '0 appointments · 0 clients');
  assert.equal(bea.breakdown, 'No appointments in this period');
  assert.equal(dana.tag, 'Former');
  assert.equal(dana.former, true);
});

test('FR-074 currency cards: no conversion, consultation value never shown as collected, exclusions are counts only', () => {
  const stats = ui.pickClinicStatistics(statisticsRaw());
  const [usd, lbp, eur] = stats.currencies.map((item) => ui.currencyCard(item, stats.labels));
  assert.equal(usd.title, 'USD');
  assert.equal(usd.consultation.label, 'Booked Consultation Value — Not Amount Collected');
  assert.match(usd.consultation.value, /^300\.00 USD$/);
  assert.match(usd.consultation.detail, /not money received/);
  assert.deepEqual(usd.rows.map((row) => row.label), ['Received deposits', 'Refunded deposits', 'Being returned (refund pending)']);
  assert.match(usd.rows[0].value, /^120\.00 USD$/);
  // Reversed, Failed and Pending are counts with no amount.
  assert.deepEqual(usd.notReceived.map((row) => [row.label, row.value]), [['Reversed', '1'], ['Failed', '1'], ['Pending', '1']]);
  assert.ok(usd.notReceived.every((row) => !/USD|LBP|EUR|\./.test(row.value)));
  assert.equal(usd.unexpected, false);
  // LBP stays in LBP; EUR is shown separately and marked, never converted.
  assert.match(lbp.rows[0].value, /2,?250,?000\.00 LBP/);
  assert.equal(eur.unexpected, true);
  assert.equal(eur.unexpectedNote, ui.CLINIC_ADMIN_MESSAGES.statisticsUnexpectedCurrency);
  assert.match(eur.rows[0].value, /EUR$/);
  assert.equal(usd.tests, '8 test payments included');
  assert.deepEqual(ui.EXPECTED_CURRENCIES, ['USD', 'LBP']);
});

test('FR-074 screen state: loading, error, empty, ready, and never another clinic', () => {
  const stats = ui.pickClinicStatistics(statisticsRaw());
  assert.equal(ui.describeStatisticsState({ loading: true, statistics: null }).kind, 'loading');
  assert.equal(ui.describeStatisticsState({ loading: false, error: { title: 'x' }, statistics: null }).kind, 'error');
  assert.deepEqual(ui.describeStatisticsState({ loading: false, statistics: stats, clinicId: ID }), { kind: 'ready', empty: false });
  const other = ui.describeStatisticsState({ loading: false, statistics: stats, clinicId: ID2 });
  assert.equal(other.kind, 'error');
  assert.equal(other.message.title, ui.CLINIC_ADMIN_MESSAGES.statisticsMismatch);
  const empty = ui.pickClinicStatistics(statisticsRaw({ appointments: counts({ total: 0, pendingDeposit: 0, upcomingBooked: 0, pastBooked: 0, completed: 0, cancelled: 0, rescheduled: 0 }), distinctClientCount: 0, currencies: [], unexpectedCurrencies: [], includesTestPayments: false }));
  assert.deepEqual(ui.describeStatisticsState({ loading: false, statistics: empty, clinicId: ID }), { kind: 'ready', empty: true });
});

test('FR-074 statistics screen: server figures only, approved notices, payments link, all states', () => {
  const screen = read('src/app/clinic/statistics.js');
  assert.match(screen, /getClinicStatistics\(session\.accessToken, id, selection\)/);
  assert.match(screen, /describeStatisticsState\(\{ loading, error, statistics, clinicId \}\)/);
  // The test notice and the date-basis note are the server's labels, shown only when the server says so.
  assert.match(screen, /ready\.includesTestPayments \? \(/);
  assert.match(screen, /\{ready\.labels\.testPayments\}/);
  assert.match(screen, /\{ready\.labels\.dateBasis\}/);
  assert.match(screen, /router\.push\('\/payments'\)/);
  assert.match(screen, /ActivityIndicator/);
  assert.match(screen, /title="Try again"/);
  assert.match(screen, /CLINIC_ADMIN_MESSAGES\.statisticsEmpty/);
  assert.match(screen, /\/sign-in\?expired=1/);
  // Figures are cleared before each load and a late response is dropped.
  assert.match(screen, /setState\(\{ loading: true, statistics: null, error: null, noClinic: false \}\)/);
  assert.match(screen, /if \(run !== generation\.current\) return;/);
  // No arithmetic on amounts or counts, no export, no conversion.
  assert.equal(/\.reduce\(|\.amount\s*[-+*/]|toFixed|exchange|convert|csv|pdf/i.test(screen.replace(/never adds, converts or recomputes/, '')), false);
  const profile = read('src/app/profile/index.js');
  assert.match(profile, /title="Clinic statistics"/);
  assert.match(profile, /withClinic\('\/clinic\/statistics'\)/);
});

test('FR-074 API client: one clinic per request, response for another clinic refused, no user id sent', () => {
  const api = read('src/api/clinicAdmin.js');
  assert.match(api, /\$\{clinicPath\(clinicId\)\}\/statistics\?\$\{statisticsQuery\(selection\)\}/);
  assert.match(api, /statistics\.clinicId !== clinicId/);
  assert.match(api, /mismatch: true/);
  assert.equal(/userId|UserID|method: 'POST'.*statistics/i.test(api.slice(api.indexOf('FR-074'))), false);
});
