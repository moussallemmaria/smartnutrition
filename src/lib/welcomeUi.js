// Welcome / Get Started screen copy, navigation, and layout helpers.
// Direction: butter yellow + restrained hero — calm, nutrition-focused, not a dashboard.

const WELCOME_COPY = Object.freeze({
  brand: 'SmartNutrition',
  ageLabel: '18+',
  headline: 'Your Nutrition, Your Journey.',
  supporting:
    'Discover a more personal way to plan meals, understand your nutrition, and build everyday habits.',
  getStarted: 'Get Started',
  signIn: 'Sign In',
});

/** Kept for legacy orbit component / tests that still reference meal moments. */
const WELCOME_ORBIT_MOMENTS = Object.freeze([
  Object.freeze({ id: 'breakfast', label: 'Breakfast' }),
  Object.freeze({ id: 'lunch', label: 'Lunch' }),
  Object.freeze({ id: 'dinner', label: 'Dinner' }),
  Object.freeze({ id: 'snack', label: 'Snack' }),
]);

const WELCOME_ROUTES = Object.freeze({
  // Get Started goes through the five-screen introduction, then sign-up.
  getStarted: '/app-introduction?next=sign-up',
  // 2026-12-08: only Get Started shows the introduction cards; Sign In opens the form directly.
  signIn: '/sign-in',
  signedInHome: '/home',
  accountChoice: '/sign-up',
});

// Aligned with IntroSplash INTRO_TOKENS so cold-start → Get Started feels continuous.
const WELCOME_TOKENS = Object.freeze({
  background: '#FFF8E4',
  butterYellow: '#FFF4C7',
  butterDeep: '#FFE59A',
  cream: '#FFFEFC',
  peach: '#FFECE1',
  lavender: '#EEE7FA',
  green: '#E5F3DC',
  blue: '#E3F1FF',
  charcoal: '#252525',
  muted: '#696969',
  glassFill: 'rgba(255, 254, 252, 0.72)',
  glassBorder: 'rgba(255, 255, 255, 0.88)',
  primaryButton: '#252525',
  primaryButtonText: '#FFFEFC',
  glassRadius: 36,
  buttonRadius: 22,
  // Soft meal pastels derived from the same family (not saturated Material greens/oranges).
  mealGreens: Object.freeze(['#D7EBC8', '#C5DFB0', '#E5F3DC']),
  mealBroccoli: Object.freeze(['#B5D39A', '#9DC484', '#C8E0B4']),
  mealStem: '#C5DFB0',
  mealGrain: '#FFE59A',
  mealGrainEdge: '#F5D78A',
  mealGrainSpeck: '#FFF8E4',
  mealProtein: '#FFD4C2',
  mealProteinEdge: '#F5BFA8',
  mealTomato: '#F5C4C0',
  mealTomatoEdge: '#E8A8A4',
  mealAvocado: '#C5DFB0',
  mealAvocadoEdge: '#9DC484',
  mealPit: '#C4A484',
  mealCucumber: Object.freeze(['#D7EBC8', '#E5F3DC']),
  mealLemon: '#FFF4C7',
  mealLemonEdge: '#FFE59A',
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

/**
 * Layout contract for the redesigned Get Started screen:
 * butter wash, composed animated hero (not a photo), clear copy + actions.
 * Large glass cards and photo heroes are intentionally out of scope.
 */
function describeWelcomeLayout({
  hasFoodPhotograph,
  usesFloatingSalad,
  usesPhotoIllustrationHero,
  usesMultiPastelBackdrop,
  butterYellowBackground,
  hasAnimatedHero,
  hasGlassCard,
  headline,
  supporting,
  hasActions,
}) {
  if (hasFoodPhotograph) return 'forbidden-food-photograph';
  if (usesFloatingSalad) return 'forbidden-floating-salad';
  if (usesPhotoIllustrationHero) return 'forbidden-illustration-hero';
  if (usesMultiPastelBackdrop) return 'forbidden-multi-pastel-backdrop';
  if (!butterYellowBackground) return 'wrong-background';
  if (hasGlassCard) return 'forbidden-large-glass-card';
  if (!hasAnimatedHero) return 'missing-animated-hero';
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
