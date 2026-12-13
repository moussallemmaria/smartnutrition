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
  // FR-068 (BR-054): test settlement only, explained in plain words.
  assert.match(pay, /Test payment only/);
  assert.match(pay, /No money is charged/);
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

// ---------------------------------------------------------------------------
// FR-065 Appointment Cancellation and Rescheduling
// ---------------------------------------------------------------------------

const {
  statusLabel,
  appointmentActions,
  cancellationConfirmation,
  depositPolicyNote,
  rescheduleLinks,
  rescheduleRoute,
} = require('./appointmentBookingUi');

function fr065Booking(overrides = {}) {
  return pickBooking({
    appointmentId: 'a1',
    dietitianId: 'd1',
    startsAt: '2026-12-20T10:00:00Z',
    endsAt: '2026-12-20T11:00:00Z',
    mode: 'Online',
    status: 'Booked',
    consultationPriceSnapshot: 55,
    consultationCurrency: 'USD',
    requiredDepositAmount: 27.5,
    paymentStatus: 'Succeeded',
    canCancel: true,
    canReschedule: true,
    cancellationCutoffAt: '2026-12-19T10:00:00Z',
    ...overrides,
  });
}

test('FR-065 pickBooking maps relationship, eligibility, and deposit outcome fields', () => {
  const booking = fr065Booking({
    RescheduledFromAppointmentId: 'orig',
    rescheduledToAppointmentId: null,
    depositOutcome: 'TransferredFromOriginal',
  });
  assert.equal(booking.rescheduledFromAppointmentId, 'orig');
  assert.equal(booking.rescheduledToAppointmentId, null);
  assert.equal(booking.canCancel, true);
  assert.equal(booking.canReschedule, true);
  assert.equal(booking.depositOutcome, 'TransferredFromOriginal');
  assert.ok(booking.cancellationCutoffLabel);

  const bare = pickBooking({ appointmentId: 'x', status: 'Booked' });
  assert.equal(bare.canCancel, false, 'missing flags never enable actions');
  assert.equal(bare.canReschedule, false);
});

test('FR-065 status labels show Cancelled and Rescheduled accurately', () => {
  assert.equal(statusLabel('Cancelled'), 'Cancelled');
  assert.equal(statusLabel('Rescheduled'), 'Rescheduled');
  assert.equal(statusLabel('Booked'), 'Booked');
  assert.equal(statusLabel('Completed'), 'Completed');
  assert.equal(statusLabel('PendingDeposit'), 'Awaiting deposit');
  assert.equal(fr065Booking({ status: 'Rescheduled' }).statusLabel, 'Rescheduled');
  const rows = appointmentDetailRows(fr065Booking({ status: 'Cancelled' }));
  assert.ok(rows.some((row) => row.label === 'Status' && row.value === 'Cancelled'));
});

test('FR-065 actions follow server eligibility and hide on closed appointments', () => {
  const user = appointmentActions(fr065Booking());
  assert.deepEqual(user, { canCancel: true, canReschedule: true, canPay: false });

  // Inside the 24h window the server sends canCancel false: hide cancel, keep reschedule.
  const late = appointmentActions(fr065Booking({ canCancel: false }));
  assert.equal(late.canCancel, false);
  assert.equal(late.canReschedule, true);

  const pending = appointmentActions(
    fr065Booking({ status: 'PendingDeposit', canReschedule: false }),
  );
  assert.deepEqual(pending, { canCancel: true, canReschedule: false, canPay: true });

  for (const status of ['Cancelled', 'Rescheduled', 'Completed']) {
    // Even a stale "true" flag must not show actions on a closed appointment.
    const closed = appointmentActions(fr065Booking({ status }));
    assert.deepEqual(closed, { canCancel: false, canReschedule: false, canPay: false }, status);
  }

  const replacement = appointmentActions(fr065Booking({ rescheduledFromAppointmentId: 'orig' }));
  assert.equal(replacement.canReschedule, false, 'a replacement cannot be rescheduled again');

  const dietitian = appointmentActions(fr065Booking(), { role: 'dietitian' });
  assert.deepEqual(dietitian, { canCancel: true, canReschedule: false, canPay: false });
  const dietitianPending = appointmentActions(fr065Booking({ status: 'PendingDeposit' }), {
    role: 'dietitian',
  });
  assert.equal(dietitianPending.canCancel, false);
  assert.deepEqual(appointmentActions(null), { canCancel: false, canReschedule: false, canPay: false });
});

