// Short-lived in-memory GET cache + in-flight dedupe for authenticated reads.
// Cleared on sign-out and when profile / plan / subscription data changes.

const DEFAULT_TTL_MS = 45_000;

/** @type {Map<string, { expiresAt: number, value: unknown }>} */
const entries = new Map();
/** @type {Map<string, Promise<unknown>>} */
const inflight = new Map();

function cacheKey(parts) {
  return parts.filter((part) => part != null && part !== '').join('|');
}

function getCached(key) {
  const entry = entries.get(key);
  if (!entry) return undefined;
  if (entry.expiresAt <= Date.now()) {
    entries.delete(key);
    return undefined;
  }
  return entry.value;
}

function setCached(key, value, ttlMs = DEFAULT_TTL_MS) {
  entries.set(key, { value, expiresAt: Date.now() + Math.max(0, ttlMs) });
  return value;
}

function invalidate(prefixOrKey) {
  if (!prefixOrKey) {
    entries.clear();
    inflight.clear();
    return;
  }
  for (const key of [...entries.keys()]) {
    if (key === prefixOrKey || key.startsWith(`${prefixOrKey}|`) || key.startsWith(prefixOrKey)) {
      entries.delete(key);
    }
  }
  for (const key of [...inflight.keys()]) {
    if (key === prefixOrKey || key.startsWith(`${prefixOrKey}|`) || key.startsWith(prefixOrKey)) {
      inflight.delete(key);
    }
  }
}

function invalidateAll() {
  entries.clear();
  inflight.clear();
}

function invalidateUserData() {
  // Drop account-scoped reads after profile, plan, budget, or subscription edits.
  invalidate('sync');
  invalidate('readiness');
  invalidate('meal-plan');
  invalidate('subscription');
  invalidate('budget-access');
  invalidate('profile');
  invalidate('home');
  invalidate('restaurants');
  invalidate('progress-access');
  invalidate('progress-analytics');
  invalidate('weekly-report-access');
  invalidate('weekly-report-latest');
  invalidate('weekly-report-list');
  invalidate('favorites');
  invalidate('favorite-status');
  invalidate('recipe');
  invalidate('recipe-eligibility');
}

async function dedupe(key, loader, { ttlMs = DEFAULT_TTL_MS, cacheIf = defaultCacheIf } = {}) {
  const cached = getCached(key);
  if (cached !== undefined) {
    return cached;
  }
  const existing = inflight.get(key);
  if (existing) {
    return existing;
  }
  const pending = Promise.resolve()
    .then(loader)
    .then((value) => {
      if (cacheIf(value)) {
        setCached(key, value, ttlMs);
      }
      return value;
    })
    .finally(() => {
      inflight.delete(key);
    });
  inflight.set(key, pending);
  return pending;
}

function defaultCacheIf(value) {
  return Boolean(value && value.ok === true);
}

function tokenPart(token) {
  return typeof token === 'string' && token.length > 0 ? token.slice(-16) : 'anon';
}

function peekInflight(key) {
  return inflight.has(key);
}

function size() {
  return { entries: entries.size, inflight: inflight.size };
}

module.exports = {
  DEFAULT_TTL_MS,
  cacheKey,
  getCached,
  setCached,
  invalidate,
  invalidateAll,
  invalidateUserData,
  dedupe,
  defaultCacheIf,
  tokenPart,
  peekInflight,
  size,
};
