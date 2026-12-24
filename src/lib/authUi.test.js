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
  AUTH_FONTS,
  authBackdropStops,
  authActionHref,
  describeAuthScreenLayout,
  describeAuthKeyboardBehavior,
  describeAuthVisualSystem,
} = require('./authUi');
const { ONBOARDING_TOKENS, ACTIVE_PALETTE } = require('./onboardingTheme');

const repoRoot = path.resolve(__dirname, '../..');
const validationSource = fs.readFileSync(path.join(repoRoot, 'src/validation.js'), 'utf8');

test('auth design tokens follow the active onboarding palette', () => {
  assert.equal(ACTIVE_PALETTE, 'videoWarmPastel');
  // 2026-12-08: auth uses the app's active palette (lib/palette.js): same page as Home, white fields.
  const palette = require('./palette').activeUiPalette();
  assert.equal(AUTH_COLORS.background, palette.page);
  assert.equal(AUTH_COLORS.butterYellow, ONBOARDING_TOKENS.butterYellow);
  assert.equal(AUTH_COLORS.butterYellow, '#FFDC95');
  assert.equal(AUTH_COLORS.glow, palette.sand);
  assert.equal(AUTH_COLORS.peach, palette.blush);
  assert.equal(AUTH_COLORS.inputSurface, '#FFFFFF');
  assert.equal(AUTH_COLORS.inputBorder, palette.lineStrong);
  assert.equal(AUTH_COLORS.focus, palette.sageInk);
  assert.equal(AUTH_COLORS.charcoal, ONBOARDING_TOKENS.charcoal);
  assert.equal(AUTH_COLORS.charcoal, '#252022');
  assert.equal(AUTH_COLORS.primaryButton, ONBOARDING_TOKENS.primaryButton);
  assert.equal(AUTH_COLORS.buttonText, ONBOARDING_TOKENS.primaryButtonText);
  assert.equal(AUTH_RADIUS.button, 22);
  assert.equal(AUTH_COPY.brand, 'SmartNutrition');
  assert.equal(AUTH_FONTS.regular, 'Poppins_400Regular');
});

