const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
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
} = require('./authUi');

const repoRoot = path.resolve(__dirname, '../..');
const validationSource = fs.readFileSync(path.join(repoRoot, 'src/validation.js'), 'utf8');

test('auth design tokens match Butter Yellow + glass Welcome system', () => {
  assert.equal(AUTH_COLORS.butterYellow, '#FFF4C7');
  assert.equal(AUTH_COLORS.background, '#FFF8E4');
  assert.equal(AUTH_COLORS.charcoal, '#252525');
  assert.equal(AUTH_COLORS.muted, '#696969');
  assert.equal(AUTH_COLORS.primaryButton, '#252525');
  assert.equal(AUTH_COLORS.buttonText, '#FFFEFC');
  assert.equal(AUTH_RADIUS.button, 22);
  assert.equal(AUTH_RADIUS.glass, 36);
  assert.equal(AUTH_COPY.brand, 'SmartNutrition');
});

test('auth visual system matches Welcome butter yellow glass direction', () => {
  assert.equal(
    describeAuthVisualSystem({
      butterYellowBackground: true,
      usesFoodPhotograph: false,
      charcoalPrimary: true,
      refinedButtons: true,
      hasGlassSurface: true,
    }),
    'ready',
  );
  assert.equal(
    describeAuthVisualSystem({
      butterYellowBackground: true,
      usesFoodPhotograph: true,
      charcoalPrimary: true,
      refinedButtons: true,
      hasGlassSurface: true,
    }),
    'forbidden-food-photograph',
  );
});

test('Sign Up and Sign In share branding and warm canvas layout contract', () => {
  for (const fields of [AUTH_FIELDS.signUp, AUTH_FIELDS.signIn]) {
    assert.equal(
      describeAuthScreenLayout({
        usesSharedLayout: true,
        matchesWelcomeBrand: true,
        creamBackground: true,
        softGreenPrimary: false,
        hasFloatingDevOverlay: false,
        fields,
        expectedFields: fields,
      }),
      'ready',
    );
  }

  assert.equal(
    describeAuthScreenLayout({
      usesSharedLayout: false,
      matchesWelcomeBrand: true,
      creamBackground: true,
      softGreenPrimary: false,
      hasFloatingDevOverlay: false,
      fields: AUTH_FIELDS.signIn,
      expectedFields: AUTH_FIELDS.signIn,
    }),
    'missing-shared-layout',
  );
});

test('auth navigation links keep Welcome and cross-screen routes', () => {
  assert.equal(authActionHref('signUp'), '/sign-up');
  assert.equal(authActionHref('signIn'), '/sign-in');
  assert.equal(authActionHref('welcome'), '/');
  assert.equal(authActionHref('home'), '/home');
  assert.equal(authActionHref('profileEdit'), '/profile/edit');
  assert.equal(AUTH_ROUTES.signUp, '/sign-up');
  assert.equal(AUTH_ROUTES.signIn, '/sign-in');
});

test('Sign Up copy and registration fields remain intact', () => {
  assert.equal(AUTH_COPY.signUp.title, 'Create Account');
  assert.ok(AUTH_COPY.signUp.subtitle.length > 10);
  assert.equal(AUTH_COPY.signUp.submit, 'Create Account');
  assert.equal(AUTH_COPY.signUp.switchAction, 'Sign In');
  assert.deepEqual(AUTH_FIELDS.signUp, ['fullName', 'email', 'password', 'confirmPassword']);
});

test('Sign In copy and login fields remain intact', () => {
  assert.equal(AUTH_COPY.signIn.title, 'Sign In');
  assert.ok(AUTH_COPY.signIn.subtitle.length > 10);
  assert.equal(AUTH_COPY.signIn.submit, 'Sign In');
  assert.equal(AUTH_COPY.signIn.switchAction, 'Create Account');
  assert.deepEqual(AUTH_FIELDS.signIn, ['email', 'password']);
});

