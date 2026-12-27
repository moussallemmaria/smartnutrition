const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  CLINIC_MESSAGES,
  MANAGER_STATUSES,
  adminClinicsQuery,
  clinicPageLabel,
  clinicRows,
  clinicTone,
  createClinicSubmitter,
  describeCreateResult,
  emptyClinicMessage,
  pickClinicList,
  validateClinicForm,
} = require('./adminClinicsUi.js');

const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');

// Shapes as Controllers/AdminClinicsController.cs serializes them (camelCase).
const ADMIN = 'a0000000-0000-4000-8000-000000000001';
const listBody = (overrides = {}) => ({
  items: [
    { clinicId: 'c0000000-0000-4000-8000-000000000001', name: 'Beirut Wellness', managerStatus: 'Assigned', manager: { userId: 'b0000000-0000-4000-8000-000000000001', displayName: 'Rima Manager', email: 'rima@example.invalid' } },
    { clinicId: 'c0000000-0000-4000-8000-000000000002', name: 'New Clinic', managerStatus: 'Unassigned', manager: null },
  ],
  page: 1,
  pageSize: 25,
  totalCount: 2,
  totalPages: 1,
  ...overrides,
});
const created = { status: 201, body: { clinicId: 'c0000000-0000-4000-8000-000000000009', name: 'Saida Hub', address: 'Main Road', billingStartMonth: '2027-01-01', manager: null, managerStatus: 'Unassigned' }, networkError: null };
const problem = (status, title, errors) => ({ status, body: { status, title, ...(errors ? { errors } : {}) }, networkError: null });

function harness(response = created) {
  const calls = { submit: [], refresh: 0, busy: [] };
  const submitter = createClinicSubmitter({
    submit: async (body) => {
      calls.submit.push(body);
      return typeof response === 'function' ? response() : response;
    },
    refresh: async () => {
      calls.refresh += 1;
    },
    onBusyChange: (value) => calls.busy.push(value),
  });
  return { submitter, calls };
}

// Directory.
test('the directory keeps only clinic id, name, manager status and an assigned manager', () => {
  const body = listBody();
  Object.assign(body.items[0], { address: 'Hamra Street', billingStartMonth: '2026-12-01', managerUserId: 'x', fees: [1] });
  Object.assign(body.items[0].manager, { role: 'ClinicAdmin', phone: '+961' });
  const list = pickClinicList(body);
  assert.deepEqual(Object.keys(list.items[0]), ['clinicId', 'name', 'managerStatus', 'manager']);
  // userId is a key for Part 8D2 only (never in the displayed rows).
  assert.deepEqual(list.items[0].manager, { userId: 'b0000000-0000-4000-8000-000000000001', displayName: 'Rima Manager', email: 'rima@example.invalid' });
  assert.ok(!JSON.stringify(clinicRows(list.items[0])).includes('b0000000'));
  assert.ok(!JSON.stringify(list).includes('Hamra'));
  assert.ok(!JSON.stringify(list).includes('ClinicAdmin'));
  assert.deepEqual(clinicRows(list.items[0]), [['Manager', 'Rima Manager'], ['Manager e-mail', 'rima@example.invalid']]);
  assert.equal(clinicTone(list.items[0]), 'success');
});

// Unassigned.
test('an Unassigned clinic shows "Unassigned" and never a manager, even if one is sent', () => {
  const list = pickClinicList(listBody({
    items: [
      { clinicId: 'c1', name: 'New Clinic', managerStatus: 'Unassigned', manager: null },
      // The placeholder administrator must never appear as a manager, whatever the payload says.
      { clinicId: 'c2', name: 'Placeholder Clinic', managerStatus: 'Unassigned', manager: { userId: ADMIN, displayName: 'Admin Person', email: 'admin@example.invalid' } },
      { clinicId: 'c3', name: 'Odd Clinic', managerStatus: 'Bogus', manager: { userId: ADMIN, displayName: 'Admin Person' } },
      { clinicId: 'c4', name: 'No Manager', managerStatus: 'Assigned', manager: null },
    ],
  }));
  for (const clinic of list.items) {
    assert.equal(clinic.managerStatus, MANAGER_STATUSES.unassigned, clinic.name);
    assert.equal(clinic.manager, null, clinic.name);
    assert.deepEqual(clinicRows(clinic), [['Manager', 'Unassigned']]);
    assert.equal(clinicTone(clinic), 'pending');
  }
  assert.ok(!JSON.stringify(list).includes('Admin Person'));
});

