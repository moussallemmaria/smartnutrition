const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  deletionConfirmationMethod,
  tokenSubject,
  sessionUserId,
  confirmAndRequestDeletion,
} = require('./deletionReauth.js');
const { buildAuthorizeUrl } = require('./oauthProviders.js');

const USER = '11111111-2222-3333-4444-555555555555';
const OTHER = '99999999-8888-7777-6666-555555555555';

function fakeToken(sub, tag = 'fresh') {
  const part = (value) => Buffer.from(JSON.stringify(value)).toString('base64url');
  return `${part({ alg: 'HS256' })}.${part({ sub, tag })}.sig`;
}

function freshSession(userId, tag = 'fresh') {
  return { accessToken: fakeToken(userId, tag), refreshToken: `r-${tag}`, user: { id: userId } };
}

// Records every call so a test can prove what did not happen.
function fakeDeps(overrides = {}) {
  const calls = { signIn: [], google: [], revoke: [], save: [], request: [] };
  const deps = {
    signIn: async (args) => {
      calls.signIn.push(args);
      return { ok: true, session: freshSession(USER, 'password') };
    },
    reauthenticateWithGoogle: async (args) => {
      calls.google.push(args);
      return { ok: true, session: freshSession(USER, 'google') };
    },
    revokeSession: async (args) => {
      calls.revoke.push(args);
    },
    saveSession: async (session) => {
      calls.save.push(session);
    },
    requestDeletion: async (token) => {
      calls.request.push(token);
      return { ok: true, request: { status: 'Pending' } };
    },
    ...overrides,
  };
  // Wrap overrides so they are still recorded.
  for (const [name, key] of [
    ['signIn', 'signIn'],
    ['reauthenticateWithGoogle', 'google'],
    ['saveSession', 'save'],
    ['requestDeletion', 'request'],
  ]) {
    if (overrides[name]) {
      const inner = overrides[name];
      deps[name] = async (args) => {
        calls[key].push(args);
        return inner(args);
      };
    }
  }
  return { deps, calls };
}

test('the confirmation method follows the account sign-in methods', () => {
  assert.equal(deletionConfirmationMethod([{ provider: 'google' }]), 'google');
  assert.equal(deletionConfirmationMethod([{ provider: 'email' }]), 'password');
  assert.equal(deletionConfirmationMethod([{ provider: 'email' }, { provider: 'Google' }]), 'password');
  // Unknown identities keep the original password dialog.
  assert.equal(deletionConfirmationMethod([]), 'password');
  assert.equal(deletionConfirmationMethod(null), 'password');
});

test('Google re-authentication success sends one request with the fresh Google token', async () => {
  const { deps, calls } = fakeDeps();
  const outcome = await confirmAndRequestDeletion({
    method: 'google',
    email: 'user@example.test',
    password: '',
    expectedUserId: USER,
    deps,
  });

  assert.equal(outcome.ok, true);
  assert.equal(outcome.requested, true);
  assert.deepEqual(calls.google, [{ expectedUserId: USER }]);
  assert.equal(calls.signIn.length, 0, 'no password sign-in for a Google account');
  assert.equal(calls.save.length, 1);
  assert.deepEqual(calls.request, [fakeToken(USER, 'google')]);
});

test('Google cancellation creates no deletion request', async () => {
  const { deps, calls } = fakeDeps({
    reauthenticateWithGoogle: async () => ({ ok: false, cancelled: true, title: 'Google confirmation was cancelled.' }),
  });
  const outcome = await confirmAndRequestDeletion({ method: 'google', expectedUserId: USER, deps });

  assert.equal(outcome.ok, false);
  assert.equal(outcome.cancelled, true);
  assert.equal(outcome.requested, false);
  assert.match(outcome.notice.title, /cancelled\. No deletion request was made\./);
  assert.equal(calls.request.length, 0);
  assert.equal(calls.save.length, 0);
});

test('Google failure or a thrown error creates no deletion request', async () => {
  for (const reauth of [
    async () => ({ ok: false, cancelled: false, title: 'Provider sign-in could not be completed.' }),
    async () => ({ ok: true, session: null }),
    async () => {
      throw new Error('browser crashed');
    },
  ]) {
    const { deps, calls } = fakeDeps({ reauthenticateWithGoogle: reauth });
    const outcome = await confirmAndRequestDeletion({ method: 'google', expectedUserId: USER, deps });
    assert.equal(outcome.requested, false);
    assert.equal(outcome.notice.kind, 'danger');
    assert.match(outcome.notice.title, /No deletion request was made\./);
    assert.equal(calls.request.length, 0);
    assert.equal(calls.save.length, 0);
  }
});

