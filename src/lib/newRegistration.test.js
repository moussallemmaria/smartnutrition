// FR-083 (proposed) regression: an email sign-up that returns no session (202) must still lead to the plan choice
// at the first sign-in (iPhone acceptance finding 2026-12-24: the app went straight to Home). Pure marker logic
// with an in-memory store, plus source checks of the sign-up and sign-in screens. No network, payment or AI call.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { NEW_REGISTRATION_KEY, NEW_REGISTRATION_MAX_AGE_MS, createNewRegistrationMarker } = require('./newRegistration');
const { PLAN_CHOICE_ROUTES } = require('./planChoiceUi');
const { AUTH_ROUTES } = require('./authUi');

const appDir = path.join(__dirname, '..', 'app');
const code = (file) =>
  fs.readFileSync(path.join(appDir, file), 'utf8').split('\n').filter((line) => !/^\s*(\/\/|\*|\/\*)/.test(line)).join('\n');

function memoryStore() {
  const items = new Map();
  return {
    items,
    getItemAsync: async (key) => (items.has(key) ? items.get(key) : null),
    setItemAsync: async (key, value) => {
      items.set(key, value);
    },
    deleteItemAsync: async (key) => {
      items.delete(key);
    },
  };
}

// The sign-up and sign-in screens' decisions, driven by the same marker the screens use.
async function afterSignUp(marker, result, email) {
  if (!result.session) await marker.remember(email);
  return result.session ? PLAN_CHOICE_ROUTES.screen : null; // with a session the completion screen offers the choice
}
async function afterEmailSignIn(marker, email) {
  return (await marker.consumeFor(email)) ? PLAN_CHOICE_ROUTES.screen : AUTH_ROUTES.home;
}

test('202 registration -> first sign-in -> plan choice -> next sign-in -> Home (the iPhone path)', async () => {
  const store = memoryStore();
  let clock = Date.parse('2026-12-24T10:00:00Z');
  const marker = createNewRegistrationMarker(store, () => clock);

  assert.equal(await afterSignUp(marker, { ok: true, session: null, requiresEmailConfirmation: true }, 'New.User@Example.test'), null);
  assert.equal(store.items.has(NEW_REGISTRATION_KEY), true);
  const saved = JSON.parse(store.items.get(NEW_REGISTRATION_KEY));
  assert.deepEqual(saved, { email: 'new.user@example.test', savedAt: clock });

  clock += 2 * 60 * 1000; // signs in two minutes later
  assert.equal(await afterEmailSignIn(marker, 'new.user@example.test'), '/choose-plan');
  assert.equal(store.items.has(NEW_REGISTRATION_KEY), false, 'used once');

  clock += 60 * 60 * 1000;
  assert.equal(await afterEmailSignIn(marker, 'new.user@example.test'), AUTH_ROUTES.home);
});

test('a sign-up that returns a session stores no marker and keeps the direct plan choice', async () => {
  const store = memoryStore();
  const marker = createNewRegistrationMarker(store);
  assert.equal(await afterSignUp(marker, { ok: true, session: { accessToken: 'x' } }, 'a@example.test'), '/choose-plan');
  assert.equal(store.items.size, 0);
  assert.equal(await afterEmailSignIn(marker, 'a@example.test'), AUTH_ROUTES.home);
});

test('a marker for another email is ignored and cleared; that sign-in goes Home', async () => {
  const store = memoryStore();
  const marker = createNewRegistrationMarker(store);
  await marker.remember('new@example.test');
  assert.equal(await afterEmailSignIn(marker, 'existing@example.test'), AUTH_ROUTES.home);
  assert.equal(store.items.has(NEW_REGISTRATION_KEY), false);
});