test('items without an id are dropped and bad payloads are refused', () => {
  const list = pickClinicList(listBody({ items: [{ name: 'No id' }, { clinicId: 'c1', name: '  ' }] }));
  assert.deepEqual(list.items.map((clinic) => clinic.name), ['Unnamed clinic']);
  assert.equal(pickClinicList({ items: 'x' }), null);
  assert.equal(pickClinicList(null), null);
});

// Search.
test('search sends only a valid clinic-name search and a safe page', () => {
  assert.equal(adminClinicsQuery(), '?page=1&pageSize=25');
  assert.equal(adminClinicsQuery({ search: '  Cedar & Co ', page: 2 }), '?search=Cedar%20%26%20Co&page=2&pageSize=25');
  assert.equal(adminClinicsQuery({ search: 'x'.repeat(101) }), '?page=1&pageSize=25');
  assert.equal(adminClinicsQuery({ search: 'a\nb' }), '?page=1&pageSize=25');
  assert.equal(adminClinicsQuery({ page: 0, pageSize: 500 }), '?page=1&pageSize=25');
  assert.equal(adminClinicsQuery({ page: 10001 }), '?page=1&pageSize=25');
  assert.ok(!/manager|role|billing|status/i.test(adminClinicsQuery({ search: 'clinic', manager: ADMIN, role: 'Admin' })));
});

// Pagination and empty states.
test('pagination flags, labels and empty messages', () => {
  const middle = pickClinicList(listBody({ page: 2, totalPages: 3, totalCount: 60 }));
  assert.deepEqual([middle.hasPrevious, middle.hasNext], [true, true]);
  assert.equal(clinicPageLabel(middle), 'Page 2 of 3 · 60 clinics');
  const last = pickClinicList(listBody({ page: 3, totalPages: 3, totalCount: 60 }));
  assert.equal(last.hasNext, false);
  const one = pickClinicList(listBody({ items: [listBody().items[0]], totalCount: 1 }));
  assert.equal(clinicPageLabel(one), 'Page 1 of 1 · 1 clinic');
  const none = pickClinicList(listBody({ items: [], totalCount: 0, totalPages: 0 }));
  assert.equal(clinicPageLabel(none), 'No clinics');
  assert.equal(none.hasNext, false);
  assert.equal(emptyClinicMessage({ search: '' }), 'No clinics yet.');
  assert.equal(emptyClinicMessage({ search: 'zz' }), 'No clinics match this search.');
});

// Validation.
test('the form checks name and address as the backend does and sends only those two fields', () => {
  assert.deepEqual(validateClinicForm({ name: '  Saida Hub ', address: '  Main Road ' }), { ok: true, body: { name: 'Saida Hub', address: 'Main Road' } });
  assert.deepEqual(validateClinicForm({ name: 'Saida Hub', address: '   ' }), { ok: true, body: { name: 'Saida Hub' } });
  assert.deepEqual(validateClinicForm({ name: 'Ab' }), { ok: true, body: { name: 'Ab' } });
  assert.equal(validateClinicForm({ name: 'n'.repeat(160), address: 'a'.repeat(300) }).ok, true);
  assert.deepEqual(validateClinicForm({ name: '' }).errors, { name: CLINIC_MESSAGES.nameRequired });
  assert.deepEqual(validateClinicForm({ name: '   ' }).errors, { name: CLINIC_MESSAGES.nameRequired });
  assert.deepEqual(validateClinicForm({ name: 'A' }).errors, { name: CLINIC_MESSAGES.nameLength });
  assert.deepEqual(validateClinicForm({ name: 'n'.repeat(161) }).errors, { name: CLINIC_MESSAGES.nameLength });
  assert.deepEqual(validateClinicForm({ name: 'Line\nBreak' }).errors, { name: CLINIC_MESSAGES.controlCharacters });
  assert.deepEqual(validateClinicForm({ name: 'Good Name', address: 'a'.repeat(301) }).errors, { address: CLINIC_MESSAGES.addressLength });
  assert.deepEqual(validateClinicForm({ name: 'Good Name', address: 'Street\u0000' }).errors, { address: CLINIC_MESSAGES.controlCharacters });
  // Extra properties are never copied into the body.
  const { body } = validateClinicForm({ name: 'Saida Hub', address: 'Main Road', clinicId: 'x', managerUserId: ADMIN, role: 'ClinicAdmin', billingStartMonth: '2026-01-01' });
  assert.deepEqual(Object.keys(body), ['name', 'address']);
});

