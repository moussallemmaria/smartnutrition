const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  INTRO_COPY,
  INTRO_ROUTES,
  INTRO_DURATION_MS,
  INTRO_REDUCED_DURATION_MS,
  INTRO_FOODS,
  resolveIntroDestination,
  introHoldMs,
  shouldSkipEntrance,
  compactFoodLayout,
  layoutScaleForHeight,
  markIntroPlayed,
  hasIntroPlayedThisSession,
  resetIntroPlayedForTests,
} = require('./introSplashUi');

const repoRoot = path.resolve(__dirname, '../..');

test('intro copy and routes preserve auth destinations', () => {
  assert.equal(INTRO_COPY.brand, 'SmartNutrition');
  assert.match(INTRO_COPY.tagline, /Nourish your day/i);
  assert.equal(INTRO_ROUTES.welcome, '/welcome');
  assert.equal(INTRO_ROUTES.signedInHome, '/home');
  assert.equal(resolveIntroDestination(null), '/welcome');
  assert.equal(resolveIntroDestination({ accessToken: 'x' }), '/home');
});

test('intro timing stays in the 3.5–4.5s range for full motion', () => {
  assert.ok(INTRO_DURATION_MS >= 3500);
  assert.ok(INTRO_DURATION_MS <= 4500);
  assert.equal(introHoldMs(false), INTRO_DURATION_MS);
  assert.equal(introHoldMs(true), INTRO_REDUCED_DURATION_MS);
  assert.ok(INTRO_REDUCED_DURATION_MS < 2000);
});

test('foods are individual staggered entries with unique delays and trajectories', () => {
  assert.ok(INTRO_FOODS.length >= 6);
  const delays = INTRO_FOODS.map((food) => food.delayMs);
  assert.equal(new Set(delays).size, delays.length);
  for (const food of INTRO_FOODS) {
    assert.ok(food.enter);
    assert.notEqual(food.enter.x, 0);
    assert.ok(Math.abs(food.enter.y) > 20);
    assert.ok(food.kind);
    assert.ok(food.id);
  }
});

test('compact layout scales positions without collapsing foods onto the logo', () => {
  const scaled = compactFoodLayout(INTRO_FOODS, 0.8);
  assert.equal(scaled.length, INTRO_FOODS.length);
  assert.ok(Math.abs(scaled[0].y) < Math.abs(INTRO_FOODS[0].y));
  assert.ok(Math.abs(scaled[0].y) > 80);
  assert.equal(layoutScaleForHeight(650), 0.78);
  assert.equal(layoutScaleForHeight(800), 1);
});

test('session flag skips entrance after first play', () => {
  resetIntroPlayedForTests();
  assert.equal(hasIntroPlayedThisSession(), false);
  assert.equal(shouldSkipEntrance(false, false), false);
  assert.equal(shouldSkipEntrance(true, false), true);
  assert.equal(shouldSkipEntrance(false, true), true);
  markIntroPlayed();
  assert.equal(hasIntroPlayedThisSession(), true);
  resetIntroPlayedForTests();
});

test('intro route wires splash and welcome remains the Get Started screen', () => {
  const intro = fs.readFileSync(path.join(repoRoot, 'src/app/index.js'), 'utf8');
  const welcome = fs.readFileSync(path.join(repoRoot, 'src/app/welcome.js'), 'utf8');
  const splash = fs.readFileSync(path.join(repoRoot, 'src/components/IntroSplash.js'), 'utf8');

  assert.match(intro, /IntroSplash/);
  assert.match(intro, /resolveIntroDestination/);
  assert.match(intro, /markIntroPlayed/);
  assert.match(intro, /AccessibilityInfo/);
  assert.match(welcome, /Get Started|WELCOME_COPY\.getStarted/);
  assert.match(welcome, /WelcomeHeroPlate/);
  assert.match(splash, /withSpring/);
  assert.match(splash, /FoodIllustration/);
  assert.match(splash, /cancelAnimation/);
  assert.equal(/😀|🍓|🥑|emoji/i.test(splash), false);
});
