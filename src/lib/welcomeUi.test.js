const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  WELCOME_COPY,
  WELCOME_ROUTES,
  WELCOME_TOKENS,
  WELCOME_ORBIT_MOMENTS,
  welcomeActionHref,
  describeWelcomeLayout,
  welcomeGlassStyle,
} = require('./welcomeUi');
const { FORBIDDEN_WELCOME_HEROES } = require('./imageAssetPaths');

const repoRoot = path.resolve(__dirname, '../..');

test('welcome tokens use Butter Yellow monochrome family', () => {
  assert.equal(WELCOME_TOKENS.background, '#FFF8E4');
  assert.equal(WELCOME_TOKENS.butterYellow, '#FFF4C7');
  assert.equal(WELCOME_TOKENS.butterDeep, '#FFE59A');
  assert.equal(WELCOME_TOKENS.cream, '#FFFEFC');
  assert.equal(WELCOME_TOKENS.peach, '#FFECE1');
  assert.equal(WELCOME_TOKENS.green, '#E5F3DC');
  assert.equal(WELCOME_TOKENS.lavender, '#EEE7FA');
  assert.equal(WELCOME_TOKENS.blue, '#E3F1FF');
  assert.equal(WELCOME_TOKENS.charcoal, '#252525');
  assert.equal(WELCOME_TOKENS.muted, '#696969');
  assert.equal(WELCOME_TOKENS.primaryButton, '#252525');
  assert.equal(WELCOME_TOKENS.primaryButtonText, '#FFFEFC');
  assert.equal(WELCOME_TOKENS.glassRadius, 36);
  assert.equal(WELCOME_TOKENS.buttonRadius, 22);
  assert.equal(WELCOME_TOKENS.mealGrain, WELCOME_TOKENS.butterDeep);
  assert.equal(WELCOME_TOKENS.mealLemon, WELCOME_TOKENS.butterYellow);
});

test('welcome copy and branding remain SmartNutrition', () => {
  assert.equal(WELCOME_COPY.brand, 'SmartNutrition');
  assert.equal(WELCOME_COPY.ageLabel, '18+');
  assert.equal(WELCOME_COPY.headline, 'Your Nutrition, Your Journey.');
  assert.match(WELCOME_COPY.supporting, /plan meals/i);
  assert.equal(WELCOME_COPY.getStarted, 'Get Started');
  assert.equal(WELCOME_COPY.signIn, 'Sign In');
});

test('Get Started and Sign In both open introduction with preserved destinations', () => {
  assert.equal(welcomeActionHref('getStarted'), '/app-introduction?next=sign-up');
  assert.equal(welcomeActionHref('signIn'), '/sign-in');
  assert.equal(WELCOME_ROUTES.signedInHome, '/home');
  assert.equal(WELCOME_ROUTES.accountChoice, '/sign-up');
});

test('layout requires butter yellow hero and forbids photo clutter', () => {
  assert.equal(
    describeWelcomeLayout({
      hasFoodPhotograph: false,
      usesFloatingSalad: false,
      usesPhotoIllustrationHero: false,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: true,
      hasAnimatedHero: true,
      hasGlassCard: false,
      headline: WELCOME_COPY.headline,
      supporting: WELCOME_COPY.supporting,
      hasActions: true,
    }),
    'ready',
  );
  assert.equal(
    describeWelcomeLayout({
      hasFoodPhotograph: true,
      usesFloatingSalad: false,
      usesPhotoIllustrationHero: false,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: true,
      hasAnimatedHero: true,
      hasGlassCard: false,
      headline: WELCOME_COPY.headline,
      supporting: WELCOME_COPY.supporting,
      hasActions: true,
    }),
    'forbidden-food-photograph',
  );
  assert.equal(
    describeWelcomeLayout({
      hasFoodPhotograph: false,
      usesFloatingSalad: false,
      usesPhotoIllustrationHero: true,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: true,
      hasAnimatedHero: true,
      hasGlassCard: false,
      headline: WELCOME_COPY.headline,
      supporting: WELCOME_COPY.supporting,
      hasActions: true,
    }),
    'forbidden-illustration-hero',
  );
  assert.equal(
    describeWelcomeLayout({
      hasFoodPhotograph: false,
      usesFloatingSalad: false,
      usesPhotoIllustrationHero: false,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: true,
      hasAnimatedHero: true,
      hasGlassCard: true,
      headline: WELCOME_COPY.headline,
      supporting: WELCOME_COPY.supporting,
      hasActions: true,
    }),
    'forbidden-large-glass-card',
  );
});

