// Shared authentication UI tokens, copy, and navigation helpers.
// Visual direction: Butter Yellow + Minimal Glass (aligned with Welcome).

const AUTH_COLORS = Object.freeze({
  cream: '#FFFEFC',
  background: '#FFF8E4',
  butterYellow: '#FFF4C7',
  charcoal: '#252525',
  muted: '#696969',
  softGreen: '#E5F3DC',
  softYellow: '#FFF4C7',
  buttonText: '#FFFEFC',
  primaryButton: '#252525',
  inputBorder: 'rgba(37, 37, 37, 0.12)',
  focus: '#8CAD9D',
  danger: '#9B2C3F',
  white: '#FFFFFF',
  glassFill: 'rgba(255, 254, 252, 0.72)',
  glassBorder: 'rgba(255, 255, 255, 0.88)',
});

const AUTH_RADIUS = Object.freeze({
  brand: 12,
  input: 16,
  button: 22,
  control: 14,
  glass: 36,
});

const AUTH_COPY = Object.freeze({
  brand: 'SmartNutrition',
  signUp: {
    title: 'Create Account',
    subtitle: 'Join SmartNutrition and start feeling good about every choice.',
    submit: 'Create Account',
    switchPrompt: 'Already have an account?',
    switchAction: 'Sign In',
  },
  signIn: {
    title: 'Sign In',
    subtitle: 'Welcome back. Continue your nutrition journey.',
    submit: 'Sign In',
    switchPrompt: 'New here?',
    switchAction: 'Create Account',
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
  welcome: '/',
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
    colors: [AUTH_COLORS.butterYellow, AUTH_COLORS.butterYellow],
    locations: [0, 1],
  };
}

function describeAuthVisualSystem({
  butterYellowBackground,
  usesFoodPhotograph,
  charcoalPrimary,
  refinedButtons,
  hasGlassSurface,
}) {
  if (usesFoodPhotograph) return 'forbidden-food-photograph';
  if (!butterYellowBackground) return 'wrong-background';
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
  // Shared warm canvas (butter yellow / cream family) — softGreenPrimary no longer required.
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
  AUTH_COPY,
  AUTH_ROUTES,
  AUTH_FIELDS,
  authBackdropStops,
  authActionHref,
  describeAuthScreenLayout,
  describeAuthKeyboardBehavior,
  describeAuthVisualSystem,
};