test('a Google sign-in for a different account is revoked and never used', async () => {
  const { deps, calls } = fakeDeps({
    reauthenticateWithGoogle: async () => ({ ok: true, session: freshSession(OTHER, 'other') }),
  });
  const outcome = await confirmAndRequestDeletion({ method: 'google', expectedUserId: USER, deps });

  assert.equal(outcome.requested, false);
  assert.match(outcome.notice.title, /different account/);
  assert.equal(calls.revoke.length, 1);
  assert.equal(calls.revoke[0].accessToken, fakeToken(OTHER, 'other'));
  assert.equal(calls.save.length, 0, 'the foreign session is not saved');
  assert.equal(calls.request.length, 0);
});

test('nothing is attempted without the signed-in user id', async () => {
  const { deps, calls } = fakeDeps();
  for (const method of ['google', 'password']) {
    const outcome = await confirmAndRequestDeletion({ method, password: 'x', expectedUserId: null, deps });
    assert.equal(outcome.requested, false);
  }
  assert.equal(calls.google.length + calls.signIn.length + calls.request.length, 0);
});

test('the email/password flow still signs in again and then requests deletion', async () => {
  const { deps, calls } = fakeDeps();
  const outcome = await confirmAndRequestDeletion({
    method: 'password',
    email: 'user@example.test',
    password: 'correct-horse',
    expectedUserId: USER,
    deps,
  });

  assert.equal(outcome.requested, true);
  assert.deepEqual(calls.signIn, [{ email: 'user@example.test', password: 'correct-horse' }]);
  assert.equal(calls.google.length, 0);
  assert.deepEqual(calls.request, [fakeToken(USER, 'password')]);
});

test('a wrong or empty password creates no deletion request', async () => {
  const wrong = fakeDeps({
    signIn: async () => ({ ok: false, kind: 'danger', title: 'Email or password is incorrect.' }),
  });
  const outcome = await confirmAndRequestDeletion({
    method: 'password',
    email: 'user@example.test',
    password: 'wrong',
    expectedUserId: USER,
    deps: wrong.deps,
  });
  assert.equal(outcome.requested, false);
  assert.equal(outcome.notice.title, 'Email or password is incorrect.');
  assert.equal(wrong.calls.request.length, 0);

  const empty = fakeDeps();
  const none = await confirmAndRequestDeletion({
    method: 'password',
    email: 'user@example.test',
    password: '',
    expectedUserId: USER,
    deps: empty.deps,
  });
  assert.equal(none.requested, false);
  assert.equal(empty.calls.signIn.length, 0);
  assert.equal(empty.calls.request.length, 0);
});

test('a server refusal is passed back unchanged', async () => {
  const { deps } = fakeDeps({
    requestDeletion: async () => ({ ok: false, status: 401, title: 'Sign in again to confirm account deletion.' }),
  });
  const outcome = await confirmAndRequestDeletion({ method: 'google', expectedUserId: USER, deps });
  assert.equal(outcome.ok, false);
  assert.equal(outcome.requested, false);
  assert.equal(outcome.result.status, 401);
});

test('the user id comes from the session, or from the token subject', () => {
  assert.equal(tokenSubject(fakeToken(USER)), USER);
  assert.equal(tokenSubject('not-a-jwt'), null);
  assert.equal(sessionUserId({ user: { id: USER } }), USER);
  assert.equal(sessionUserId({ accessToken: fakeToken(OTHER), user: null }), OTHER);
});

test('only re-authentication asks Google for the account chooser', () => {
  const base = {
    projectUrl: 'https://project.example',
    provider: 'google',
    redirectUri: 'smartnutrition://auth/callback',
    codeChallenge: 'challenge',
    state: 'state',
  };
  assert.equal(new URL(buildAuthorizeUrl(base)).searchParams.get('prompt'), null);
  assert.equal(
    new URL(buildAuthorizeUrl({ ...base, prompt: 'select_account' })).searchParams.get('prompt'),
    'select_account',
  );
  assert.equal(new URL(buildAuthorizeUrl({ ...base, prompt: 'none' })).searchParams.get('prompt'), null);
});

test('the app wiring uses the existing PKCE flow and never asks a Google user for a password', () => {
  const read = (rel) => fs.readFileSync(path.join(__dirname, rel), 'utf8');
  const client = read('oauthClient.js');
  assert.match(client, /export async function runOAuthReauthentication/);
  assert.match(client, /mode: 'reauth'/);
  assert.match(client, /prompt: 'select_account'/);
  // The exchanged session must belong to the same user, as for linking.
  assert.match(client, /pending\.mode === 'link' \|\| pending\.mode === 'reauth'\) && pending\.expectedUserId/);

  const profile = read('../app/profile/index.js');
  assert.match(profile, /confirmAndRequestDeletion\(/);
  assert.match(profile, /runOAuthReauthentication\(\{ provider: 'google', expectedUserId \}\)/);
  assert.match(profile, /deletionInFlight\.current\) return;/);
  // The password field is only rendered in the non-Google branch.
  assert.match(profile, /\{google \? \([\s\S]*?\) : \([\s\S]*?label="Password"/);

  const callback = read('../app/auth/callback.js');
  assert.match(callback, /mode === 'reauth'/);
});
