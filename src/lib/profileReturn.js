// FR-009 / FR-028. Where the profile editor goes after saving. Only known in-app
// routes are accepted, so a crafted link cannot send the user anywhere else.
const RETURN_ROUTES = Object.freeze({
  'nutrition-assessment': '/nutrition-assessment',
  budget: '/budget',
  // FR-083: Premium checkout needs the account record that the first profile save creates.
  premium: '/profile/subscription',
});

const DEFAULT_ROUTE = '/profile';

// Profile questionnaire steps are 1-based in the UI (step 9/11 = Meals and budget).
const PROFILE_STEP_KEYS = Object.freeze({
  you: 0,
  body: 1,
  activity: 2,
  goal: 3,
  allergies: 4,
  diet: 5,
  cuisines: 6,
  dislikes: 7,
  planning: 8,
  budget: 8,
  notes: 9,
  health: 10,
});

const PLANNING_STEP_INDEX = 8;
const PLANNING_STEP_NUMBER = 9;

function resolveReturnRoute(returnTo) {
  const key = Array.isArray(returnTo) ? returnTo[0] : returnTo;
  if (typeof key === 'string' && Object.prototype.hasOwnProperty.call(RETURN_ROUTES, key)) {
    return RETURN_ROUTES[key];
  }
  return DEFAULT_ROUTE;
}

/**
 * Resolve an optional profile editor step from a deep link.
 * Accepts 1-based step numbers (9), 0-based indexes, or keys like "planning" / "budget".
 * Returns null when the caller should keep the default (step 0 / onboarding start).
 */
function resolveProfileStep(stepParam, { hasExistingProfile = false } = {}) {
  if (!hasExistingProfile) return null;
  const raw = Array.isArray(stepParam) ? stepParam[0] : stepParam;
  if (raw == null || raw === '') return null;

  if (typeof raw === 'string' && Object.prototype.hasOwnProperty.call(PROFILE_STEP_KEYS, raw)) {
    return PROFILE_STEP_KEYS[raw];
  }

  const asNumber = Number(raw);
  if (!Number.isFinite(asNumber)) return null;
  // 1-based UI counter: 9 -> index 8
  if (Number.isInteger(asNumber) && asNumber >= 1 && asNumber <= 11) {
    return asNumber - 1;
  }
  // Explicit 0-based index
  if (Number.isInteger(asNumber) && asNumber >= 0 && asNumber <= 10) {
    return asNumber;
  }
  return null;
}

// FR-083: the editor is opened with router.replace on the way to Premium (plan choice, or the Premium
// screen's "Set up profile"), so going back would leave Premium. After saving it always opens Premium.
function opensReturnRouteDirectly(returnRoute) {
  return returnRoute === RETURN_ROUTES.premium;
}

function budgetEditPath() {
  return `/profile/edit?step=planning&returnTo=budget`;
}

module.exports = {
  DEFAULT_ROUTE,
  RETURN_ROUTES,
  opensReturnRouteDirectly,
  PLANNING_STEP_INDEX,
  PLANNING_STEP_NUMBER,
  PROFILE_STEP_KEYS,
  resolveReturnRoute,
  resolveProfileStep,
  budgetEditPath,
};
