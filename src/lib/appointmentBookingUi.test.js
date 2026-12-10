const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  pickBookableList,
  pickBooking,
  describeBookableState,
  describeAppointmentsListState,
  appointmentDetailRows,
  offeredAppointmentModes,
  normalizeAppointmentMode,
  modeLabel,
  validateBookingStart,
  paymentMethods,
} = require('./appointmentBookingUi');

const repoRoot = path.resolve(__dirname, '../..');

test('pick bookable list maps deposit, slots, and offered modes', () => {
  const list = pickBookableList({
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    mode: 'Online',
    offersOnline: true,
    offersInPerson: false,
    clinicAddress: 'Should stay for bookable context',
    consultationPrice: 55,
    consultationCurrency: 'USD',
    requiredDepositAmount: 27.5,
    items: [
      {
        availabilityId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        startsAt: '2026-12-20T10:00:00Z',
        endsAt: '2026-12-20T11:00:00Z',
        windowMode: 'Either',
        appointmentMode: 'Online',
      },
    ],
  });
  assert.equal(list.items.length, 1);
  assert.match(list.depositLabel, /27\.5/);
  assert.equal(list.items[0].appointmentMode, 'Online');
  assert.deepEqual(list.offeredModes, ['Online']);
  assert.equal(list.offersInPerson, false);
});

test('FR-064 booking pick distinguishes Online and InPerson details', () => {
  const online = pickBooking({
    appointmentId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    dietitianDisplayName: 'Demo Dietitian',
    startsAt: '2026-12-20T10:00:00Z',
    endsAt: '2026-12-20T11:00:00Z',
    mode: 'Online',
    status: 'Booked',
    consultationPriceSnapshot: 55,
    consultationCurrency: 'USD',
    requiredDepositAmount: 27.5,
    clinicAddress: 'Should not show for Online',
    consultationDetail: 'Online consultation',
  });
  assert.equal(online.mode, 'Online');
  assert.equal(online.modeLabel, 'Online');
  assert.equal(online.clinicAddress, null);
  assert.equal(online.consultationDetail, 'Online consultation');
  assert.ok(online.dateLabel);
  assert.ok(online.startTimeLabel);

  const inPerson = pickBooking({
    appointmentId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    clientUserId: 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',
    clientDisplayName: 'Regular Client',
    startsAt: '2026-12-20T10:00:00Z',
    endsAt: '2026-12-20T11:00:00Z',
    mode: 'InPerson',
    status: 'Booked',
    consultationPriceSnapshot: 55,
    consultationCurrency: 'USD',
    requiredDepositAmount: 27.5,
    isolatedTestDeposit: true,
    paymentStatus: 'Succeeded',
    clinicAddress: 'Clinic Street 12',
  });
  assert.equal(inPerson.modeLabel, 'In person');
  assert.equal(inPerson.clinicAddress, 'Clinic Street 12');
  assert.match(inPerson.consultationDetail, /In-person consultation/);
  assert.equal(inPerson.clientDisplayName, 'Regular Client');

  const rows = appointmentDetailRows(inPerson, { role: 'dietitian' });
  assert.ok(rows.some((row) => row.label === 'Client' && row.value === 'Regular Client'));
  assert.ok(rows.some((row) => row.label === 'Clinic address'));
  assert.ok(rows.some((row) => row.label === 'Status' && row.value === 'Booked'));

  assert.equal(normalizeAppointmentMode('in-person'), 'InPerson');
  assert.equal(modeLabel('InPerson'), 'In person');
  assert.deepEqual(offeredAppointmentModes({ offersOnline: false, offersInPerson: true }), [
    'InPerson',
  ]);
  const emptyBookable = describeBookableState({ items: [], mode: 'Online' });
  assert.equal(emptyBookable.kind, 'empty');
  assert.match(emptyBookable.title, /No bookable online times/i);
  assert.match(emptyBookable.hint, /Occupied or incompatible/i);
  assert.equal(describeAppointmentsListState({ items: [], role: 'user' }).kind, 'empty');
  assert.equal(describeAppointmentsListState({ error: { title: 'Nope' } }).kind, 'error');
  assert.ok(validateBookingStart({ mode: 'Online', availabilityId: null }).availabilityId);
  assert.ok(validateBookingStart({ mode: 'Neither', availabilityId: 'x' }).mode);
  assert.ok(paymentMethods().some((item) => item.value === 'OMT'));
});

