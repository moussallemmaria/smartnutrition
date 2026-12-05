const { test } = require('node:test');
const assert = require('node:assert/strict');
const { clearMainAppLockCache, isMainAppLocked, isOpenWhileLocked } = require('./mainAppLock');

test('profile, settings, assessment and auth stay open while locked', () => {
  for (const path of ['/profile', '/profile/edit', '/profile/', '/planning-review', '/nutrition-assessment', '/water-reminders', '/sign-in', '/sign-up', '/welcome', '/', '/profile/edit?returnTo=x']) {
    assert.equal(isOpenWhileLocked(path), true, path);
  }
});

test('every main screen is locked', () => {
  for (const path of ['/home', '/plan', '/grocery', '/restaurants', '/assistant', '/food-photo', '/progress', '/budget', '/favorites', '/weekly-report', '/recipe/abc', '/activity-tracking', '/workout-tracking', '/comparison', '/assessment', '/profileX']) {
    assert.equal(isOpenWhileLocked(path), false, path);
  }
});

test('lock state follows the review status and is cached briefly', async () => {
  clearMainAppLockCache();
  let calls = 0;
  const locked = async () => { calls += 1; return { ok: true, review: { mainAppLocked: true } }; };
  assert.equal(await isMainAppLocked('t1', locked, { now: 1000 }), true);
  assert.equal(await isMainAppLocked('t1', locked, { now: 20000 }), true);
  assert.equal(calls, 1);
  assert.equal(await isMainAppLocked('t1', locked, { now: 40000 }), true);
  assert.equal(calls, 2);
  // A different account is checked separately.
  assert.equal(await isMainAppLocked('t2', async () => ({ ok: true, review: { mainAppLocked: false } }), { now: 40001 }), false);
});

test('clearing the cache unlocks right after the next plan is generated', async () => {
  clearMainAppLockCache();
  let lockedNow = true;
  const status = async () => ({ ok: true, review: { mainAppLocked: lockedNow } });
  assert.equal(await isMainAppLocked('t', status, { now: 1 }), true);
  lockedNow = false;
  assert.equal(await isMainAppLocked('t', status, { now: 2 }), true);
  clearMainAppLockCache();
  assert.equal(await isMainAppLocked('t', status, { now: 3 }), false);
});

test('errors and missing sessions fail open', async () => {
  clearMainAppLockCache();
  assert.equal(await isMainAppLocked('t', async () => { throw new Error('offline'); }, { now: 1 }), false);
  clearMainAppLockCache();
  assert.equal(await isMainAppLocked('t', async () => ({ ok: false }), { now: 1 }), false);
  assert.equal(await isMainAppLocked(null, async () => ({ ok: true, review: { mainAppLocked: true } })), false);
});