// Creation.
test('a valid form is submitted once with only name and address, then the directory reloads', async () => {
  const { submitter, calls } = harness();
  const result = await submitter.run({ name: ' Saida Hub ', address: ' Main Road ', managerUserId: ADMIN });
  assert.equal(result.status, 'done');
  assert.deepEqual(result.outcome, { ok: true, kind: 'success', title: 'Saida Hub was created. It is unassigned until a clinic administrator is assigned.', refresh: true });
  assert.deepEqual(calls.submit, [{ name: 'Saida Hub', address: 'Main Road' }]);
  assert.equal(calls.refresh, 1);
  assert.deepEqual(calls.busy, [true, false]);
});

test('an invalid form is never submitted', async () => {
  const { submitter, calls } = harness();
  assert.deepEqual(await submitter.run({ name: 'A' }), { status: 'invalid', errors: { name: CLINIC_MESSAGES.nameLength } });
  assert.deepEqual(calls.submit, []);
  assert.equal(calls.refresh, 0);
});

test('repeated taps while creating are ignored', async () => {
  let release;
  const pending = new Promise((resolve) => { release = resolve; });
  const { submitter, calls } = harness(() => pending.then(() => created));
  const first = submitter.run({ name: 'Saida Hub' });
  assert.deepEqual(await submitter.run({ name: 'Saida Hub' }), { status: 'busy' });
  release();
  assert.equal((await first).status, 'done');
  assert.equal(calls.submit.length, 1);
  assert.equal(submitter.busy, false);
});

// Errors.
test('duplicate, validation, unauthorized, forbidden, unavailable and network errors are explained', () => {
  const duplicate = describeCreateResult(problem(409, 'A clinic with this name and address already exists.'));
  assert.equal(duplicate.title, CLINIC_MESSAGES.duplicate);
  assert.deepEqual(duplicate.errors, { name: CLINIC_MESSAGES.duplicate });
  assert.equal(duplicate.refresh, true);

  const invalid = describeCreateResult(problem(400, 'Check the clinic details.', { name: ['The clinic name must be 2 to 160 characters.'], clinicId: ['nope'], Address: ['The address can be at most 300 characters.'] }));
  assert.equal(invalid.title, CLINIC_MESSAGES.invalid);
  assert.deepEqual(invalid.errors, { name: 'The clinic name must be 2 to 160 characters.', address: 'The address can be at most 300 characters.' });
  assert.equal(invalid.refresh, false);

  assert.equal(describeCreateResult(problem(401, 'Unauthorized')).unauthorized, true);
  const forbidden = describeCreateResult(problem(403, 'Only an active System Administrator can create clinics.'));
  assert.equal(forbidden.title, CLINIC_MESSAGES.forbidden);
  assert.equal(forbidden.refresh, false);
  assert.equal(describeCreateResult(problem(503, 'down')).title, CLINIC_MESSAGES.unavailable);
  assert.equal(describeCreateResult(problem(429, 'slow')).unavailable, true);

  const offline = describeCreateResult({ status: 0, body: null, networkError: 'Cannot reach the server.' });
  assert.equal(offline.title, CLINIC_MESSAGES.connection);
  assert.equal(offline.refresh, true, 'the outcome is unknown, so the directory is reloaded');
  assert.equal(describeCreateResult({ status: 500, body: null }).title, CLINIC_MESSAGES.createFailed);
  assert.equal(describeCreateResult({ status: 200, body: {} }).ok, false, 'only 201 means created');
});