test('glass surface style remains available for auth surfaces', () => {
  const glass = welcomeGlassStyle();
  assert.equal(glass.backgroundColor, WELCOME_TOKENS.glassFill);
  assert.ok(glass.backgroundColor.startsWith('rgba(255, 254, 252'));
  assert.equal(glass.borderRadius, 36);
  assert.equal(glass.borderWidth, 1.5);
});

test('Welcome screen is a calm cream Get Started with a filled nutrition plate', () => {
  const welcomeSource = fs.readFileSync(path.join(repoRoot, 'src/app/welcome.js'), 'utf8');
  const heroSource = fs.readFileSync(path.join(repoRoot, 'src/components/WelcomeHeroPlate.js'), 'utf8');
  const atmosphereSource = fs.readFileSync(path.join(repoRoot, 'src/components/WelcomeAtmosphere.js'), 'utf8');
  const introSource = fs.readFileSync(path.join(repoRoot, 'src/app/index.js'), 'utf8');

  assert.match(welcomeSource, /WelcomeAtmosphere/);
  assert.match(welcomeSource, /WelcomeHeroPlate/);
  assert.match(welcomeSource, /Your Nutrition|WELCOME_COPY\.headline/);
  assert.match(welcomeSource, /SmartNutrition|WELCOME_COPY\.brand/);
  assert.match(welcomeSource, /WELCOME_ROUTES\.getStarted/);
  assert.match(welcomeSource, /WELCOME_ROUTES\.signIn/);
  assert.equal(welcomeSource.includes('ButterYellowAtmosphere'), false);
  assert.equal(welcomeSource.includes('WelcomeNutritionOrbit'), false);
  assert.equal(welcomeSource.includes('GlassSurface'), false);
  assert.equal(
    /ImageBackground|welcomeHero|harvest-vegetable|floating-salad|PastelBackdrop|WelcomeIllustration|\.jpg/.test(
      welcomeSource,
    ),
    false,
  );
  assert.equal(/blobTopLeft|width:\s*280|width:\s*300/.test(atmosphereSource), false);
  // 2026-12-08: the backdrop uses the calm page color and soft tones shared with Home.
  assert.match(atmosphereSource, /ui\.page/);
  assert.match(atmosphereSource, /ui\.sand|ui\.sage/);
  assert.match(heroSource, /withSpring/);
  assert.match(heroSource, /MEAL_PIECES|GreensBed|ProteinFillet|GrainScoop/);
  assert.match(heroSource, /ONBOARDING_TOKENS\.mealGrain|ONBOARDING_TOKENS\.mealGreens/);
  assert.match(introSource, /IntroSplash/);
  assert.match(welcomeSource, /ui\.page/);
  assert.deepEqual(
    WELCOME_ORBIT_MOMENTS.map((m) => m.id),
    ['breakfast', 'lunch', 'dinner', 'snack'],
  );

  for (const forbidden of FORBIDDEN_WELCOME_HEROES) {
    assert.equal(welcomeSource.includes(forbidden), false);
  }
});

test('Welcome screen does not include an app floating settings control', () => {
  const welcomeSource = fs.readFileSync(path.join(repoRoot, 'src/app/welcome.js'), 'utf8');
  assert.equal(/floating.*settings|DevSettings|devApiUrl|gear/i.test(welcomeSource), false);
});

test('responsive layout assumptions keep safe areas and compact tweaks', () => {
  const welcomeSource = fs.readFileSync(path.join(repoRoot, 'src/app/welcome.js'), 'utf8');
  assert.match(welcomeSource, /SafeAreaView/);
  assert.match(welcomeSource, /useWindowDimensions/);
  assert.match(welcomeSource, /height < 740/);
  assert.match(welcomeSource, /width < 360/);
});
