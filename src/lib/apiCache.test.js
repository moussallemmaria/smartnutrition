const test = require('node:test');
const assert = require('node:assert/strict');
const {
  cacheKey,
  getCached,
  setCached,
  invalidate,
  invalidateAll,
  invalidateUserData,
  dedupe,
  peekInflight,
  size,
} = require('./apiCache');

test('dedupe prevents duplicate in-flight loaders and reuses cached success', async () => {
  invalidateAll();
  let calls = 0;
  const key = cacheKey(['sync', 'token-a']);
  const loader = async () => {
    calls += 1;
    await new Promise((resolve) => setTimeout(resolve, 20));
    return { ok: true, value: calls };
  };

  const [first, second] = await Promise.all([dedupe(key, loader), dedupe(key, loader)]);
  assert.equal(calls, 1);
  assert.equal(first.value, 1);
  assert.equal(second.value, 1);
  assert.equal(peekInflight(key), false);

  const third = await dedupe(key, loader);
  assert.equal(calls, 1);
  assert.equal(third.value, 1);
});

test('failed responses are not cached so navigation can retry', async () => {
  invalidateAll();
  const key = cacheKey(['profile', 'token-b']);
  let calls = 0;
  const failed = await dedupe(key, async () => {
    calls += 1;
    return { ok: false, title: 'nope' };
  });
  assert.equal(failed.ok, false);
  assert.equal(getCached(key), undefined);

  const again = await dedupe(key, async () => {
    calls += 1;
    return { ok: true, profile: { dailyBudget: 10 } };
  });
  assert.equal(calls, 2);
  assert.equal(again.ok, true);
  assert.deepEqual(getCached(key), again);
});

test('invalidateUserData clears account-scoped keys without inventing data', () => {
  invalidateAll();
  setCached(cacheKey(['sync', 't']), { ok: true });
  setCached(cacheKey(['meal-plan', 'current', 't']), { ok: true });
  setCached(cacheKey(['budget-access', 't']), { ok: true });
  setCached(cacheKey(['favorites', 't']), { ok: true });
  setCached(cacheKey(['favorite-status', 't', 'm1']), { ok: true });
  setCached(cacheKey(['recipe', 't', 'm1']), { ok: true });
  setCached(cacheKey(['recipe-eligibility', 't', 'm1']), { ok: true });
  setCached(cacheKey(['unrelated']), { ok: true });
  assert.equal(size().entries, 8);

  invalidateUserData();
  assert.equal(getCached(cacheKey(['sync', 't'])), undefined);
  assert.equal(getCached(cacheKey(['meal-plan', 'current', 't'])), undefined);
  assert.equal(getCached(cacheKey(['budget-access', 't'])), undefined);
  assert.equal(getCached(cacheKey(['favorites', 't'])), undefined);
  assert.equal(getCached(cacheKey(['favorite-status', 't', 'm1'])), undefined);
  assert.equal(getCached(cacheKey(['recipe', 't', 'm1'])), undefined);
  assert.equal(getCached(cacheKey(['recipe-eligibility', 't', 'm1'])), undefined);
  assert.deepEqual(getCached(cacheKey(['unrelated'])), { ok: true });

  invalidate('unrelated');
  assert.equal(size().entries, 0);
});

test('older in-flight success does not overwrite cache after a newer force invalidate', async () => {
  invalidateAll();
  const key = cacheKey(['sync', 'force-token']);
  let releaseOlder;
  const olderReady = new Promise((resolve) => {
    releaseOlder = resolve;
  });

  const older = dedupe(key, async () => {
    await olderReady;
    return { ok: true, sync: { generation: 'older' } };
  });

  // Mimic getSync({ force: true }): drop cache/inflight and bump generation.
  invalidate(key);
  assert.equal(getCached(key), undefined);
  assert.equal(peekInflight(key), false);

  const newer = await dedupe(key, async () => ({ ok: true, sync: { generation: 'newer' } }));
  assert.equal(newer.sync.generation, 'newer');
  assert.deepEqual(getCached(key).sync, { generation: 'newer' });

  releaseOlder();
  const olderResult = await older;
  assert.equal(olderResult.sync.generation, 'older');
  assert.deepEqual(getCached(key).sync, { generation: 'newer' });
  assert.equal(peekInflight(key), false);
});
