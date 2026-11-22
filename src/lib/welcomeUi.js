// Welcome screen copy, navigation, and layout helpers.
// Direction: Butter Yellow monochrome + modern glassmorphism (inspired style only).

const WELCOME_COPY = Object.freeze({
  brand: 'SmartNutrition',
  ageLabel: '18+',
  headline: 'Your Nutrition, Your Journey.',
  supporting: 'Feel good about the little choices you make every day.',
  getStarted: 'Get Started',
  signIn: 'Sign In',
});

/** Interactive orbit chips — meal-planning moments unique to Welcome. */
const WELCOME_ORBIT_MOMENTS = Object.freeze([
  Object.freeze({ id: 'breakfast', label: 'Breakfast' }),
  Object.freeze({ id: 'lunch', label: 'Lunch' }),
  Object.freeze({ id: 'dinner', label: 'Dinner' }),
  Object.freeze({ id: 'snack', label: 'Snack' }),
]);

const WELCOME_ROUTES = Object.freeze({
  getStarted: '/sign-up',
  signIn: '/sign-in',
  signedInHome: '/home',
});

const WELCOME_TOKENS = Object.freeze({
  // Monochrome butter-yellow family (Design System yellow + lighter/deeper tones).
  background: '#FFF8E4',
  butterYellow: '#FFF4C7',
  butterDeep: '#FFE59A',
  cream: '#FFFEFC',
  charcoal: '#252525',
  muted: '#696969',
  glassFill: 'rgba(255, 254, 252, 0.72)',
  glassBorder: 'rgba(255, 255, 255, 0.88)',
  primaryButton: '#252525',
  primaryButtonText: '#FFFEFC',
  glassRadius: 36,
  buttonRadius: 22,
});

function welcomeGlassStyle() {
  return {
    backgroundColor: WELCOME_TOKENS.glassFill,
    borderColor: WELCOME_TOKENS.glassBorder,
    borderWidth: 1.5,
    borderRadius: WELCOME_TOKENS.glassRadius,
    shadowColor: '#C9B57A',
    shadowOpacity: 0.2,
    shadowRadius: 28,
    shadowOffset: { width: 0, height: 14 },
  };
}

function welcomeActionHref(action) {
  if (action === 'getStarted') return WELCOME_ROUTES.getStarted;
  if (action === 'signIn') return WELCOME_ROUTES.signIn;
  return null;
}

function describeWelcomeLayout({
  hasFoodPhotograph,
  usesFloatingSalad,
  usesIllustrationHero,
  usesMultiPastelBackdrop,
  butterYellowBackground,
  hasGlassSurface,
  headline,
  supporting,
  hasActions,
}) {
  if (hasFoodPhotograph) return 'forbidden-food-photograph';
  if (usesFloatingSalad) return 'forbidden-floating-salad';
  if (usesIllustrationHero) return 'forbidden-illustration-hero';
  if (usesMultiPastelBackdrop) return 'forbidden-multi-pastel-backdrop';
  if (!butterYellowBackground) return 'wrong-background';
  if (!hasGlassSurface) return 'missing-glass-surface';
  if (!headline || !supporting) return 'incomplete-copy';
  if (!hasActions) return 'missing-actions';
  return 'ready';
}

module.exports = {
  WELCOME_COPY,
  WELCOME_ROUTES,
  WELCOME_TOKENS,
  WELCOME_ORBIT_MOMENTS,
  welcomeGlassStyle,
  welcomeActionHref,
  describeWelcomeLayout,
};
