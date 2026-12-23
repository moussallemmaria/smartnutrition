const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  activeFilterCount,
  buildQuery,
  describeAvailability,
  displayName,
  formatModes,
  formatPrice,
  formatSlotMode,
  pickProfile,
  pickSearch,
} = require('./dietitianUi');

const rana = {
  dietitianId: 'd1',
  name: ' Dr. Rana Haddad ',
  specialization: 'Diabetes nutrition',
  languages: ['Arabic', 'English', ''],
  consultationPrice: 40,
  consultationCurrency: 'USD',
  clinicName: 'Beirut Wellness Clinic',
  offersOnline: true,
  offersInPerson: false,
  nextAvailableAt: '2026-12-07T08:00:00Z',
  openSlotsNextTwoWeeks: 2,
};

test('search results and filter choices are mapped safely', () => {
  const result = pickSearch({
    dietitians: [rana, { name: 'no id' }],
    totalVerified: 2,
    filters: { specialties: ['Diabetes nutrition'], languages: ['Arabic'], currencies: ['USD'], clinics: [{ clinicId: 'c1', name: 'Clinic' }, { name: 'bad' }] },
    notes: ['Hello', ''],
  });
  assert.equal(result.dietitians.length, 1);
  assert.equal(result.dietitians[0].name, 'Dr. Rana Haddad');
  assert.deepEqual(result.dietitians[0].languages, ['Arabic', 'English']);
  assert.equal(result.filters.clinics.length, 1);
  assert.deepEqual(result.notes, ['Hello']);
  assert.equal(pickSearch(null).dietitians.length, 0);
});

test('profile mapping keeps only valid open times', () => {
  const profile = pickProfile({
    dietitian: rana,
    clinicAddress: 'Hamra',
    upcomingAvailability: [{ availabilityId: 'a1', startsAt: '2026-12-07T08:00:00Z', mode: 'Online' }, { startsAt: 'x' }],
  });
  assert.equal(profile.upcomingAvailability.length, 1);
  assert.equal(profile.clinicAddress, 'Hamra');
  assert.equal(pickProfile({}), null);
});

test('names fall back to the specialty, never to an invented name', () => {
  assert.equal(displayName({ name: 'Karim Saleh' }), 'Karim Saleh');
  assert.equal(displayName({ name: null, specialization: 'Sports nutrition' }), 'Sports nutrition dietitian');
  assert.equal(displayName({}), 'Dietitian');
});

test('price, visit types and availability read naturally', () => {
  assert.equal(formatPrice({ consultationPrice: 40, consultationCurrency: 'USD' }), '40 USD per consultation');
  assert.equal(formatPrice({ consultationPrice: 2000000, consultationCurrency: 'LBP' }), '2,000,000 LBP per consultation');
  assert.equal(formatPrice({ consultationPrice: null }), 'Price not published');
  assert.equal(formatModes({ offersOnline: true, offersInPerson: true }), 'Online · In person');
  assert.equal(formatModes({}), 'Visit type not set');
  assert.equal(formatSlotMode('InPerson'), 'In person');
  assert.equal(formatSlotMode('Either'), 'Online or in person');
  assert.match(describeAvailability(rana, new Date('2026-12-06T08:00:00Z')), /2 open times in 2 weeks/);
  assert.equal(describeAvailability({ nextAvailableAt: null }), 'No free open times in the next 2 weeks');
});

test('query string includes only set filters and price only with a currency', () => {
  assert.equal(buildQuery({}), '');
  assert.equal(buildQuery({ language: 'Arabic', mode: 'Online' }), '?language=Arabic&mode=Online');
  assert.equal(buildQuery({ maxPrice: 50 }), '');
  assert.equal(buildQuery({ maxPrice: 50, currency: 'USD' }), '?maxPrice=50&currency=USD');
  assert.equal(buildQuery({ specialty: 'Sports & fitness' }), '?specialty=Sports%20%26%20fitness');
  assert.equal(activeFilterCount({ language: 'Arabic', mode: null, availableWithinDays: 7 }), 2);
});

test('compact labels for the dietitian list', () => {
  const { initialsOf, shortPrice, nextDay } = require('./dietitianUi');
  assert.equal(initialsOf({ dietitianId: 'd', name: 'Rana El Khoury' }), 'RK');
  assert.equal(initialsOf({ dietitianId: 'd', name: null, specialization: 'Sports nutrition' }), 'SD');
  assert.equal(shortPrice({ consultationPrice: 40, consultationCurrency: 'USD' }), '40 USD');
  assert.equal(shortPrice({ consultationPrice: null, consultationCurrency: 'USD' }), null);
  const now = new Date(2026, 11, 20, 9, 0);
  assert.equal(nextDay({ nextAvailableAt: new Date(2026, 11, 21, 19, 0).toISOString() }, now), 'Tomorrow');
  assert.equal(nextDay({ nextAvailableAt: null }, now), null);
});
