const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  APP_INTRODUCTION_COPY,
  APP_INTRODUCTION_SCREENS,
  APP_INTRODUCTION_ROUTES,
  APP_INTRODUCTION_TOTAL,
  isFirstIntroductionScreen,
  isLastIntroductionScreen,
  nextIntroductionIndex,
  previousIntroductionIndex,
  resolveSkipAction,
  resolveContinueAction,
  primaryButtonLabel,
  completionDestination,
  shouldShowIntroduction,
  normalizeIntroductionDestination,
  introductionPathForDestination,
  authenticatedBypassDestination,
} = require('./appIntroductionUi');
const { WELCOME_ROUTES, welcomeActionHref } = require('./welcomeUi');

const repoRoot = path.resolve(__dirname, '../..');

test('five introduction screens keep the approved copy and distinct illustrations', () => {
  assert.equal(APP_INTRODUCTION_TOTAL, 5);
  assert.equal(APP_INTRODUCTION_SCREENS.length, 5);
  assert.deepEqual(
    APP_INTRODUCTION_SCREENS.map((s) => s.id),
    ['introduction', 'meal-planning', 'food-intelligence', 'progress-tracking', 'personalization'],
  );
  assert.equal(APP_INTRODUCTION_SCREENS[0].heading, 'Meet your new nutrition companion!');
  assert.equal(APP_INTRODUCTION_SCREENS[1].heading, 'Meals made around you!');
  assert.equal(APP_INTRODUCTION_SCREENS[2].heading, 'Get to know your food!');
  assert.equal(APP_INTRODUCTION_SCREENS[3].heading, 'Celebrate every little step!');
  assert.equal(APP_INTRODUCTION_SCREENS[4].heading, "Let's make it yours!");
  const illustrationIds = APP_INTRODUCTION_SCREENS.map((s) => s.illustration);
  assert.deepEqual(illustrationIds, [
    'introduction',
    'meal-planning',
    'food-intelligence',
    'progress-tracking',
    'personalization',
  ]);
  assert.equal(new Set(illustrationIds).size, 5);
  assert.match(APP_INTRODUCTION_SCREENS[0].description, /SmartNutrition/);
  assert.match(APP_INTRODUCTION_SCREENS[4].description, /personalize/i);
});

test('Continue advances one screen; final CTA depends on destination', () => {
  assert.deepEqual(resolveContinueAction(0), { type: 'advance', nextIndex: 1 });
  assert.deepEqual(resolveContinueAction(3), { type: 'advance', nextIndex: 4 });
  assert.deepEqual(resolveContinueAction(4), { type: 'finish', kind: 'completed' });
  assert.equal(primaryButtonLabel(0, { next: 'sign-up' }), APP_INTRODUCTION_COPY.continue);
  assert.equal(primaryButtonLabel(4, { next: 'sign-up' }), 'Create My Journey');
  assert.equal(primaryButtonLabel(4, { next: 'sign-in' }), 'Sign In');
  assert.equal(primaryButtonLabel(4, { replay: true }), 'Done');
});

test('Skip advances only one screen; skip on fifth finishes', () => {
  assert.deepEqual(resolveSkipAction(0), { type: 'advance', nextIndex: 1 });
  assert.deepEqual(resolveSkipAction(2), { type: 'advance', nextIndex: 3 });
  assert.deepEqual(resolveSkipAction(4), { type: 'finish', kind: 'skipped' });
});

test('Back stays within bounds', () => {
  assert.equal(isFirstIntroductionScreen(0), true);
  assert.equal(previousIntroductionIndex(0), 0);
  assert.equal(previousIntroductionIndex(3), 2);
  assert.equal(nextIntroductionIndex(4), 4);
  assert.equal(isLastIntroductionScreen(4), true);
});

test('Get Started preserves Sign Up; Sign In preserves Login destination', () => {
  assert.equal(normalizeIntroductionDestination('sign-up'), 'sign-up');
  assert.equal(normalizeIntroductionDestination('sign-in'), 'sign-in');
  assert.equal(completionDestination({ next: 'sign-up' }), '/sign-up');
  assert.equal(completionDestination({ next: 'sign-in' }), '/sign-in');
  assert.equal(completionDestination({ replay: true }), '/profile');
  assert.equal(introductionPathForDestination('sign-up'), '/app-introduction?next=sign-up');
  assert.equal(introductionPathForDestination('sign-in'), '/app-introduction?next=sign-in');
  assert.equal(welcomeActionHref('getStarted'), '/app-introduction?next=sign-up');
  assert.equal(welcomeActionHref('signIn'), '/app-introduction?next=sign-in');
  assert.equal(WELCOME_ROUTES.accountChoice, '/sign-up');
});

