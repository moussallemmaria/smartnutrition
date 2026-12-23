const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// toSession is ESM in auth.js; validate the source contract instead of importing Metro modules.
const repoRoot = path.resolve(__dirname, '../..');

// Runs the real src/session.js with its three Expo/app imports replaced by in-memory fakes.
function loadSessionModule() {
  const source = fs.readFileSync(path.join(repoRoot, 'src/session.js'), 'utf8');
  const body = source
    .replace(/^import .*;$/gm, '')
    .replace(/^export (async function|function|const) /gm, '$1 ');
  const items = new Map();
  const secureStore = {
    getItemAsync: async (key) => (items.has(key) ? items.get(key) : null),
    setItemAsync: async (key, value) => {
      items.set(key, value);
    },
    deleteItemAsync: async (key) => {
      items.delete(key);
    },
  };
  const cache = { invalidations: 0 };
  const factory = new Function(
    'SecureStore',
    'Platform',
    'invalidateAll',
    `${body}\nreturn { saveSession, loadSession, clearSession, signOutSession, __resetSessionMemoryForTests, SESSION_STORAGE_KEY };`,
  );
  const session = factory(secureStore, { OS: 'ios' }, () => {
    cache.invalidations += 1;
  });
  return { session, items, cache };
}

function storedSession(overrides = {}) {
  return {
    accessToken: 'access-token-user-a',
    refreshToken: 'refresh-token-user-a',
    expiresIn: 3600,
    user: { id: 'user-a', email: 'a@example.test' },
    ...overrides,
  };
}

test('FR-001 sign out removes the stored session before revoking it remotely', async () => {
  const { session, items, cache } = loadSessionModule();
  await session.saveSession(storedSession());
  assert.equal(items.has(session.SESSION_STORAGE_KEY), true);
  const before = cache.invalidations;

  let storedDuringRevoke = null;
  let revokeArgs = null;
  const result = await session.signOutSession({
    signOutRequest: async (args) => {
      revokeArgs = args;
      storedDuringRevoke = items.has(session.SESSION_STORAGE_KEY);
      return { ok: true, remoteRevoked: true };
    },
  });

  assert.deepEqual(revokeArgs, { accessToken: 'access-token-user-a', refreshToken: 'refresh-token-user-a' });
  assert.equal(storedDuringRevoke, false);
  assert.deepEqual(result, { ok: true, remoteRevoked: true });
  assert.equal(items.has(session.SESSION_STORAGE_KEY), false);
  assert.ok(cache.invalidations > before, 'cached account reads are dropped on sign out');
  session.__resetSessionMemoryForTests();
  assert.equal(await session.loadSession(), null);
});

test('FR-001 sign out still signs the device out when the server cannot be reached', async () => {
  const { session, items } = loadSessionModule();
  await session.saveSession(storedSession());

  const offline = await session.signOutSession({
    signOutRequest: async () => {
      throw new Error('Network request failed');
    },
  });

  assert.deepEqual(offline, { ok: false, remoteRevoked: false });
  assert.equal(items.has(session.SESSION_STORAGE_KEY), false);
  assert.equal(await session.loadSession(), null);
});

test('FR-001 sign out with no session does not call the server', async () => {
  const { session } = loadSessionModule();
  let called = false;
  const result = await session.signOutSession({
    signOutRequest: async () => {
      called = true;
      return { ok: true, remoteRevoked: true };
    },
  });
  assert.equal(called, false);
  assert.deepEqual(result, { ok: true, remoteRevoked: false, missingAccessToken: true });
});

test('FR-001 a revoked refresh token sends the user back to sign in', async () => {
  const { session, items } = loadSessionModule();
  // Near expiry, so loadSession tries to renew with the (revoked) refresh token.
  await session.saveSession(storedSession({ expiresAt: Date.now() + 30 * 1000 }));
  session.__resetSessionMemoryForTests();

  const loaded = await session.loadSession({
    refreshSessionRequest: async () => ({ ok: false, unauthorized: true }),
  });

  assert.equal(loaded, null);
  assert.equal(items.has(session.SESSION_STORAGE_KEY), false);
});