test('auth visual system matches warm pastel glass direction', () => {
  assert.equal(
    describeAuthVisualSystem({
      warmPastelBackground: true,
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
      usesFoodPhotograph: false,
      charcoalPrimary: true,
      refinedButtons: true,
      hasGlassSurface: true,
    }),
    'ready',
  );
  assert.equal(
    describeAuthVisualSystem({
      warmPastelBackground: true,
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
  assert.equal(authActionHref('welcome'), '/welcome');
  assert.equal(authActionHref('home'), '/home');
  assert.equal(authActionHref('profileEdit'), '/profile/edit');
  assert.equal(AUTH_ROUTES.signUp, '/sign-up');
  assert.equal(AUTH_ROUTES.signIn, '/sign-in');
});

test('Sign Up copy and registration fields remain intact', () => {
  assert.equal(AUTH_COPY.signUp.title, 'Create your account');
  assert.ok(AUTH_COPY.signUp.subtitle.length > 10);
  assert.equal(AUTH_COPY.signUp.submit, 'Sign Up');
  assert.equal(AUTH_COPY.signUp.switchPrompt, 'Already have an account?');
  assert.equal(AUTH_COPY.signUp.switchAction, 'Sign In');
  assert.deepEqual(AUTH_FIELDS.signUp, ['fullName', 'email', 'password', 'confirmPassword']);
});

test('Sign In copy and login fields remain intact', () => {
  assert.equal(AUTH_COPY.signIn.title, 'Welcome back');
  assert.ok(AUTH_COPY.signIn.subtitle.length > 10);
  assert.equal(AUTH_COPY.signIn.submit, 'Sign In');
  assert.match(AUTH_COPY.signIn.switchPrompt, /development environment|account/i);
  assert.equal(AUTH_COPY.signIn.switchAction, 'Create account');
  assert.match(AUTH_COPY.success.confirmEmailBody, /confirm/i);
  assert.deepEqual(AUTH_FIELDS.signIn, ['email', 'password']);
});

test('Sign Up and Sign In still use the existing validation contract', () => {
  assert.match(validationSource, /export function validateSignUp/);
  assert.match(validationSource, /export function validateSignIn/);
  assert.match(validationSource, /export function normalizeAuthEmail/);
  assert.match(validationSource, /Enter a valid email address/);
  assert.match(validationSource, /Password must be at least 8 characters/);
  assert.match(validationSource, /The passwords do not match/);
  assert.match(validationSource, /Enter your password/);

  const signUpSource = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  const signInSource = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');
  assert.match(signUpSource, /validateSignUp\(values\)/);
  assert.match(signInSource, /validateSignIn\(values\)/);
  assert.match(signUpSource, /normalizeAuthEmail\(email\)/);
  assert.match(signInSource, /normalizeAuthEmail\(email\)/);
  assert.match(signUpSource, /await signUp\(values\)/);
  assert.match(signInSource, /await signIn\(values\)/);
  assert.match(signUpSource, /if \(submitting(?: \|\| oauthBusy)?\) return/);
  assert.match(signInSource, /if \(submitting(?: \|\| oauthBusy)?\) return/);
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

test('auth layout module and screens exist without breaking Welcome redesign', () => {
  const layout = path.join(repoRoot, 'src/components/AuthLayout.js');
  const signUp = path.join(repoRoot, 'src/app/sign-up.js');
  const signIn = path.join(repoRoot, 'src/app/sign-in.js');
  const welcome = path.join(repoRoot, 'src/app/welcome.js');
  const intro = path.join(repoRoot, 'src/app/index.js');

  assert.equal(fs.existsSync(layout), true);
  assert.equal(fs.existsSync(signUp), true);
  assert.equal(fs.existsSync(signIn), true);
  assert.equal(fs.existsSync(welcome), true);
  assert.equal(fs.existsSync(intro), true);

  const layoutSource = fs.readFileSync(layout, 'utf8');
  const signUpSource = fs.readFileSync(signUp, 'utf8');
  const signInSource = fs.readFileSync(signIn, 'utf8');
  const welcomeSource = fs.readFileSync(welcome, 'utf8');
  const introSource = fs.readFileSync(intro, 'utf8');

  assert.match(layoutSource, /export function AuthLayout/);
  assert.match(layoutSource, /GlassSurface/);
  assert.match(layoutSource, /ButterYellowAtmosphere/);
  assert.match(layoutSource, /Poppins/);
  assert.match(layoutSource, /Show password|Hide password|visibilityToggle/);
  assert.match(signUpSource, /AuthLayout/);
  assert.match(signInSource, /AuthLayout/);
  assert.match(signUpSource, /from '\.\.\/api\/auth'/);
  assert.match(signInSource, /from '\.\.\/api\/auth'/);
  // FR-083 (proposed) C5: a new account with a session goes to the optional plan choice first; its
  // "Continue with Free" leads to profile setup (src/lib/planChoiceUi.test.js).
  assert.match(signUpSource, /const offer = planOfferAfterSignUp\(completed\);/);
  assert.match(signUpSource, /router\.replace\(offer\.primary\.route\)/);
  assert.equal(require('./planChoiceUi').PLAN_CHOICE_ROUTES.free, AUTH_ROUTES.profileEdit);
  assert.match(signInSource, /router\.replace\(AUTH_ROUTES\.home\)/);
  assert.match(signInSource, /AUTH_ROUTES\.signUp/);

  assert.match(welcomeSource, /WelcomeHeroPlate/);
  assert.match(welcomeSource, /Your Nutrition|WELCOME_COPY\.headline/);
  assert.equal(welcomeSource.includes('AuthLayout'), false);
  assert.equal(welcomeSource.includes('GlassSurface'), false);
  assert.equal(/welcomeHero|ImageBackground|harvest-vegetable|PastelBackdrop/.test(welcomeSource), false);
  assert.match(introSource, /IntroSplash/);
  assert.match(layoutSource, /\/welcome/);
});

test('AuthLayout uses warm pastel glass and no food photograph', () => {
  const layoutSource = fs.readFileSync(path.join(repoRoot, 'src/components/AuthLayout.js'), 'utf8');
  const atmosphereSource = fs.readFileSync(path.join(repoRoot, 'src/components/ButterYellowAtmosphere.js'), 'utf8');
  assert.match(layoutSource, /GlassSurface/);
  assert.match(layoutSource, /ButterYellowAtmosphere/);
  // 2026-12-08: the auth backdrop uses the calm page color shared with Home.
  assert.match(atmosphereSource, /ui\.page/);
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

test('warm pastel wash stays solid without multi-pastel bands', () => {
  const wash = authBackdropStops();
  assert.equal(wash.colors[0], AUTH_COLORS.background);
  assert.equal(wash.colors[wash.colors.length - 1], AUTH_COLORS.background);
  assert.equal(wash.locations[0], 0);
  assert.equal(wash.locations[wash.locations.length - 1], 1);
});
