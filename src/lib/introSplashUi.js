// FR-style intro splash helpers. Pure logic for routing, timing, and reduced-motion.

const INTRO_COPY = Object.freeze({
  brand: 'SmartNutrition',
  tagline: 'Nourish your day, your way.',
});

const INTRO_ROUTES = Object.freeze({
  welcome: '/welcome',
  signedInHome: '/home',
});

/** Total cold-start hold before navigating (ms). Tuned for ~4s including entrance. */
const INTRO_DURATION_MS = 4200;
/** Reduced-motion: brief hold then leave. */
const INTRO_REDUCED_DURATION_MS = 1100;

/**
 * Food orbit layout — polar-ish positions around the brand center.
 * enter: starting offset before settling (px) and rotation (deg).
 */
const INTRO_FOODS = Object.freeze([
  Object.freeze({
    id: 'strawberry',
    kind: 'strawberry',
    x: 0,
    y: -138,
    size: 46,
    delayMs: 380,
    enter: Object.freeze({ x: -18, y: -160, rotate: -18 }),
    floatAmp: 5,
    floatDuration: 3200,
  }),
  Object.freeze({
    id: 'avocado',
    kind: 'avocado',
    x: 108,
    y: -88,
    size: 50,
    delayMs: 480,
    enter: Object.freeze({ x: 90, y: -140, rotate: 16 }),
    floatAmp: 4,
    floatDuration: 3600,
  }),
  Object.freeze({
    id: 'orange',
    kind: 'orange',
    x: 132,
    y: 18,
    size: 48,
    delayMs: 560,
    enter: Object.freeze({ x: 150, y: -40, rotate: 12 }),
    floatAmp: 6,
    floatDuration: 3000,
  }),
  Object.freeze({
    id: 'broccoli',
    kind: 'broccoli',
    x: 96,
    y: 118,
    size: 52,
    delayMs: 660,
    enter: Object.freeze({ x: 70, y: 180, rotate: 10 }),
    floatAmp: 4,
    floatDuration: 3400,
  }),
  Object.freeze({
    id: 'blueberry',
    kind: 'blueberry',
    x: -10,
    y: 146,
    size: 44,
    delayMs: 740,
    enter: Object.freeze({ x: 20, y: 190, rotate: -8 }),
    floatAmp: 5,
    floatDuration: 3100,
  }),
  Object.freeze({
    id: 'bread',
    kind: 'bread',
    x: -112,
    y: 98,
    size: 50,
    delayMs: 820,
    enter: Object.freeze({ x: -140, y: 150, rotate: -14 }),
    floatAmp: 4,
    floatDuration: 3500,
  }),
  Object.freeze({
    id: 'peach',
    kind: 'peach',
    x: -136,
    y: -8,
    size: 46,
    delayMs: 900,
    enter: Object.freeze({ x: -160, y: -50, rotate: 14 }),
    floatAmp: 5,
    floatDuration: 3300,
  }),
  Object.freeze({
    id: 'leaf',
    kind: 'leaf',
    x: -100,
    y: -108,
    size: 42,
    delayMs: 980,
    enter: Object.freeze({ x: -80, y: -170, rotate: -20 }),
    floatAmp: 6,
    floatDuration: 2900,
  }),
]);

const { ONBOARDING_TOKENS } = require('./onboardingTheme');

/** Visual tokens shared with Get Started via onboardingTheme.js */
const INTRO_TOKENS = Object.freeze({
  background: ONBOARDING_TOKENS.background,
  cream: ONBOARDING_TOKENS.cream,
  butter: ONBOARDING_TOKENS.accent,
  butterDeep: ONBOARDING_TOKENS.accentDeep,
  peach: ONBOARDING_TOKENS.peach,
  lavender: ONBOARDING_TOKENS.lavender,
  green: ONBOARDING_TOKENS.green,
  blue: ONBOARDING_TOKENS.blue,
  charcoal: ONBOARDING_TOKENS.charcoal,
  muted: ONBOARDING_TOKENS.muted,
  orbit: ONBOARDING_TOKENS.orbit,
  orbitSoft: ONBOARDING_TOKENS.orbitSoft,
  orbitInner: ONBOARDING_TOKENS.orbitInner,
  shadow: ONBOARDING_TOKENS.shadow,
  markCore: ONBOARDING_TOKENS.markCore,
  markLeaf: ONBOARDING_TOKENS.markLeaf,
  blobA: ONBOARDING_TOKENS.blobA,
  blobB: ONBOARDING_TOKENS.blobB,
  blobC: ONBOARDING_TOKENS.blobC,
  blobD: ONBOARDING_TOKENS.blobD,
});

let introPlayedThisSession = false;

function markIntroPlayed() {
  introPlayedThisSession = true;
}

function hasIntroPlayedThisSession() {
  return introPlayedThisSession;
}

/** Test-only reset. */
function resetIntroPlayedForTests() {
  introPlayedThisSession = false;
}

function resolveIntroDestination(session) {
  return session ? INTRO_ROUTES.signedInHome : INTRO_ROUTES.welcome;
}

function introHoldMs(reduceMotion) {
  return reduceMotion ? INTRO_REDUCED_DURATION_MS : INTRO_DURATION_MS;
}

function shouldSkipEntrance(alreadyPlayed, reduceMotion) {
  return Boolean(alreadyPlayed) || Boolean(reduceMotion);
}

function compactFoodLayout(foods, scale) {
  const s = Number.isFinite(scale) && scale > 0 ? scale : 1;
  return foods.map((food) => ({
    ...food,
    x: Math.round(food.x * s),
    y: Math.round(food.y * s),
    size: Math.round(food.size * s),
    enter: {
      x: Math.round(food.enter.x * s),
      y: Math.round(food.enter.y * s),
      rotate: food.enter.rotate,
    },
  }));
}

function layoutScaleForHeight(height) {
  if (height < 680) return 0.78;
  if (height < 740) return 0.88;
  if (height > 900) return 1.06;
  return 1;
}

module.exports = {
  INTRO_COPY,
  INTRO_ROUTES,
  INTRO_DURATION_MS,
  INTRO_REDUCED_DURATION_MS,
  INTRO_FOODS,
  INTRO_TOKENS,
  markIntroPlayed,
  hasIntroPlayedThisSession,
  resetIntroPlayedForTests,
  resolveIntroDestination,
  introHoldMs,
  shouldSkipEntrance,
  compactFoodLayout,
  layoutScaleForHeight,
};
