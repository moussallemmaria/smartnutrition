// Shared authentication UI tokens, copy, and navigation helpers.
// Colors use the calm app palette (2026-12-08), matching Intro, Get Started and Home.
// Auth surfaces use slightly richer applications of the same palette for form readability.

const { ONBOARDING_TOKENS, hexToRgba } = require('./onboardingTheme');

const butter = ONBOARDING_TOKENS.butterYellow || ONBOARDING_TOKENS.accent;
const sage = ONBOARDING_TOKENS.green;
const charcoal = ONBOARDING_TOKENS.charcoal;

// 2026-12-08: sign-in and sign-up use the same calm palette as the app inside
// (values mirror `ui` in src/theme.js, which this CommonJS module cannot import).
const CALM = Object.freeze({
  page: '#F7F7F4',
  card: '#FFFFFF',
  ink: '#1B1F1D',
  muted: '#5F6662',
  faint: '#8C928E',
  line: '#ECECE7',
  lineStrong: '#D6D6CF',
  sage: '#DCEBDD',
  sageInk: '#2F5A3F',
  sand: '#F4EEDD',
  blush: '#F6E4E8',
});

const AUTH_COLORS = Object.freeze({
  cream: CALM.card,
  // Same calm page color as Home and the rest of the app.
  background: CALM.page,
  butterYellow: butter,
  accent: CALM.sageInk,
  accentSoft: CALM.sand,
  glow: CALM.sand,
  peach: CALM.blush,
  charcoal,
  muted: CALM.muted,
  softGreen: CALM.sage,
  softYellow: CALM.sand,
  buttonText: ONBOARDING_TOKENS.primaryButtonText || ONBOARDING_TOKENS.background,
  primaryButton: charcoal,
  // White fields with a thin border, like the forms inside the app.
  inputSurface: CALM.card,
  inputBorder: CALM.lineStrong,
  focus: CALM.sageInk,
  focusRing: hexToRgba(CALM.sageInk, 0.18),
  placeholder: CALM.faint,
  danger: '#9B2C3F',
  white: '#FFFFFF',
  glassFill: hexToRgba(CALM.card, 0.92),
  glassBorder: CALM.line,
  shadow: CALM.ink,
  markCore: ONBOARDING_TOKENS.markCore || butter,
  markLeaf: ONBOARDING_TOKENS.markLeaf || sage,
  secondaryAction: charcoal,
  linkAccent: CALM.sageInk,
});

const AUTH_RADIUS = Object.freeze({
  brand: 18,
  input: 16,
  button: ONBOARDING_TOKENS.buttonRadius || 22,
  control: 14,
  glass: 28,
});

const AUTH_FONTS = Object.freeze({
  regular: 'Poppins_400Regular',
  medium: 'Poppins_500Medium',
  semibold: 'Poppins_600SemiBold',
  bold: 'Poppins_700Bold',
});

const AUTH_COPY = Object.freeze({
  brand: 'SmartNutrition',
  signUp: {
    title: 'Create your account',
    subtitle: 'Join SmartNutrition and start building kinder daily habits.',
    submit: 'Sign Up',
    switchPrompt: 'Already have an account?',
    switchAction: 'Sign In',
  },
  signIn: {
    title: 'Welcome back',
    subtitle: 'Sign in to continue your nutrition journey.',
    submit: 'Sign In',
    switchPrompt: "Don't have an account?",
    switchAction: 'Get Started',
    sessionEnded: 'Your session has ended. Sign in again.',
  },
  success: {
    confirmedTitle: 'Account created',
    confirmEmailTitle: 'Check your inbox',
    thanks: 'Thanks for joining SmartNutrition',
    setupProfile: 'Set up your profile',
    goSignIn: 'Go to sign in',
  },
});

const AUTH_ROUTES = Object.freeze({
  welcome: '/welcome',
  signUp: '/sign-up',
  signIn: '/sign-in',
  home: '/home',
  profileEdit: '/profile/edit',
});

const AUTH_FIELDS = Object.freeze({
  signUp: ['fullName', 'email', 'password', 'confirmPassword'],
  signIn: ['email', 'password'],
});

function authBackdropStops() {
  return {
    colors: [AUTH_COLORS.background, AUTH_COLORS.background],
    locations: [0, 1],
  };
}

function describeAuthVisualSystem({
  warmPastelBackground,
  butterYellowBackground,
  usesFoodPhotograph,
  charcoalPrimary,
  refinedButtons,
  hasGlassSurface,
}) {
  if (usesFoodPhotograph) return 'forbidden-food-photograph';
  // Accept legacy butterYellowBackground flag or the current warmPastelBackground name.
  if (!(warmPastelBackground || butterYellowBackground)) return 'wrong-background';
  if (!hasGlassSurface) return 'missing-glass-surface';
  if (!charcoalPrimary) return 'wrong-primary';
  if (!refinedButtons) return 'wrong-button-shape';
  return 'ready';
}

function authActionHref(action) {
  if (action === 'signUp') return AUTH_ROUTES.signUp;
  if (action === 'signIn') return AUTH_ROUTES.signIn;
  if (action === 'welcome') return AUTH_ROUTES.welcome;
  if (action === 'home') return AUTH_ROUTES.home;
  if (action === 'profileEdit') return AUTH_ROUTES.profileEdit;
  return null;
}

function describeAuthScreenLayout({
  usesSharedLayout,
  matchesWelcomeBrand,
  creamBackground,
  softGreenPrimary,
  hasFloatingDevOverlay,
  fields,
  expectedFields,
}) {
  if (!usesSharedLayout) return 'missing-shared-layout';
  if (!matchesWelcomeBrand) return 'brand-mismatch';
  if (!creamBackground) return 'wrong-background';
  if (hasFloatingDevOverlay) return 'dev-overlay-visible';
  if (!Array.isArray(fields) || !Array.isArray(expectedFields)) return 'invalid-fields';
  if (fields.length !== expectedFields.length || fields.some((name, i) => name !== expectedFields[i])) {
    return 'fields-changed';
  }
  void softGreenPrimary;
  return 'ready';
}

function describeAuthKeyboardBehavior({
  keyboardAvoiding,
  scrollable,
  dismissOnDrag,
  persistTapsHandled,
  safeAreas,
}) {
  if (!keyboardAvoiding) return 'missing-keyboard-avoiding';
  if (!scrollable) return 'not-scrollable';
  if (!dismissOnDrag) return 'no-dismiss-on-drag';
  if (!persistTapsHandled) return 'taps-not-handled';
  if (!safeAreas) return 'missing-safe-areas';
  return 'ready';
}

module.exports = {
  AUTH_COLORS,
  AUTH_RADIUS,
  AUTH_FONTS,
  AUTH_COPY,
  AUTH_ROUTES,
  AUTH_FIELDS,
  authBackdropStops,
  authActionHref,
  describeAuthScreenLayout,
  describeAuthKeyboardBehavior,
  describeAuthVisualSystem,
};