test('FR-001 signing in as another account after sign out leaves nothing from the first one', async () => {
  const { session } = loadSessionModule();
  await session.saveSession(storedSession());
  await session.signOutSession({ signOutRequest: async () => ({ ok: true, remoteRevoked: true }) });

  await session.saveSession(storedSession({
    accessToken: 'access-token-user-b',
    refreshToken: 'refresh-token-user-b',
    user: { id: 'user-b', email: 'b@example.test' },
  }));
  session.__resetSessionMemoryForTests();
  const loaded = await session.loadSession();

  assert.equal(loaded.accessToken, 'access-token-user-b');
  assert.equal(loaded.refreshToken, 'refresh-token-user-b');
  assert.equal(loaded.user.id, 'user-b');
});

test('FR-001 Profile sign-out button clears the session, then leaves the signed-in area', () => {
  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(
    profile,
    /const signOut = useCallback\(async \(expired = false\) => \{\s*await signOutSession\(\);\s*router\.replace\(expired \? '\/sign-in\?expired=1' : '\/welcome'\);/,
  );
  assert.match(profile, /accessibilityLabel="Sign out"[\s\S]*?>Sign out<\/Text>/);
  assert.match(profile, /onPress=\{\(\) => signOut\(false\)\}/);
  // Every Profile state shows the button in the header.
  assert.ok((profile.match(/right=\{signOutButton\}/g) || []).length >= 5);
});

test('session persistence stores refresh token and supports sign-out revoke', () => {
  const sessionSource = fs.readFileSync(path.join(repoRoot, 'src/session.js'), 'utf8');
  assert.match(sessionSource, /refreshToken/);
  assert.match(sessionSource, /signOutSession/);
  assert.match(sessionSource, /refreshSession/);
  assert.match(sessionSource, /SecureStore/);
  assert.match(sessionSource, /sessionStorage/);
  assert.equal(/console\.log\(.*token/i.test(sessionSource), false);
});

test('auth toSession keeps refresh token fields from API responses', () => {
  const authSource = fs.readFileSync(path.join(repoRoot, 'src/api/auth.js'), 'utf8');
  assert.match(authSource, /refreshToken:\s*body\?\.refreshToken/);
  assert.match(authSource, /export async function refreshSession/);
  assert.match(authSource, /export async function revokeSession/);
  assert.match(authSource, /accessToken/);
  assert.match(authSource, /export async function exchangeOAuthCode/);
  assert.match(authSource, /export async function startOAuthLink/);
  assert.match(authSource, /export async function fetchOAuthReadiness/);
});

test('profile uses signOutSession and exposes manual linking and unlink UI', () => {
  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(profile, /signOutSession/);
  assert.match(profile, /Sign-in methods/);
  assert.match(profile, /mode=\"link\"|mode='link'/);
  assert.match(profile, /never merges accounts/i);
  assert.match(profile, /fetchAuthIdentities/);
  assert.match(profile, /unlinkAuthIdentity/);
  assert.match(profile, /canUnlinkIdentity/);
  assert.match(profile, /automatically by Supabase/i);
});

test('backend auth controller exposes oauth exchange link start readiness identities', () => {
  const controller = fs.readFileSync(path.join(repoRoot, 'Controllers/AuthController.cs'), 'utf8');
  assert.match(controller, /oauth\/exchange/);
  assert.match(controller, /oauth\/link\/start/);
  assert.match(controller, /oauth\/readiness/);
  assert.match(controller, /HttpPost\(\"refresh\"\)/);
  assert.match(controller, /HttpGet\(\"identities\"\)/);
  assert.match(controller, /UnlinkIdentity/);
  assert.match(controller, /never merges accounts|never silent merges/i);
});
