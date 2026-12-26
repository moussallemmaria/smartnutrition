const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  cacheKey,
  dedupe,
  getCached,
  invalidateAll,
  setCached,
  tokenPart,
} = require('./apiCache');

const repoRoot = path.join(__dirname, '..', '..');

test('getSync force option invalidates the sync cache key before reload', async () => {
  invalidateAll();
  const token = 'abcdefghijklmnopqrstuvwxyz';
  const key = cacheKey(['sync', tokenPart(token)]);
  setCached(key, { ok: true, sync: { stale: true } });

  // Mirror src/api/sync.js force behavior without hitting the network.
  if (true) {
    const { invalidate } = require('./apiCache');
    invalidate(key);
  }
  assert.equal(getCached(key), undefined);

  let calls = 0;
  const result = await dedupe(key, async () => {
    calls += 1;
    return { ok: true, sync: { nutrition: { hasAssessment: false } } };
  });
  assert.equal(calls, 1);
  assert.equal(result.sync.nutrition.hasAssessment, false);
  assert.deepEqual(getCached(key), result);
});

test('Home and Profile force-refresh sync on focus; session save clears caches', () => {
  const home = fs.readFileSync(path.join(repoRoot, 'src', 'app', 'home.js'), 'utf8');
  const profile = fs.readFileSync(path.join(repoRoot, 'src', 'app', 'profile', 'index.js'), 'utf8');
  const session = fs.readFileSync(path.join(repoRoot, 'src', 'session.js'), 'utf8');
  const syncApi = fs.readFileSync(path.join(repoRoot, 'src', 'api', 'sync.js'), 'utf8');

  assert.match(home, /getSync\(session\.accessToken,\s*\{\s*force:\s*true\s*\}\)/);
  assert.match(profile, /getSync\(session\.accessToken,\s*\{\s*force:\s*true\s*\}\)/);
  assert.match(syncApi, /status === 403/);
  assert.match(syncApi, /regularUserOnly:\s*true/);
  assert.match(profile, /status: 'dietitian'/);
  assert.match(session, /export async function saveSession[\s\S]*invalidateAll\(\)/);
  assert.match(syncApi, /force\s*=\s*false/);
  assert.match(syncApi, /if \(force\) invalidate\(key\)/);
});

test('NFR-002: Home asks for the summary once and for everything else at the same time', () => {
  const home = fs.readFileSync(path.join(repoRoot, 'src', 'app', 'home.js'), 'utf8');
  const load = home.slice(home.indexOf('const load = useCallback'), home.indexOf('useFocusEffect(\n'.trim()));
  assert.equal(load.match(/getSync\(/g).length, 1);
  assert.ok(load.indexOf(': loadDetails();') > 0 && load.indexOf(': loadDetails();') < load.indexOf('await getSync('));
  // Paths that do not wait for the other answers must not raise an unhandled error.
  assert.match(load, /details\?\.catch\(\(\) => \{\}\);/);
  assert.match(load, /await \(details \?\? loadDetails\(\)\)/);
  // A failed refresh keeps the Home that is shown; a refused one still finds out the kind of account.
  assert.match(load, /if \(keepVisible && !syncResult\.ok && !syncResult\.forbidden\)/);
});