test('an expired, future-dated or unreadable marker is ignored and cleared; no marker goes Home', async () => {
  for (const raw of [
    JSON.stringify({ email: 'new@example.test', savedAt: 0 }),
    JSON.stringify({ email: 'new@example.test', savedAt: Date.parse('2027-01-01T00:00:00Z') }),
    JSON.stringify({ email: '', savedAt: Date.parse('2026-12-24T09:00:00Z') }),
    'not json',
  ]) {
    const store = memoryStore();
    store.items.set(NEW_REGISTRATION_KEY, raw);
    const marker = createNewRegistrationMarker(store, () => Date.parse('2026-12-24T10:00:00Z'));
    assert.equal(await afterEmailSignIn(marker, 'new@example.test'), AUTH_ROUTES.home, raw);
    assert.equal(store.items.has(NEW_REGISTRATION_KEY), false, raw);
  }
  const clock = Date.parse('2026-12-24T10:00:00Z');
  const justInside = memoryStore();
  justInside.items.set(NEW_REGISTRATION_KEY, JSON.stringify({ email: 'n@example.test', savedAt: clock - NEW_REGISTRATION_MAX_AGE_MS + 1 }));
  assert.equal(await afterEmailSignIn(createNewRegistrationMarker(justInside, () => clock), 'n@example.test'), '/choose-plan');
  const justOutside = memoryStore();
  justOutside.items.set(NEW_REGISTRATION_KEY, JSON.stringify({ email: 'n@example.test', savedAt: clock - NEW_REGISTRATION_MAX_AGE_MS }));
  assert.equal(await afterEmailSignIn(createNewRegistrationMarker(justOutside, () => clock), 'n@example.test'), AUTH_ROUTES.home);
  assert.equal(await afterEmailSignIn(createNewRegistrationMarker(memoryStore()), 'anyone@example.test'), AUTH_ROUTES.home);
});

test('storage failures never block sign-in or sign-up', async () => {
  const broken = {
    getItemAsync: async () => {
      throw new Error('locked');
    },
    setItemAsync: async () => {
      throw new Error('locked');
    },
    deleteItemAsync: async () => {
      throw new Error('locked');
    },
  };
  const marker = createNewRegistrationMarker(broken);
  assert.equal(await marker.remember('new@example.test'), false);
  assert.equal(await afterEmailSignIn(marker, 'new@example.test'), AUTH_ROUTES.home);
});

test('the marker holds only the normalized email and time', async () => {
  const store = memoryStore();
  await createNewRegistrationMarker(store, () => 1).remember('  Mixed@Example.TEST ');
  assert.deepEqual(Object.keys(JSON.parse(store.items.get(NEW_REGISTRATION_KEY))).sort(), ['email', 'savedAt']);
});

test('sign-up stores the marker only when no session came back, using the session device storage', () => {
  const signUp = code('sign-up.js');
  assert.match(signUp, /if \(result\.session\) await saveSession\(result\.session\);\s*else await createNewRegistrationMarker\(deviceSecureStore\)\.remember\(values\.email\);/);
  assert.match(signUp, /import \{ deviceSecureStore, saveSession \} from '\.\.\/session';/);
  assert.match(fs.readFileSync(path.join(__dirname, '..', 'session.js'), 'utf8'), /export const deviceSecureStore = store;/);
});

test('email sign-in opens the plan choice only through the marker; Google sign-in still goes Home', () => {
  const signIn = code('sign-in.js');
  const submit = signIn.slice(signIn.indexOf('const submit'), signIn.indexOf('const startOAuth'));
  assert.match(submit, /await saveSession\(result\.session\);\s*const firstSignIn = await createNewRegistrationMarker\(deviceSecureStore\)\.consumeFor\(values\.email\);\s*router\.replace\(firstSignIn \? PLAN_CHOICE_ROUTES\.screen : AUTH_ROUTES\.home\);/);
  const oauth = signIn.slice(signIn.indexOf('const startOAuth'), signIn.indexOf('const startOAuth') + 700);
  assert.match(oauth, /await saveSession\(result\.session\);\s*router\.replace\(AUTH_ROUTES\.home\);/);
  assert.doesNotMatch(oauth, /consumeFor|PLAN_CHOICE_ROUTES|choose-plan/);
  const signUpOauth = code('sign-up.js').slice(code('sign-up.js').indexOf('const startOAuth'), code('sign-up.js').indexOf('const submit'));
  assert.match(signUpOauth, /router\.replace\(AUTH_ROUTES\.home\)/);
  assert.doesNotMatch(signUpOauth, /remember|consumeFor|choose-plan/);
});