test('FR-065 confirmation dialogs state the deposit policy without claiming real refunds', () => {
  const user = cancellationConfirmation(fr065Booking());
  assert.match(user.title, /Cancel/);
  assert.match(user.message, /non-refundable/);
  assert.match(user.message, /27\.50 USD/);
  assert.ok(user.confirmLabel && user.dismissLabel);

  const pending = cancellationConfirmation(fr065Booking({ status: 'PendingDeposit' }));
  assert.match(pending.message, /No deposit has been paid/);

  const dietitian = cancellationConfirmation(fr065Booking(), { role: 'dietitian' });
  assert.match(dietitian.message, /recorded as refunded/);
  assert.match(dietitian.message, /test mode/);
  assert.match(dietitian.message, /does not return any money/);

  for (const text of [user.message, pending.message, dietitian.message]) {
    assert.doesNotMatch(text, /has been refunded|will be refunded|money (was|has been) returned/i);
  }
});

test('FR-065 deposit notes and reschedule links describe outcomes accurately', () => {
  assert.match(depositPolicyNote(fr065Booking({ status: 'Cancelled', depositOutcome: 'Retained' })), /non-refundable/);
  const refund = depositPolicyNote(fr065Booking({ status: 'Cancelled', depositOutcome: 'RefundRecorded' }));
  assert.match(refund, /record only/);
  assert.match(refund, /did not return any money/);
  assert.match(
    depositPolicyNote(fr065Booking({ status: 'Rescheduled', depositOutcome: 'TransferredToReplacement' })),
    /No new charge/,
  );
  assert.match(depositPolicyNote(fr065Booking()), /You can cancel until/);
  assert.match(depositPolicyNote(fr065Booking({ canCancel: false })), /24 hours/);

  const original = fr065Booking({ status: 'Rescheduled', rescheduledToAppointmentId: 'new1' });
  assert.deepEqual(rescheduleLinks(original), [
    { kind: 'replacement', label: 'View replacement appointment', appointmentId: 'new1' },
  ]);
  const replacement = fr065Booking({ rescheduledFromAppointmentId: 'a0' });
  assert.deepEqual(rescheduleLinks(replacement), [
    { kind: 'original', label: 'View original appointment', appointmentId: 'a0' },
  ]);
  assert.deepEqual(rescheduleLinks(fr065Booking()), []);

  assert.equal(
    rescheduleRoute(fr065Booking()),
    '/appointments/book?dietitianId=d1&rescheduleAppointmentId=a1&mode=Online',
  );
  assert.equal(rescheduleRoute(null), null);
});

// Loads src/api/appointments.js with its imports replaced by stubs and a fake request,
// so the real response mapping runs without any network access.
function loadAppointmentsApi(respond) {
  const calls = [];
  const source = fs
    .readFileSync(path.join(repoRoot, 'src/api/appointments.js'), 'utf8')
    .replace(/^import [^;]+;\s*$/gm, '')
    .replace(/^export /gm, '');
  const names = [
    'cancelAppointment',
    'rescheduleAppointment',
    'cancelDietitianAppointment',
    'listBookableAppointments',
  ];
  // eslint-disable-next-line no-new-func
  const factory = new Function(
    'request',
    'describeFailure',
    'networkFailure',
    'cacheKey',
    'dedupe',
    'invalidate',
    'tokenPart',
    'pickBookableList',
    'pickBooking',
    'pickBookingList',
    `${source}\nreturn { ${names.join(', ')} };`,
  );
  const ui = require('./appointmentBookingUi');
  const api = factory(
    async (url, options = {}) => {
      calls.push({ url, ...options });
      return respond(url, options);
    },
    (status, body, fallback) => ({ title: body?.title || fallback, kind: 'danger', status }),
    (error) => ({ ok: false, network: true, title: String(error) }),
    (parts) => parts.join('|'),
    (_key, run) => run(),
    () => {},
    (token) => token,
    ui.pickBookableList,
    ui.pickBooking,
    ui.pickBookingList,
  );
  return { api, calls };
}

