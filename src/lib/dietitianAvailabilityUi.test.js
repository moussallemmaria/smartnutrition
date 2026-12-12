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
  buildAvailabilityPayload,
  defaultAvailabilityWindow,
  describeAvailabilityWindow,
  formatDateLabel,
  formatTimeLabel,
  from12Hour,
  localPartsToIso,
  partsFromInstant,
  shiftEndWithStart,
  to12Hour,
  validateAvailabilityWindow,
  withDate,
  withTime,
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
  assert.match(editScreen, /validateAvailabilityWindow/);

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

// ---- Date/time pickers (Add availability). Local wall-clock parts → one conversion to UTC. ----

// Node re-reads TZ when it changes, so each case runs in the time zone a phone would have.
function inTimeZone(zone, fn) {
  const previous = process.env.TZ;
  process.env.TZ = zone;
  try {
    return fn();
  } finally {
    if (previous === undefined) delete process.env.TZ;
    else process.env.TZ = previous;
  }
}

const parts = (year, month, day, hour, minute) => ({ year, month, day, hour, minute });

test('reported bug: 9:51 typed at 8:39 PM in Beirut meant 9:51 AM, so it was correctly in the past', () => {
  inTimeZone('Asia/Beirut', () => {
    const now = new Date(2026, 11, 12, 20, 39);
    const morning = parts(2026, 12, 12, 9, 51);
    const errors = validateAvailabilityWindow({
      start: morning,
      end: parts(2026, 12, 12, 10, 51),
      mode: 'Online',
      now,
    });
    assert.match(errors.startsAt, /Sat, Dec 12, 2026 at 9:51 AM has already passed/);

    // With the 12-hour picker the intended 9:51 PM is unambiguous and valid.
    const evening = parts(2026, 12, 12, from12Hour(9, 'PM'), 51);
    const end = parts(2026, 12, 12, from12Hour(10, 'PM'), 51);
    assert.deepEqual(validateAvailabilityWindow({ start: evening, end, mode: 'Online', now }), {});
    assert.deepEqual(buildAvailabilityPayload({ start: evening, end, mode: 'Online' }), {
      startsAt: '2026-12-12T19:51:00.000Z',
      endsAt: '2026-12-12T20:51:00.000Z',
      mode: 'Online',
    });
  });
});

test('AM/PM conversion and 12-hour labels', () => {
  assert.equal(from12Hour(12, 'AM'), 0);
  assert.equal(from12Hour(1, 'AM'), 1);
  assert.equal(from12Hour(11, 'AM'), 11);
  assert.equal(from12Hour(12, 'PM'), 12);
  assert.equal(from12Hour(9, 'pm'), 21);
  assert.equal(from12Hour(11, 'PM'), 23);
  for (const [hour, meridiem] of [[0, 'AM'], [13, 'PM'], [9, 'XM'], [9, null]]) {
    assert.equal(from12Hour(hour, meridiem), null);
  }
  assert.deepEqual(to12Hour(0), { hour: 12, meridiem: 'AM' });
  assert.deepEqual(to12Hour(12), { hour: 12, meridiem: 'PM' });
  assert.deepEqual(to12Hour(21), { hour: 9, meridiem: 'PM' });
  for (let h = 0; h < 24; h += 1) {
    const { hour, meridiem } = to12Hour(h);
    assert.equal(from12Hour(hour, meridiem), h);
  }
  assert.equal(formatTimeLabel(parts(2026, 12, 12, 21, 30)), '9:30 PM');
  assert.equal(formatTimeLabel(parts(2026, 12, 12, 10, 0)), '10:00 AM');
  assert.equal(formatTimeLabel(parts(2026, 12, 12, 0, 5)), '12:05 AM');
  assert.equal(formatDateLabel(parts(2026, 12, 12, 0, 0)), 'Sat, Dec 12, 2026');
});

test('the same local selection maps to the correct instant in different device time zones', () => {
  const evening = parts(2026, 12, 12, 21, 30);
  const expected = {
    UTC: '2026-12-12T21:30:00.000Z',
    'Asia/Beirut': '2026-12-12T19:30:00.000Z',
    'America/New_York': '2026-12-13T02:30:00.000Z',
    'Asia/Kolkata': '2026-12-12T16:00:00.000Z',
    'Pacific/Auckland': '2026-12-12T08:30:00.000Z',
  };
  for (const [zone, iso] of Object.entries(expected)) {
    inTimeZone(zone, () => {
      assert.equal(localPartsToIso(evening), iso, zone);
      // Round trip for editing: the stored instant shows the same wall-clock time again.
      assert.deepEqual(partsFromInstant(iso), evening, zone);
      // Converted once: converting the instant's parts again gives the same instant (no drift).
      assert.equal(localPartsToIso(partsFromInstant(iso)), iso, zone);
    });
  }
});

test('stored instants with an offset are shown in the device time zone', () => {
  inTimeZone('Asia/Beirut', () => {
    assert.deepEqual(partsFromInstant('2026-12-12T19:51:00+00:00'), parts(2026, 12, 12, 21, 51));
    assert.deepEqual(partsFromInstant('2026-12-12T21:51:00+02:00'), parts(2026, 12, 12, 21, 51));
    assert.equal(partsFromInstant('not a date'), null);
    assert.equal(partsFromInstant(null), null);
  });
});

