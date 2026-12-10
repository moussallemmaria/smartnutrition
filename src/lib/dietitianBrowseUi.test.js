const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  pickDietitianList,
  pickDietitianProfile,
  describeDietitianBrowseState,
  selectionLabel,
} = require('./dietitianBrowseUi');
const {
  getSelectedDietitian,
  setSelectedDietitian,
  clearSelectedDietitian,
} = require('./dietitianSelection');

const repoRoot = path.resolve(__dirname, '../..');

test('pick list maps public fields and omits incomplete prices', () => {
  const { items } = pickDietitianList({
    items: [
      {
        dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        fullName: 'Dr Example',
        specialization: 'Sports Nutrition',
        languages: ['English', 'Arabic'],
        consultationPrice: 50,
        consultationCurrency: 'USD',
        offersOnline: true,
        offersInPerson: false,
        clinicName: 'Beirut Wellness',
        hasOpenAvailability: true,
      },
      {
        dietitianId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        specialization: 'Clinical',
        languages: [],
        consultationPrice: 10,
        consultationCurrency: null,
        offersOnline: false,
        offersInPerson: true,
        hasOpenAvailability: false,
      },
    ],
  });
  assert.equal(items.length, 2);
  assert.equal(items[0].displayName, 'Dr Example');
  assert.equal(items[0].priceLabel, '50 USD');
  assert.equal(items[0].modesLabel, 'Online');
  assert.equal(items[1].priceLabel, null);
  assert.equal(items[1].displayName, 'Clinical');
});

test('profile pick includes upcoming availability windows', () => {
  const profile = pickDietitianProfile({
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    fullName: 'Dr Example',
    verificationStatus: 'Verified',
    languages: ['English'],
    offersOnline: true,
    offersInPerson: true,
    upcomingAvailability: [
      { startsAt: '2026-12-09T10:00:00Z', endsAt: '2026-12-09T11:00:00Z', mode: 'Online' },
    ],
  });
  assert.equal(profile.upcomingAvailability.length, 1);
  assert.equal(profile.modesLabel, 'Online · In person');
});

test('profile empty upcoming availability stays empty without fabricating slots', () => {
  const profile = pickDietitianProfile({
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    fullName: 'Dr Example',
    verificationStatus: 'Verified',
    languages: ['English'],
    offersOnline: true,
    offersInPerson: true,
    upcomingAvailability: [],
  });
  assert.equal(profile.upcomingAvailability.length, 0);
});

test('browse state covers loading empty error and ready', () => {
  assert.equal(describeDietitianBrowseState({ loading: true }).kind, 'loading');
  assert.equal(
    describeDietitianBrowseState({ error: { title: 'Nope' } }).kind,
    'error',
  );
  assert.equal(describeDietitianBrowseState({ items: [] }).kind, 'empty');
  assert.equal(
    describeDietitianBrowseState({ items: [], query: { specialty: 'Sports' } }).title.includes('filters'),
    true,
  );
  assert.equal(
    describeDietitianBrowseState({
      items: [{ dietitianId: '1', displayName: 'A' }],
    }).kind,
    'ready',
  );
});

test('temporary selection can be set changed and cleared without booking wording', () => {
  clearSelectedDietitian();
  assert.equal(getSelectedDietitian(), null);
  setSelectedDietitian({
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    fullName: 'First',
  });
  assert.equal(getSelectedDietitian().fullName, 'First');
  setSelectedDietitian({
    dietitianId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    specialization: 'Sports',
  });
  assert.equal(selectionLabel(getSelectedDietitian()), 'Sports');
  clearSelectedDietitian();
  assert.equal(getSelectedDietitian(), null);
});

test('empty browse state distinguishes catalog gap from filter misses', () => {
  const catalog = describeDietitianBrowseState({
    items: [],
    query: {},
    totalVerified: 0,
  });
  assert.equal(catalog.kind, 'empty');
  assert.equal(catalog.catalogEmpty, true);
  assert.match(catalog.title, /No verified dietitians/i);
  assert.match(catalog.hint || '', /no Verified dietitian profiles/i);

  const filtered = describeDietitianBrowseState({
    items: [],
    query: { specialty: 'Sports' },
    totalVerified: 3,
  });
  assert.equal(filtered.kind, 'empty');
  assert.equal(filtered.catalogEmpty, false);
  assert.match(filtered.title, /match these filters/i);

  const list = pickDietitianList({
    totalVerified: 2,
    items: [
      {
        dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        fullName: 'Verified One',
        offersOnline: true,
        offersInPerson: false,
        languages: ['English'],
      },
    ],
  });
  assert.equal(list.totalVerified, 2);
  assert.equal(list.items.length, 1);
});

test('public display name is preferred over specialty fallback', () => {
  const named = pickDietitianProfile({
    dietitianId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    fullName: 'Maya Haddad',
    specialization: 'Sports Nutrition',
    verificationStatus: 'Verified',
    languages: ['English', 'Arabic'],
    offersOnline: true,
    offersInPerson: true,
    clinicName: 'Saida Clinic',
    consultationPrice: 55,
    consultationCurrency: 'USD',
    upcomingAvailability: [],
  });
  assert.equal(named.displayName, 'Maya Haddad');
  assert.equal(named.priceLabel, '55 USD');
  assert.equal(named.languagesLabel.includes('Arabic'), true);
});

test('screens and API keep temporary selection distinct from booking', () => {
  const browse = fs.readFileSync(path.join(repoRoot, 'src/app/dietitians/index.js'), 'utf8');
  const detail = fs.readFileSync(path.join(repoRoot, 'src/app/dietitians/[dietitianId].js'), 'utf8');
  const api = fs.readFileSync(path.join(repoRoot, 'src/api/dietitians.js'), 'utf8');
  const selection = fs.readFileSync(path.join(repoRoot, 'src/lib/dietitianSelection.js'), 'utf8');
  assert.match(browse, /listDietitians/);
  assert.match(detail, /Select this dietitian/);
  assert.match(detail, /temporary/i);
  assert.match(detail, /Book an appointment/);
  assert.match(detail, /\/appointments\/book/);
  assert.match(api, /\/api\/account\/dietitians/);
  assert.match(selection, /never written to the API/i);
  // Browse list itself still has no booking/payment/assignment language.
  assert.equal(/ClientAssignment|confirm booking|payment/i.test(browse), false);
  assert.equal(/SecureStore|AsyncStorage/.test(selection), false);
});

test('profile entry point exists for Regular User navigation', () => {
  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(profile, /Find a dietitian/);
  assert.match(profile, /\/dietitians/);
});