test('FR-065 API client calls the right endpoints and maps success', async () => {
  const { api, calls } = loadAppointmentsApi(() => ({
    status: 200,
    body: { appointmentId: 'r1', status: 'Booked', rescheduledFromAppointmentId: 'a1' },
  }));

  const cancelled = await api.cancelAppointment('t', 'a1');
  assert.equal(cancelled.ok, true);
  assert.equal(calls[0].url, '/api/account/appointments/a1/cancel');
  assert.equal(calls[0].method, 'POST');

  const moved = await api.rescheduleAppointment('t', 'a1', { availabilityId: 'w2', mode: 'InPerson' });
  assert.equal(moved.ok, true);
  assert.equal(moved.booking.rescheduledFromAppointmentId, 'a1');
  assert.equal(calls[1].url, '/api/account/appointments/a1/reschedule');
  assert.deepEqual(calls[1].body, { availabilityId: 'w2', mode: 'InPerson' });

  const dietitian = await api.cancelDietitianAppointment('t', 'a1');
  assert.equal(dietitian.ok, true);
  assert.equal(dietitian.role, 'dietitian');
  assert.equal(calls[2].url, '/api/account/dietitian/appointments/a1/cancel');

  await api.listBookableAppointments('t', { dietitianId: 'd1', mode: 'Online', rescheduleAppointmentId: 'a1' });
  assert.match(calls[3].url, /rescheduleAppointmentId=a1/);
  await api.listBookableAppointments('t', { dietitianId: 'd1', mode: 'Online' });
  assert.doesNotMatch(calls[4].url, /rescheduleAppointmentId/);
});

test('FR-065 API client maps 401, 403, 404, 409, 503 and network errors', async () => {
  const cases = [
    [401, (r) => assert.equal(r.unauthorized, true)],
    [403, (r) => assert.equal(r.forbidden, true)],
    [404, (r) => assert.equal(r.notFound, true)],
    [
      409,
      (r) => {
        assert.equal(r.conflict, true);
        assert.equal(r.title, 'Booked appointments can only be cancelled at least 24 hours before they start.');
      },
    ],
    [503, (r) => assert.equal(r.title, 'Appointment cancellation is temporarily unavailable.')],
  ];
  for (const [status, check] of cases) {
    const { api } = loadAppointmentsApi(() => ({
      status,
      body: {
        title:
          status === 409
            ? 'Booked appointments can only be cancelled at least 24 hours before they start.'
            : status === 503
              ? 'Appointment cancellation is temporarily unavailable.'
              : undefined,
      },
    }));
    for (const call of [
      () => api.cancelAppointment('t', 'a1'),
      () => api.cancelDietitianAppointment('t', 'a1'),
      () => api.rescheduleAppointment('t', 'a1', { availabilityId: 'w' }),
    ]) {
      const result = await call();
      assert.equal(result.ok, false, `status ${status}`);
      check(result);
    }
  }

  const { api } = loadAppointmentsApi(() => ({ networkError: new Error('offline') }));
  const offline = await api.rescheduleAppointment('t', 'a1', { availabilityId: 'w' });
  assert.equal(offline.network, true);
});