test('windows crossing midnight and the new year are valid and keep their length', () => {
  inTimeZone('Asia/Beirut', () => {
    const now = new Date(2026, 11, 31, 20, 0);
    const start = parts(2026, 12, 31, 23, 30);
    const end = shiftEndWithStart(parts(2026, 12, 31, 20, 0), start, parts(2026, 12, 31, 21, 0));
    assert.deepEqual(end, parts(2027, 1, 1, 0, 30));
    assert.deepEqual(validateAvailabilityWindow({ start, end, mode: 'InPerson', now }), {});
    assert.equal(describeAvailabilityWindow(start, end), '1 h · ends Fri, Jan 1, 2027');
    const payload = buildAvailabilityPayload({ start, end, mode: 'InPerson' });
    assert.equal(payload.startsAt, '2026-12-31T21:30:00.000Z');
    assert.equal(payload.endsAt, '2026-12-31T22:30:00.000Z');
  });
});

test('default window starts on the next half hour at least 15 minutes ahead', () => {
  inTimeZone('Asia/Beirut', () => {
    assert.deepEqual(defaultAvailabilityWindow(new Date(2026, 11, 12, 20, 39)), {
      start: parts(2026, 12, 12, 21, 0),
      end: parts(2026, 12, 12, 22, 0),
    });
    assert.deepEqual(defaultAvailabilityWindow(new Date(2026, 11, 12, 20, 10)), {
      start: parts(2026, 12, 12, 20, 30),
      end: parts(2026, 12, 12, 21, 30),
    });
    // Late evening: rolls into the next day.
    assert.deepEqual(defaultAvailabilityWindow(new Date(2026, 11, 12, 23, 50)), {
      start: parts(2026, 12, 13, 0, 30),
      end: parts(2026, 12, 13, 1, 30),
    });
  });
});

test('past, equal and inverted times are rejected with clear messages', () => {
  inTimeZone('Asia/Beirut', () => {
    const now = new Date(2026, 11, 12, 20, 39);
    const startingNow = validateAvailabilityWindow({
      start: parts(2026, 12, 12, 20, 39),
      end: parts(2026, 12, 12, 21, 39),
      mode: 'Online',
      now,
    });
    assert.match(startingNow.startsAt, /already passed/);
    const yesterday = validateAvailabilityWindow({
      start: parts(2026, 12, 11, 21, 0),
      end: parts(2026, 12, 11, 22, 0),
      mode: 'Online',
      now,
    });
    assert.match(yesterday.startsAt, /already passed/);
    const equal = validateAvailabilityWindow({
      start: parts(2026, 12, 13, 9, 0),
      end: parts(2026, 12, 13, 9, 0),
      mode: 'Online',
      now,
    });
    assert.equal(equal.endsAt, 'The end must be after the start.');
    const inverted = validateAvailabilityWindow({
      start: parts(2026, 12, 13, 10, 0),
      end: parts(2026, 12, 13, 9, 0),
      mode: 'Online',
      now,
    });
    assert.equal(inverted.endsAt, 'The end must be after the start.');
    assert.ok(validateAvailabilityWindow({ start: null, end: null, mode: 'Online', now }).startsAt);
    assert.ok(
      validateAvailabilityWindow({
        start: parts(2026, 12, 13, 9, 0),
        end: parts(2026, 12, 13, 10, 0),
        mode: 'Phone',
        now,
      }).mode,
    );
  });
});

test('a time skipped by a daylight-saving change is rejected, not silently moved', () => {
  inTimeZone('America/New_York', () => {
    const now = new Date(2027, 0, 1, 9, 0);
    // 2027-03-14 02:30 does not exist in New York (clocks jump from 02:00 to 03:00).
    const errors = validateAvailabilityWindow({
      start: parts(2027, 3, 14, 2, 30),
      end: parts(2027, 3, 14, 4, 0),
      mode: 'Online',
      now,
    });
    assert.match(errors.startsAt, /does not exist/);
    assert.equal(localPartsToIso(parts(2027, 3, 14, 2, 30)), null);
    assert.equal(localPartsToIso(parts(2027, 2, 30, 9, 0)), null);
  });
});

test('picker results update only the date or only the time', () => {
  inTimeZone('Asia/Beirut', () => {
    const selected = parts(2026, 12, 12, 21, 0);
    assert.deepEqual(withDate(selected, new Date(2026, 11, 20, 7, 15)), parts(2026, 12, 20, 21, 0));
    assert.deepEqual(withTime(selected, new Date(2027, 0, 3, 9, 45)), parts(2026, 12, 12, 9, 45));
    assert.deepEqual(withDate(selected, new Date('invalid')), selected);
  });
});

test('payload keeps the API contract: absolute UTC instants plus mode', () => {
  inTimeZone('Asia/Kolkata', () => {
    const payload = buildAvailabilityPayload({
      start: parts(2026, 12, 14, 9, 0),
      end: parts(2026, 12, 14, 10, 30),
      mode: 'Either',
    });
    assert.deepEqual(Object.keys(payload).sort(), ['endsAt', 'mode', 'startsAt']);
    assert.match(payload.startsAt, /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:00\.000Z$/);
    assert.equal(payload.startsAt, '2026-12-14T03:30:00.000Z');
    assert.equal(payload.endsAt, '2026-12-14T05:00:00.000Z');
  });
});

test('edit screen uses native date and 12-hour time pickers, no typed date text', () => {
  const editScreen = fs.readFileSync(path.join(repoRoot, 'src/app/availability/edit.js'), 'utf8');
  assert.match(editScreen, /@react-native-community\/datetimepicker/);
  assert.match(editScreen, /is24Hour=\{false\}/);
  assert.match(editScreen, /minimumDate=/);
  assert.match(editScreen, /buildAvailabilityPayload\(\{ start, end, mode \}\)/);
  assert.doesNotMatch(editScreen, /TextInput/);
  assert.doesNotMatch(editScreen, /YYYY-MM-DDTHH:MM/);
  assert.doesNotMatch(editScreen, /new Date\(String\(/);
});