test('error flows through the submitter: submit once, reload only when the state may have changed', async () => {
  for (const [response, refreshes] of [[problem(409, 'dup'), 1], [problem(400, 'bad'), 0], [problem(403, 'no'), 0], [problem(503, 'down'), 0], [{ status: 0, body: null, networkError: 'x' }, 1]]) {
    const { submitter, calls } = harness(response);
    const result = await submitter.run({ name: 'Saida Hub' });
    assert.equal(result.outcome.ok, false);
    assert.equal(calls.submit.length, 1);
    assert.equal(calls.refresh, refreshes, String(response.status));
  }
  const { submitter } = harness(() => { throw new Error('boom'); });
  assert.equal((await submitter.run({ name: 'Saida Hub' })).outcome.connection, true);
});

// Wiring.
test('the API sends a GET for the list, a POST with only name and address, and one PUT for the manager', () => {
  const api = read('api/admin.js');
  assert.match(api, /request\(`\/api\/admin\/clinics\$\{adminClinicsQuery\(filters\)\}`, \{ token \}\)/);
  assert.match(api, /request\('\/api\/admin\/clinics', \{ method: 'POST', token, body: \{ name: body\.name, \.\.\.\(body\.address \? \{ address: body\.address \} : \{\}\) \}, retry: false \}\)/);
  // Part 8D2: the only PUT is the manager assignment, with the body built by assignmentBody ({ managerUserId }).
  assert.equal((api.match(/method: 'PUT'/g) || []).length, 1);
  assert.match(api, /const path = assignmentPath\(clinicId\);\n\s+const body = assignmentBody\(managerUserId\);\n\s+if \(!path \|\| !body\) return \{ status: 400, body: null, networkError: null \};\n\s+return request\(path, \{ method: 'PUT', token, body, retry: false \}\);/);
});

test('the Clinics screen handles every state, refreshes after creating and sends nothing it should not', () => {
  const screen = read('app/admin/clinics.js');
  assert.match(screen, /<ActivityIndicator/);
  assert.match(screen, /result\.unauthorized\) \{\n\s+await expired\(\);/);
  assert.match(screen, /router\.replace\('\/sign-in\?expired=1'\)/);
  assert.match(screen, /forbidden \? <MessageBox kind="warning" title=\{CLINIC_MESSAGES\.forbidden\} \/>/);
  assert.match(screen, /<GhostButton title="Try again" onPress=\{load\} \/>/);
  assert.match(screen, /emptyClinicMessage\(query\)/);
  assert.match(screen, /refresh: \(\) => loadRef\.current\?\.\(\)/);
  assert.match(screen, /<Field label="Clinic name"/);
  assert.match(screen, /<Field label="Address \(optional\)"/);
  assert.equal((screen.match(/<Field/g) || []).length, 4, 'name, address, clinic search and manager search only');
  const code = screen.split('\n').filter((line) => !line.trim().startsWith('//')).join('\n');
  // The screen never builds a request itself, never sends billing or ids in a body, and its only role mention is the
  // ClinicAdmin filter of the eligible-manager list (Part 8D2).
  for (const forbidden of [/billingStartMonth/, /clinicId\s*:/, /method:\s*'/, /actor/i, /promote/i]) {
    assert.doesNotMatch(code, forbidden);
  }
  assert.deepEqual(code.match(/\brole\s*:\s*'[A-Za-z]+'/g), ["role: 'ClinicAdmin'"]);
  assert.ok(!/\{clinic\.clinicId\}/.test(screen.replace(/key=\{clinic\.clinicId\}/g, '')), 'the id is a list key only');
  // A System Administrator bottom-navigation tab.
  assert.equal(require('./bottomNav').activeTabFor('/admin/clinics', 'systemAdmin')?.label, 'Clinics');
});