test('Sign Up and Sign In still use the existing validation contract', () => {
  assert.match(validationSource, /export function validateSignUp/);
  assert.match(validationSource, /export function validateSignIn/);
  assert.match(validationSource, /Enter a valid email address/);
  assert.match(validationSource, /Password must be at least 8 characters/);
  assert.match(validationSource, /The passwords do not match/);
  assert.match(validationSource, /Enter your password/);

  const signUpSource = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  const signInSource = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');
  assert.match(signUpSource, /validateSignUp\(values\)/);
  assert.match(signInSource, /validateSignIn\(values\)/);
  assert.match(signUpSource, /await signUp\(values\)/);
  assert.match(signInSource, /await signIn\(values\)/);
  assert.match(signUpSource, /if \(submitting\) return/);
  assert.match(signInSource, /if \(submitting\) return/);
  assert.match(signUpSource, /loading=\{submitting\}/);
  assert.match(signInSource, /loading=\{submitting\}/);
});

test('keyboard and safe-area behavior contract is ready for both screens', () => {
  assert.equal(
    describeAuthKeyboardBehavior({
      keyboardAvoiding: true,
      scrollable: true,
      dismissOnDrag: true,
      persistTapsHandled: true,
      safeAreas: true,
    }),
    'ready',
  );
});

test('auth layout module and screens exist without breaking Welcome glass redesign', () => {
  const layout = path.join(repoRoot, 'src/components/AuthLayout.js');
  const signUp = path.join(repoRoot, 'src/app/sign-up.js');
  const signIn = path.join(repoRoot, 'src/app/sign-in.js');
  const welcome = path.join(repoRoot, 'src/app/index.js');

  assert.equal(fs.existsSync(layout), true);
  assert.equal(fs.existsSync(signUp), true);
  assert.equal(fs.existsSync(signIn), true);

  const layoutSource = fs.readFileSync(layout, 'utf8');
  const signUpSource = fs.readFileSync(signUp, 'utf8');
  const signInSource = fs.readFileSync(signIn, 'utf8');
  const welcomeSource = fs.readFileSync(welcome, 'utf8');

  assert.match(layoutSource, /export function AuthLayout/);
  assert.match(layoutSource, /GlassSurface/);
  assert.match(layoutSource, /ButterYellowAtmosphere/);
  assert.match(signUpSource, /AuthLayout/);
  assert.match(signInSource, /AuthLayout/);
  assert.match(signUpSource, /from '\.\.\/api\/auth'/);
  assert.match(signInSource, /from '\.\.\/api\/auth'/);
  assert.match(signUpSource, /router\.replace\(AUTH_ROUTES\.profileEdit\)/);
  assert.match(signInSource, /router\.replace\(AUTH_ROUTES\.home\)/);

  assert.match(welcomeSource, /GlassSurface/);
  assert.match(welcomeSource, /Your Nutrition/);
  assert.equal(welcomeSource.includes('AuthLayout'), false);
  assert.equal(/welcomeHero|ImageBackground|harvest-vegetable|PastelBackdrop/.test(welcomeSource), false);
});

test('AuthLayout uses butter yellow glass and no food photograph', () => {
  const layoutSource = fs.readFileSync(path.join(repoRoot, 'src/components/AuthLayout.js'), 'utf8');
  assert.match(layoutSource, /GlassSurface/);
  assert.match(layoutSource, /ButterYellowAtmosphere/);
  assert.equal(/welcomeHero|ImageBackground|harvest-vegetable|PastelBackdrop|\.jpg/.test(layoutSource), false);
});

test('auth screens do not introduce an app floating settings control', () => {
  const layoutSource = fs.readFileSync(path.join(repoRoot, 'src/components/AuthLayout.js'), 'utf8');
  const signUpSource = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  const signInSource = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');
  for (const source of [layoutSource, signUpSource, signInSource]) {
    assert.equal(/floating.*settings|DevSettings|devApiUrl/i.test(source), false);
  }
});

test('butter yellow wash stays solid without multi-pastel bands', () => {
  const wash = authBackdropStops();
  assert.equal(wash.colors[0], AUTH_COLORS.butterYellow);
  assert.equal(wash.colors[wash.colors.length - 1], AUTH_COLORS.butterYellow);
  assert.equal(wash.locations[0], 0);
  assert.equal(wash.locations[wash.locations.length - 1], 1);
});
