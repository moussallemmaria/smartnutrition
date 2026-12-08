const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  pickBookableList,
  pickBooking,
  describeBookableState,
  validateBookingStart,
  paymentMethods,
} = require('./appointmentBookingUi');

const repoRoot = path.resolve(__dirname, '../..');

test('pick bookable list maps deposit and slots', () => {
  const list = pickBookableList({
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    mode: 'Online',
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
});

test('booking pick and empty bookable state', () => {
  const booking = pickBooking({
    appointmentId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    startsAt: '2026-12-20T10:00:00Z',
    endsAt: '2026-12-20T11:00:00Z',
    mode: 'InPerson',
    status: 'Booked',
    consultationPriceSnapshot: 55,
    consultationCurrency: 'USD',
    requiredDepositAmount: 27.5,
    isolatedTestDeposit: true,
    paymentStatus: 'Succeeded',
  });
  assert.equal(booking.modeLabel, 'In person');
  assert.equal(booking.isolatedTestDeposit, true);
  assert.equal(describeBookableState({ items: [], mode: 'Online' }).kind, 'empty');
  assert.ok(validateBookingStart({ mode: 'Online', availabilityId: null }).availabilityId);
  assert.ok(paymentMethods().some((item) => item.value === 'OMT'));
});

test('FR-063 screens and API wire book pay confirm from dietitian profile', () => {
  const api = fs.readFileSync(path.join(repoRoot, 'src/api/appointments.js'), 'utf8');
  assert.match(api, /\/api\/account\/appointments/);
  assert.match(api, /bookable/);
  assert.match(api, /\/deposit/);

  const book = fs.readFileSync(path.join(repoRoot, 'src/app/appointments/book.js'), 'utf8');
  assert.match(book, /listBookableAppointments/);
  assert.match(book, /createAppointmentBooking/);
  assert.match(book, /idempotencyKey/);

  const pay = fs.readFileSync(path.join(repoRoot, 'src/app/appointments/pay.js'), 'utf8');
  assert.match(pay, /payAppointmentDeposit/);
  assert.match(pay, /Isolated test settlement/);
  assert.match(pay, /isolatedTestSettle:\s*true/);

  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/dietitians/[dietitianId].js'), 'utf8');
  assert.match(profile, /Book an appointment/);
  assert.match(profile, /\/appointments\/book/);

  const account = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(account, /My appointments/);
  assert.match(account, /\/appointments/);

  const controller = fs.readFileSync(
    path.join(repoRoot, 'Controllers/AppointmentBookingController.cs'),
    'utf8',
  );
  assert.match(controller, /AppointmentBookingService/);
  assert.match(controller, /deposit/);
});