test('unsupported or missing appointment mode stays visible without inventing Online', () => {
  const booking = pickBooking({
    appointmentId: 'ffffffff-ffff-ffff-ffff-ffffffffffff',
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    startsAt: '2026-12-20T10:00:00Z',
    endsAt: '2026-12-20T11:00:00Z',
    mode: 'Telepathy',
    status: 'Booked',
    consultationPriceSnapshot: 10,
    consultationCurrency: 'USD',
    requiredDepositAmount: 5,
  });
  assert.equal(booking.mode, 'Telepathy');
  assert.match(booking.modeLabel, /Telepathy|unavailable/i);
});

test('FR-063/064 screens and API wire book pay confirm and appointment details', () => {
  const api = fs.readFileSync(path.join(repoRoot, 'src/api/appointments.js'), 'utf8');
  assert.match(api, /\/api\/account\/appointments/);
  assert.match(api, /listDietitianAppointments/);
  assert.match(api, /getDietitianAppointment/);
  assert.match(api, /\/api\/account\/dietitian\/appointments/);
  assert.match(api, /bookable/);
  assert.match(api, /\/deposit/);

  const book = fs.readFileSync(path.join(repoRoot, 'src/app/appointments/book.js'), 'utf8');
  assert.match(book, /listBookableAppointments/);
  assert.match(book, /createAppointmentBooking/);
  assert.match(book, /idempotencyKey/);
  assert.match(book, /offeredModes|offersOnline/);

  const pay = fs.readFileSync(path.join(repoRoot, 'src/app/appointments/pay.js'), 'utf8');
  assert.match(pay, /payAppointmentDeposit/);
  assert.match(pay, /Isolated test settlement/);
  assert.match(pay, /isolatedTestSettle:\s*true/);

  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/dietitians/[dietitianId].js'), 'utf8');
  assert.match(profile, /Book an appointment/);
  assert.match(profile, /offersOnline/);
  assert.match(profile, /offersInPerson/);

  const account = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(account, /My appointments/);
  assert.match(account, /\/appointments/);

  const controller = fs.readFileSync(
    path.join(repoRoot, 'Controllers/AppointmentBookingController.cs'),
    'utf8',
  );
  assert.match(controller, /AppointmentBookingService/);
  assert.match(controller, /deposit/);

  const dietitianAppointments = fs.readFileSync(
    path.join(repoRoot, 'Controllers/DietitianAppointmentsController.cs'),
    'utf8',
  );
  assert.match(dietitianAppointments, /ListForDietitianAsync/);
  assert.match(dietitianAppointments, /GetForDietitianAsync/);
  assert.match(dietitianAppointments, /api\/account\/dietitian\/appointments/);

  const appointmentsScreen = fs.readFileSync(
    path.join(repoRoot, 'src/app/appointments/index.js'),
    'utf8',
  );
  assert.match(appointmentsScreen, /listDietitianAppointments/);
  assert.match(appointmentsScreen, /role: 'dietitian'/);
  assert.match(appointmentsScreen, /modeLabel/);
  assert.match(appointmentsScreen, /consultationDetail/);

  const detail = fs.readFileSync(
    path.join(repoRoot, 'src/app/appointments/[appointmentId].js'),
    'utf8',
  );
  assert.match(detail, /getDietitianAppointment/);
  assert.match(detail, /appointmentDetailRows/);
  assert.match(detail, /modeLabel/);
});
