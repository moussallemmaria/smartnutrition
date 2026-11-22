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
  assert.equal(WELCOME_TOKENS.charcoal, '#252525');
  assert.equal(WELCOME_TOKENS.muted, '#696969');
  assert.equal(WELCOME_TOKENS.primaryButton, '#252525');
  assert.equal(WELCOME_TOKENS.primaryButtonText, '#FFFEFC');
  assert.equal(WELCOME_TOKENS.glassRadius, 36);
  assert.equal(WELCOME_TOKENS.buttonRadius, 22);
});

test('welcome copy and branding remain SmartNutrition', () => {
  assert.equal(WELCOME_COPY.brand, 'SmartNutrition');
  assert.equal(WELCOME_COPY.ageLabel, '18+');
  assert.equal(WELCOME_COPY.headline, 'Your Nutrition, Your Journey.');
  assert.equal(WELCOME_COPY.supporting, 'Feel good about the little choices you make every day.');
  assert.equal(WELCOME_COPY.getStarted, 'Get Started');
  assert.equal(WELCOME_COPY.signIn, 'Sign In');
});

test('Get Started and Sign In keep the existing auth routes', () => {
  assert.equal(welcomeActionHref('getStarted'), '/sign-up');
  assert.equal(welcomeActionHref('signIn'), '/sign-in');
  assert.equal(WELCOME_ROUTES.signedInHome, '/home');
});

test('layout requires butter yellow + glass and forbids photo/illustration heroes', () => {
  assert.equal(
    describeWelcomeLayout({
      hasFoodPhotograph: false,
      usesFloatingSalad: false,
      usesIllustrationHero: false,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: true,
      hasGlassSurface: true,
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
      usesIllustrationHero: false,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: true,
      hasGlassSurface: true,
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
      usesIllustrationHero: true,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: true,
      hasGlassSurface: true,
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
      usesIllustrationHero: false,
      usesMultiPastelBackdrop: false,
      butterYellowBackground: false,
      hasGlassSurface: true,
      headline: WELCOME_COPY.headline,
      supporting: WELCOME_COPY.supporting,
      hasActions: true,
    }),
    'wrong-background',
  );
});

test('glass surface style is translucent warm-white without dark glass', () => {
  const glass = welcomeGlassStyle();
  assert.equal(glass.backgroundColor, WELCOME_TOKENS.glassFill);
  assert.ok(glass.backgroundColor.startsWith('rgba(255, 254, 252'));
  assert.equal(glass.borderRadius, 36);
  assert.equal(glass.borderWidth, 1.5);
});

test('Welcome screen source is interactive butter yellow glass — no photo hero', () => {
  const welcomeSource = fs.readFileSync(path.join(repoRoot, 'src/app/index.js'), 'utf8');
  const glassSource = fs.readFileSync(path.join(repoRoot, 'src/components/GlassSurface.js'), 'utf8');
  const orbitSource = fs.readFileSync(
    path.join(repoRoot, 'src/components/WelcomeNutritionOrbit.js'),
    'utf8',
  );

  assert.match(welcomeSource, /GlassSurface/);
  assert.match(welcomeSource, /ButterYellowAtmosphere/);
  assert.match(welcomeSource, /WelcomeNutritionOrbit/);
  assert.match(welcomeSource, /Your Nutrition/);
  assert.match(welcomeSource, /SmartNutrition|WELCOME_COPY\.brand/);
  assert.equal(
    /ImageBackground|welcomeHero|harvest-vegetable|floating-salad|PastelBackdrop|WelcomeIllustration|\.jpg/.test(
      welcomeSource,
    ),
    false,
  );
  assert.match(glassSource, /GlassSurface/);
  assert.match(glassSource, /WELCOME_TOKENS\.glassFill/);
  assert.match(WELCOME_TOKENS.glassFill, /rgba\(255, 254, 252/);
  assert.match(orbitSource, /Breakfast/);
  assert.match(orbitSource, /Lunch/);
  assert.match(orbitSource, /Dinner/);
  assert.deepEqual(
    WELCOME_ORBIT_MOMENTS.map((m) => m.id),
    ['breakfast', 'lunch', 'dinner', 'snack'],
  );

  for (const forbidden of FORBIDDEN_WELCOME_HEROES) {
    assert.equal(welcomeSource.includes(forbidden), false);
  }
});

test('responsive layout assumptions keep safe areas and compact tweaks', () => {
  const welcomeSource = fs.readFileSync(path.join(repoRoot, 'src/app/index.js'), 'utf8');
  assert.match(welcomeSource, /SafeAreaView/);
  assert.match(welcomeSource, /useWindowDimensions/);
  assert.match(welcomeSource, /height < 740/);
  assert.match(welcomeSource, /width < 360/);
});
