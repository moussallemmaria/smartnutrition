// FR-054 Access Rule. After a planning period ends, the main app stays locked until the
// next-plan questionnaire is done and the next plan is generated. Profile and app settings
// stay open, and so does the nutrition assessment, because the next plan needs it current.
const { shouldLockMainApp } = require('./adaptivePlanUi');

const OPEN_PATHS = new Set([
  '/',
  '/welcome',
  '/sign-in',
  '/sign-up',
  '/planning-review',
  '/nutrition-assessment',
  '/water-reminders',
]);

// Re-check at most this often while moving between screens.
const CACHE_MS = 30 * 1000;

let cached = null; // { token, locked, at }

function normalizePath(pathname) {
  if (typeof pathname !== 'string' || !pathname) return '/';
  const path = pathname.split('?')[0];
  return path.length > 1 ? path.replace(/\/+$/, '') : path;
}

function isOpenWhileLocked(pathname) {
  const path = normalizePath(pathname);
  return OPEN_PATHS.has(path) || path === '/profile' || path.startsWith('/profile/');
}

// Fails open on network or server errors: the plan and home screens check again on load,
// and a flaky connection should never trap the user away from their data.
async function isMainAppLocked(token, fetchStatus, { now = Date.now(), force = false } = {}) {
  if (!token) return false;
  if (!force && cached && cached.token === token && now - cached.at < CACHE_MS) {
    return cached.locked;
  }
  let locked = false;
  try {
    const result = await fetchStatus(token);
    locked = Boolean(result?.ok) && shouldLockMainApp(result.review);
  } catch {
    locked = false;
  }
  cached = { token, locked, at: now };
  return locked;
}

// Call after the next plan is generated so the unlock takes effect immediately.
function clearMainAppLockCache() {
  cached = null;
}

module.exports = { isOpenWhileLocked, isMainAppLocked, clearMainAppLockCache, normalizePath };
