const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  pickAvailabilityList,
  pickAvailabilitySlot,
  describeAvailabilityListState,
  validateAvailabilityForm,
  availabilityModes,
} = require('./dietitianAvailabilityUi');

const repoRoot = path.resolve(__dirname, '../..');

test('pick list maps availability slots without inventing clinic data', () => {
  const { items } = pickAvailabilityList({
    items: [
      {
        availabilityId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        startsAt: '2026-12-10T10:00:00Z',
        endsAt: '2026-12-10T11:00:00Z',
        mode: 'Online',
        status: 'Open',
        hasBlockingAppointment: false,
        canEdit: true,
        canRemove: true,
        clinicName: 'Demo Clinic',
      },
      {
        AvailabilityId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        StartsAt: '2026-12-11T10:00:00Z',
        EndsAt: '2026-12-11T11:00:00Z',
        Mode: 'InPerson',
        Status: 'Open',
        HasBlockingAppointment: true,
        CanEdit: false,
        CanRemove: false,
      },
    ],
  });
  assert.equal(items.length, 2);
  assert.equal(items[0].modeLabel, 'Online');
  assert.equal(items[0].clinicName, 'Demo Clinic');
  assert.equal(items[1].modeLabel, 'In person');
  assert.equal(items[1].hasBlockingAppointment, true);
  assert.equal(items[1].availabilityStateLabel, 'Unavailable — overlapping pending or booked appointment');
  assert.equal(items[0].availabilityStateLabel, 'Open');
  assert.equal(items[1].canEdit, false);
});

test('list state covers loading empty error forbidden and ready', () => {
  assert.equal(describeAvailabilityListState({ loading: true }).kind, 'loading');
  assert.equal(
    describeAvailabilityListState({ forbidden: { title: 'Dietitian only' } }).kind,
    'forbidden',
  );
  assert.equal(describeAvailabilityListState({ error: { title: 'Nope' } }).kind, 'error');
  assert.equal(describeAvailabilityListState({ items: [] }).kind, 'empty');
  assert.equal(
    describeAvailabilityListState({
      items: [
        pickAvailabilitySlot({
          availabilityId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          startsAt: '2026-12-10T10:00:00Z',
          endsAt: '2026-12-10T11:00:00Z',
          mode: 'Online',
          status: 'Open',
          canEdit: true,
          canRemove: true,
        }),
      ],
    }).kind,
    'ready',
  );
});

test('create/edit form validation rejects inverted and missing times', () => {
  const missing = validateAvailabilityForm({ startsAt: null, endsAt: null, mode: 'Online' });
  assert.ok(missing.startsAt);
  assert.ok(missing.endsAt);

  const inverted = validateAvailabilityForm({
    startsAt: '2026-12-10T12:00:00.000Z',
    endsAt: '2026-12-10T11:00:00.000Z',
    mode: 'Online',
  });
  assert.ok(inverted.endsAt);

  const ok = validateAvailabilityForm({
    startsAt: '2026-12-10T10:00:00.000Z',
    endsAt: '2026-12-10T11:00:00.000Z',
    mode: 'Either',
  });
  assert.deepEqual(ok, {});
  assert.ok(availabilityModes().some((item) => item.value === 'InPerson'));
});

test('availability screens and API wire create update remove refresh', () => {
  const api = fs.readFileSync(path.join(repoRoot, 'src/api/dietitianAvailability.js'), 'utf8');
  assert.match(api, /\/api\/account\/availability/);
  assert.match(api, /method: 'POST'/);
  assert.match(api, /method: 'PUT'/);
  assert.match(api, /\/remove/);
  assert.match(api, /invalidateAvailabilityCaches/);

  const listScreen = fs.readFileSync(path.join(repoRoot, 'src/app/availability/index.js'), 'utf8');
  assert.match(listScreen, /listDietitianAvailability/);
  assert.match(listScreen, /removeDietitianAvailability/);
  assert.match(listScreen, /Alert\.alert/);
  assert.match(listScreen, /Add availability/);
  assert.match(listScreen, /Refresh/);

  const editScreen = fs.readFileSync(path.join(repoRoot, 'src/app/availability/edit.js'), 'utf8');
  assert.match(editScreen, /createDietitianAvailability/);
  assert.match(editScreen, /updateDietitianAvailability/);
  assert.match(editScreen, /validateAvailabilityForm/);

  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(profile, /\/availability/);
  assert.match(profile, /My availability/);

  const controller = fs.readFileSync(
    path.join(repoRoot, 'Controllers/DietitianAvailabilityController.cs'),
    'utf8',
  );
  assert.match(controller, /api\/account\/availability/);
  assert.match(controller, /DietitianAvailabilityService/);
});