test('FR-065 screens wire confirmation, cancel, reschedule, and links', () => {
  const detail = fs.readFileSync(path.join(repoRoot, 'src/app/appointments/[appointmentId].js'), 'utf8');
  assert.match(detail, /Alert\.alert\(dialog\.title, dialog\.message/);
  assert.match(detail, /cancellationConfirmation/);
  assert.match(detail, /onPress: runCancel/);
  // The cancel request is only issued from runCancel, which is only reachable from the dialog.
  assert.equal((detail.match(/await cancelAppointment\(/g) || []).length, 1);
  assert.match(detail, /cancelDietitianAppointment/);
  assert.match(detail, /appointmentActions/);
  assert.match(detail, /rescheduleRoute/);
  assert.match(detail, /rescheduleLinks/);
  assert.match(detail, /depositPolicyNote/);

  const book = fs.readFileSync(path.join(repoRoot, 'src/app/appointments/book.js'), 'utf8');
  assert.match(book, /rescheduleAppointmentId/);
  assert.match(book, /rescheduleAppointment\(token, rescheduleAppointmentId/);
  assert.match(book, /no new charge/);

  const list = fs.readFileSync(path.join(repoRoot, 'src/app/appointments/index.js'), 'utf8');
  assert.match(list, /item\.statusLabel/);

  const controller = fs.readFileSync(path.join(repoRoot, 'Controllers/AppointmentBookingController.cs'), 'utf8');
  assert.match(controller, /\{appointmentId:guid\}\/reschedule/);
  assert.match(controller, /CancelAsync/);
  const dietitianController = fs.readFileSync(
    path.join(repoRoot, 'Controllers/DietitianAppointmentsController.cs'),
    'utf8',
  );
  assert.match(dietitianController, /CancelForDietitianAsync/);
});

test('FR-065 dietitian sees the refund record from depositOutcome without payment data', () => {
  // Dietitian responses carry no payment fields; the outcome is appointment-level only.
  const dietitianBooking = pickBooking({
    appointmentId: 'a1',
    status: 'Cancelled',
    startsAt: '2026-12-20T10:00:00Z',
    endsAt: '2026-12-20T11:00:00Z',
    mode: 'Online',
    depositOutcome: 'RefundRecorded',
    paymentId: null,
    paymentStatus: null,
  });
  assert.equal(dietitianBooking.paymentStatus, null);
  const rows = appointmentDetailRows(dietitianBooking, { role: 'dietitian' });
  assert.ok(!rows.some((row) => row.label === 'Payment'), 'no payment row for dietitians');

  const dietitianNote = depositPolicyNote(dietitianBooking, { role: 'dietitian' });
  assert.match(dietitianNote, /You cancelled, so the client's deposit is recorded as refunded/);
  assert.match(dietitianNote, /record only/);
  assert.doesNotMatch(dietitianNote, /has been refunded|money (was|has been) returned/i);

  // Client wording is unchanged.
  assert.equal(
    depositPolicyNote(fr065Booking({ status: 'Cancelled', depositOutcome: 'RefundRecorded' })),
    'The dietitian cancelled, so the deposit is recorded as refunded. Payments are in test mode: this is a record only, and the app did not return any money.',
  );
  const clientRows = appointmentDetailRows(
    fr065Booking({ status: 'Cancelled', paymentStatus: 'Refunded', depositOutcome: 'RefundRecorded' }),
  );
  assert.ok(clientRows.some((row) => row.label === 'Payment' && /Refunded/.test(row.value)));
});

// FR-063 duplicate protection (corrected 2026-12-12 during FR-067 verification).
test('booking key: one attempt id per visit, so a freed slot booked later is a new request', () => {
  const ui = require('./appointmentBookingUi');
  const a = ui.newBookingAttemptId();
  const b = ui.newBookingAttemptId();
  assert.match(a, /^[0-9a-z]+$/);
  assert.notEqual(a, b);
  // Deterministic with injected clock and random source.
  assert.equal(ui.newBookingAttemptId(0, () => 0), '000');
  const key = ui.bookingIdempotencyKey({ dietitianId: 'd1', availabilityId: 's1', mode: 'Online', attemptId: 'visit7' });
  assert.equal(key, 'd1:s1:Online:visit7');
  assert.notEqual(
    ui.bookingIdempotencyKey({ dietitianId: 'd1', availabilityId: 's1', mode: 'Online', attemptId: a }),
    ui.bookingIdempotencyKey({ dietitianId: 'd1', availabilityId: 's1', mode: 'Online', attemptId: b }),
  );

  const fsLocal = require('node:fs');
  const pathLocal = require('node:path');
  const book = fsLocal.readFileSync(pathLocal.join(__dirname, '..', '..', 'src/app/appointments/book.js'), 'utf8');
  assert.match(book, /const attemptIdRef = useRef\(newBookingAttemptId\(\)\);/);
  assert.match(book, /idempotencyKey: bookingIdempotencyKey\(\{[\s\S]*?attemptId: attemptIdRef\.current/);
  // The old per-slot key (reused forever for the same slot) is gone.
  assert.doesNotMatch(book, /idempotencyKey: `\$\{dietitianId\}:\$\{selectedId\}:\$\{mode\}`/);
});

test('pay screen: only PendingDeposit can be paid; other statuses show no deposit to pay', () => {
  const { depositPaymentView } = require('./appointmentBookingUi');
  assert.deepEqual(depositPaymentView({ status: 'PendingDeposit' }), { canPay: true, kind: null, title: null });
  assert.equal(depositPaymentView({ status: 'Booked' }).canPay, false);
  assert.match(depositPaymentView({ status: 'Booked' }).title, /already paid/);
  for (const status of ['Rescheduled', 'Cancelled', 'Completed']) {
    const view = depositPaymentView({ status });
    assert.equal(view.canPay, false, status);
    assert.equal(view.title, `This appointment is ${status.toLowerCase()}. There is no deposit to pay.`);
  }
  assert.equal(depositPaymentView(null).canPay, false);

  const fsLocal = require('node:fs');
  const pathLocal = require('node:path');
  const pay = fsLocal.readFileSync(pathLocal.join(__dirname, '..', '..', 'src/app/appointments/pay.js'), 'utf8');
  assert.match(pay, /const payment = depositPaymentView\(booking, now\);/);
  assert.match(pay, /if \(!token \|\| submitting \|\| !booking \|\| !payment\.canPay\) return;/);
  // Price, deposit and the payment form render only inside the canPay branch.
  const payBranch = pay.slice(pay.indexOf('{booking && payment.canPay ? ('));
  assert.ok(pay.indexOf('{booking && payment.canPay ? (') > 0);
  assert.match(payBranch, /Required deposit \(50%\)/);
  assert.match(payBranch, /Confirm test deposit/);
  const beforeBranch = pay.slice(0, pay.indexOf('{booking && payment.canPay ? ('));
  assert.doesNotMatch(beforeBranch, /Required deposit \(50%\)/);
  assert.match(pay, /title="Open appointment"/);
});

// ---- FR-068 Deposit ---------------------------------------------------------------------------

test('FR-068: booking response carries the hold end and the expired flag', () => {
  const { pickBooking } = require('./appointmentBookingUi');
  const booking = pickBooking({
    appointmentId: 'a1',
    status: 'PendingDeposit',
    startsAt: '2026-12-20T10:00:00Z',
    endsAt: '2026-12-20T11:00:00Z',
    holdExpiresAt: '2026-12-13T12:30:00Z',
    holdExpired: false,
  });
  assert.equal(booking.holdExpiresAt, '2026-12-13T12:30:00Z');
  assert.equal(booking.holdExpired, false);
  assert.ok(booking.holdExpiresAtLabel);
  assert.equal(pickBooking({ appointmentId: 'a2', status: 'Booked' }).holdExpiresAt, null);
});

test('FR-068: hold countdown, expiry by time or server flag, and no hold for other statuses', () => {
  const { holdView, isHoldExpired, HOLD_MINUTES, HOLD_EXPIRED_MESSAGE } = require('./appointmentBookingUi');
  assert.equal(HOLD_MINUTES, 30);
  const ends = Date.parse('2026-12-13T12:30:00Z');
  const hold = { status: 'PendingDeposit', holdExpiresAt: '2026-12-13T12:30:00Z', holdExpiresAtLabel: '12:30' };

  const open = holdView(hold, ends - 25 * 60000);
  assert.equal(open.expired, false);
  assert.equal(open.minutesLeft, 25);
  assert.match(open.title, /within 25 minutes \(until 12:30\) to confirm/);
  assert.match(open.title, /released for other clients/);
  assert.equal(holdView(hold, ends - 30000).minutesLeft, 1);
  assert.match(holdView(hold, ends - 30000).title, /within 1 minute /);

  assert.equal(isHoldExpired(hold, ends - 1), false);
  assert.equal(isHoldExpired(hold, ends), true);
  assert.equal(holdView(hold, ends).title, HOLD_EXPIRED_MESSAGE);
  assert.equal(isHoldExpired({ ...hold, holdExpired: true }, ends - 60000), true);

  for (const status of ['Booked', 'Cancelled', 'Rescheduled', 'Completed']) {
    assert.equal(holdView({ ...hold, status }, ends + 60000), null, status);
    assert.equal(isHoldExpired({ ...hold, status }, ends + 60000), false, status);
  }
});

test('FR-068: an expired hold cannot be paid and offers booking again', () => {
  const { depositPaymentView, appointmentActions, HOLD_EXPIRED_MESSAGE } = require('./appointmentBookingUi');
  const ends = Date.parse('2026-12-13T12:30:00Z');
  const hold = { status: 'PendingDeposit', holdExpiresAt: '2026-12-13T12:30:00Z' };
  assert.equal(depositPaymentView(hold, ends - 60000).canPay, true);
  const expired = depositPaymentView(hold, ends);
  assert.equal(expired.canPay, false);
  assert.equal(expired.expired, true);
  assert.equal(expired.title, HOLD_EXPIRED_MESSAGE);
  assert.equal(appointmentActions({ ...hold, holdExpired: true }).canPay, false);
  assert.equal(appointmentActions({ status: 'PendingDeposit' }).canPay, true);

  const fsLocal = require('node:fs');
  const pathLocal = require('node:path');
  const read = (file) => fsLocal.readFileSync(pathLocal.join(__dirname, '..', '..', file), 'utf8');
  const pay = read('src/app/appointments/pay.js');
  assert.match(pay, /title="Book again"/);
  assert.match(pay, /payment\.expired/);
  assert.match(pay, /setInterval\(\(\) => setNow\(Date\.now\(\)\), 15000\)/);
  assert.match(pay, /holdView\(booking, now\)/);
  // Real charging is not implemented: the screen still only sends test settlement.
  assert.match(pay, /isolatedTestSettle: true/);
  assert.doesNotMatch(pay, /Provider=IsolatedTest/);
});

test('FR-068: confirmation after the deposit, and hold notices on detail and list screens', () => {
  const { depositConfirmationMessage, holdListLabel } = require('./appointmentBookingUi');
  assert.equal(
    depositConfirmationMessage({ depositLabel: '27.50 USD' }),
    'Appointment confirmed. Your deposit of 27.50 USD was recorded as a test payment. No real money was charged.',
  );
  const ends = Date.parse('2026-12-13T12:30:00Z');
  const hold = { status: 'PendingDeposit', holdExpiresAt: '2026-12-13T12:30:00Z' };
  assert.equal(holdListLabel(hold, ends - 10 * 60000), 'Pay the deposit within 10 min to confirm');
  assert.equal(holdListLabel(hold, ends), 'Reservation expired: deposit not paid in time');
  assert.equal(holdListLabel({ status: 'Booked' }, ends), null);

  const fsLocal = require('node:fs');
  const pathLocal = require('node:path');
  const read = (file) => fsLocal.readFileSync(pathLocal.join(__dirname, '..', '..', file), 'utf8');
  const pay = read('src/app/appointments/pay.js');
  assert.match(pay, /router\.replace\(`\/appointments\/\$\{result\.booking\.appointmentId\}\?confirmed=1`\)/);
  const detail = read('src/app/appointments/[appointmentId].js');
  assert.match(detail, /depositConfirmationMessage\(booking\)/);
  assert.match(detail, /booking\?\.status === 'Booked'/);
  assert.match(detail, /holdView\(booking\)/);
  const list = read('src/app/appointments/index.js');
  assert.match(list, /holdListLabel\(item\)/);
  const api = read('src/api/appointments.js');
  assert.match(api, /FR-068: the hold expired or the appointment changed/);
});
