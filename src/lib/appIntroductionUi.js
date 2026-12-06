/**
 * Five-screen app introduction shown for unauthenticated users before Sign Up / Sign In.
 * Skip advances one card only. Mid-flow progress is never persisted (always restart at card 1).
 */

const APP_INTRODUCTION_COPY = Object.freeze({
  skip: 'Skip',
  back: 'Back',
  continue: 'Continue',
  finishSignUp: 'Create My Journey',
  finishSignIn: 'Sign In',
  /** @deprecated use finishSignUp — kept for older test references */
  finish: 'Create My Journey',
  progressLabel: (index, total) => `${index + 1} of ${total}`,
  replayTitle: 'Replay App Introduction',
});

const APP_INTRODUCTION_SCREENS = Object.freeze([
  Object.freeze({
    id: 'introduction',
    heading: 'Meet your new nutrition companion!',
    description:
      'Discover SmartNutrition, your companion for making informed food choices and building everyday nutrition habits.',
    illustration: 'introduction',
  }),
  Object.freeze({
    id: 'meal-planning',
    heading: 'Meals made around you!',
    description:
      'Discover personalized meal plans that consider your preferences, nutritional needs, and daily routine.',
    illustration: 'meal-planning',
  }),
  Object.freeze({
    id: 'food-intelligence',
    heading: 'Get to know your food!',
    description:
      'Explore food information, analyze food photos, understand calories and nutrients, and ask your AI nutrition assistant.',
    illustration: 'food-intelligence',
  }),
  Object.freeze({
    id: 'progress-tracking',
    heading: 'Celebrate every little step!',
    description:
      'Keep track of your meals, water intake, activity, workouts, and progress, all in one place.',
    illustration: 'progress-tracking',
  }),
  Object.freeze({
    id: 'personalization',
    heading: "Let's make it yours!",
    description:
      "Tell us a little about yourself, your preferences, and your routine. We'll use that information to personalize your SmartNutrition experience.",
    illustration: 'personalization',
  }),
]);

const APP_INTRODUCTION_ROUTES = Object.freeze({
  path: '/app-introduction',
  signUp: '/sign-up',
  signIn: '/sign-in',
  /** Alias kept for older call sites / tests */
  accountChoice: '/sign-up',
  welcome: '/welcome',
  home: '/home',
  replayReturn: '/profile',
});

const APP_INTRODUCTION_TOTAL = APP_INTRODUCTION_SCREENS.length;

const DESTINATION_SIGN_UP = 'sign-up';
const DESTINATION_SIGN_IN = 'sign-in';

function normalizeIntroductionDestination(next) {
  const value = String(next || '').toLowerCase();
  if (value === 'sign-in' || value === 'signin' || value === 'login') return DESTINATION_SIGN_IN;
  return DESTINATION_SIGN_UP;
}

function introductionPathForDestination(next) {
  const dest = normalizeIntroductionDestination(next);
  return `${APP_INTRODUCTION_ROUTES.path}?next=${dest}`;
}

function isFirstIntroductionScreen(index) {
  return index <= 0;
}

function isLastIntroductionScreen(index) {
  return index >= APP_INTRODUCTION_TOTAL - 1;
}

function nextIntroductionIndex(index) {
  if (isLastIntroductionScreen(index)) return index;
  return index + 1;
}

function previousIntroductionIndex(index) {
  if (isFirstIntroductionScreen(index)) return index;
  return index - 1;
}

/** Skip advances exactly one screen; on the last screen it finishes. */
function resolveSkipAction(index) {
  if (isLastIntroductionScreen(index)) {
    return Object.freeze({ type: 'finish', kind: 'skipped' });
  }
  return Object.freeze({ type: 'advance', nextIndex: nextIntroductionIndex(index) });
}

function resolveContinueAction(index) {
  if (isLastIntroductionScreen(index)) {
    return Object.freeze({ type: 'finish', kind: 'completed' });
  }
  return Object.freeze({ type: 'advance', nextIndex: nextIntroductionIndex(index) });
}

function primaryButtonLabel(index, { next, replay } = {}) {
  if (!isLastIntroductionScreen(index)) return APP_INTRODUCTION_COPY.continue;
  if (replay) return 'Done';
  const dest = normalizeIntroductionDestination(next);
  return dest === DESTINATION_SIGN_IN
    ? APP_INTRODUCTION_COPY.finishSignIn
    : APP_INTRODUCTION_COPY.finishSignUp;
}

function completionDestination({ next, replay } = {}) {
  if (replay) return APP_INTRODUCTION_ROUTES.replayReturn;
  const dest = normalizeIntroductionDestination(next);
  return dest === DESTINATION_SIGN_IN
    ? APP_INTRODUCTION_ROUTES.signIn
    : APP_INTRODUCTION_ROUTES.signUp;
}

/**
 * Show introduction for unauthenticated users, or authenticated replay from Profile.
 * Completion flags are ignored — intro is not a one-time gate.
 */
function shouldShowIntroduction({ authenticated, replay } = {}) {
  if (replay) return true;
  return authenticated !== true;
}

function authenticatedBypassDestination() {
  return APP_INTRODUCTION_ROUTES.home;
}

module.exports = {
  APP_INTRODUCTION_COPY,
  APP_INTRODUCTION_SCREENS,
  APP_INTRODUCTION_ROUTES,
  APP_INTRODUCTION_TOTAL,
  DESTINATION_SIGN_UP,
  DESTINATION_SIGN_IN,
  normalizeIntroductionDestination,
  introductionPathForDestination,
  isFirstIntroductionScreen,
  isLastIntroductionScreen,
  nextIntroductionIndex,
  previousIntroductionIndex,
  resolveSkipAction,
  resolveContinueAction,
  primaryButtonLabel,
  completionDestination,
  shouldShowIntroduction,
  authenticatedBypassDestination,
  /** @deprecated completion flags no longer gate display */
  shouldAutoOpenIntroduction: ({ replay } = {}) => shouldShowIntroduction({ authenticated: false, replay }),
};
