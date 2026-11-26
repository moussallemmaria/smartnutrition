// Shared authentication UI tokens, copy, and navigation helpers.
// Colors come from the active onboarding palette so auth stays continuous with Intro + Get Started.
// Auth surfaces use slightly richer applications of the same palette for form readability.

const { ONBOARDING_TOKENS, hexToRgba } = require('./onboardingTheme');

const butter = ONBOARDING_TOKENS.butterYellow || ONBOARDING_TOKENS.accent;
const pale = ONBOARDING_TOKENS.glow || ONBOARDING_TOKENS.accentSoft;
const peach = ONBOARDING_TOKENS.peach;
const sage = ONBOARDING_TOKENS.green;
const charcoal = ONBOARDING_TOKENS.charcoal;

const AUTH_COLORS = Object.freeze({
  cream: ONBOARDING_TOKENS.cream,
  // Same light warm canvas as Intro Splash / Get Started.
  background: ONBOARDING_TOKENS.background,
  butterYellow: butter,
  accent: butter,
  accentSoft: pale,
  glow: pale,
  peach,
  charcoal,
  muted: ONBOARDING_TOKENS.muted || '#6B655C',
  softGreen: sage,
  softYellow: pale,
  buttonText: ONBOARDING_TOKENS.primaryButtonText || ONBOARDING_TOKENS.background,
  primaryButton: charcoal,
  // Light pale-yellow fields — readable without darkening the screen.
  inputSurface: pale,
  inputBorder: hexToRgba(charcoal, 0.14),
  focus: butter,
  focusRing: hexToRgba(butter, 0.4),
  placeholder: '#9A948A',
  danger: '#9B2C3F',
  white: '#FFFFFF',
  glassFill: hexToRgba(ONBOARDING_TOKENS.background, 0.88),
  glassBorder: hexToRgba(butter, 0.28),
  shadow: ONBOARDING_TOKENS.shadow || butter,
  markCore: ONBOARDING_TOKENS.markCore || butter,
  markLeaf: ONBOARDING_TOKENS.markLeaf || sage,
  secondaryAction: charcoal,
  linkAccent: butter,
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