test('introduction shows for unauthenticated users and authenticated replay only', () => {
  assert.equal(shouldShowIntroduction({ authenticated: false, replay: false }), true);
  assert.equal(shouldShowIntroduction({ authenticated: true, replay: false }), false);
  assert.equal(shouldShowIntroduction({ authenticated: true, replay: true }), true);
  assert.equal(authenticatedBypassDestination(), '/home');
});

test('completion flags do not gate introduction display', () => {
  const ui = fs.readFileSync(path.join(repoRoot, 'src/lib/appIntroductionUi.js'), 'utf8');
  const screen = fs.readFileSync(path.join(repoRoot, 'src/app/app-introduction/index.js'), 'utf8');
  assert.match(ui, /Completion flags are ignored/);
  assert.equal(screen.includes('hasCompletedAppIntroduction'), false);
  assert.equal(screen.includes('markAppIntroductionFinished'), false);
  assert.match(screen, /loadSession/);
  assert.match(screen, /shouldShowIntroduction/);
});

test('interrupted introduction always restarts at card 1', () => {
  const store = fs.readFileSync(path.join(repoRoot, 'src/lib/appIntroductionStore.js'), 'utf8');
  const screen = fs.readFileSync(path.join(repoRoot, 'src/app/app-introduction/index.js'), 'utf8');
  assert.match(store, /mid-flow progress/i);
  assert.match(screen, /useState\(0\)/);
  assert.match(screen, /Always start at card 1/);
  assert.equal(/currentIndex|progressIndex|lastCard/.test(store), false);
});

test('introduction screen uses distinct illustration components and swipe pager', () => {
  const source = fs.readFileSync(path.join(repoRoot, 'src/app/app-introduction/index.js'), 'utf8');
  const art = fs.readFileSync(path.join(repoRoot, 'src/components/AppIntroductionIllustrations.js'), 'utf8');
  assert.match(source, /pagingEnabled/);
  assert.match(source, /FlatList/);
  assert.match(source, /AppIntroductionIllustration/);
  assert.equal(source.includes('SmartNutritionMascot'), false);
  assert.match(art, /FreshProduceIllustration/);
  assert.match(art, /PersonalizedMealIllustration/);
  assert.match(art, /FoodAnalysisIllustration/);
  assert.match(art, /ProgressTrackingIllustration/);
  assert.match(art, /PersonalizationIllustration/);
  assert.equal(art.includes('Mascot'), false);
  assert.equal(/[🤖🥗🍎]/.test(source), false);
  assert.equal(/[🤖🥗🍎]/.test(art), false);
});

test('illustration module exports five distinct subjects', () => {
  const art = fs.readFileSync(path.join(repoRoot, 'src/components/AppIntroductionIllustrations.js'), 'utf8');
  assert.match(art, /ILLUSTRATION_BY_ID/);
  assert.match(art, /introduction:/);
  assert.match(art, /'meal-planning':/);
  assert.match(art, /'food-intelligence':/);
  assert.match(art, /'progress-tracking':/);
  assert.match(art, /personalization:/);
  assert.match(art, /no mascot character/i);
});

test('Profile replay remains available for authenticated users', () => {
  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(profile, /Replay App Introduction/);
  assert.match(profile, /app-introduction\?mode=replay/);
});

test('splash and welcome stay unchanged; authenticated launch still goes Home', () => {
  const welcome = fs.readFileSync(path.join(repoRoot, 'src/app/welcome.js'), 'utf8');
  const intro = fs.readFileSync(path.join(repoRoot, 'src/app/index.js'), 'utf8');
  const splashUi = fs.readFileSync(path.join(repoRoot, 'src/lib/introSplashUi.js'), 'utf8');
  assert.match(intro, /IntroSplash/);
  assert.match(welcome, /WelcomeHeroPlate/);
  assert.match(welcome, /WELCOME_ROUTES\.getStarted/);
  assert.match(welcome, /WELCOME_ROUTES\.signIn/);
  assert.match(welcome, /signedInHome/);
  assert.match(splashUi, /resolveIntroDestination/);
  assert.equal(welcome.includes('APP_INTRODUCTION_SCREENS'), false);
  assert.equal(welcome.includes('AppIntroductionIllustration'), false);
});

test('registration destination remains existing Sign Up screen', () => {
  assert.equal(APP_INTRODUCTION_ROUTES.signUp, '/sign-up');
  const signUp = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  assert.match(signUp, /AUTH_COPY\.signUp/);
  assert.match(signUp, /signUp\(/);
});

test('mascot component file is removed', () => {
  assert.equal(fs.existsSync(path.join(repoRoot, 'src/components/SmartNutritionMascot.js')), false);
});
