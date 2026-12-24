// FR-083 (proposed) onboarding plan choice (D11, C5). Pure helpers plus source checks of the screens.
// No network, payment or AI call.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./planChoiceUi');
const { AUTH_ROUTES } = require('./authUi');

const appDir = path.join(__dirname, '..', 'app');
const read = (...parts) => fs.readFileSync(path.join(appDir, ...parts), 'utf8');
const code = (source) => source.split('\n').filter((line) => !/^\s*(\/\/|\*|\/\*)/.test(line)).join('\n');

test('the plan choice offers Premium at USD 25 per month and Free, in that order', () => {
  const [premium, free] = ui.planChoices();
  assert.equal(ui.PLAN_CHOICE_COPY.title, 'Choose your SmartNutrition plan');
  assert.deepEqual([premium.key, free.key], ['premium', 'free']);
  assert.equal(premium.price, 'USD 25 per month');
  assert.equal(premium.action, 'Get Premium');
  assert.match(premium.note, /only after your payment is confirmed/);
  assert.match(premium.note, /no real money/);
  assert.equal(free.action, 'Continue with Free');
});

// iPhone finding 2026-12-24: checkout answered user_not_found because the account record is created only by
// the first profile save. Get Premium now runs profile setup first, which then opens the Premium screen.
test('Get Premium goes to profile setup first, which returns to the Premium screen', () => {
  const [premium] = ui.planChoices();
  assert.equal(premium.route, '/profile/edit?returnTo=premium');
  const { resolveReturnRoute } = require('./profileReturn');
  assert.equal(resolveReturnRoute(new URLSearchParams(premium.route.split('?')[1]).get('returnTo')), '/profile/subscription');
  assert.match(premium.note, /^You'll set up your profile first, then pay\./);
  assert.match(premium.note, /Premium starts only after your payment is confirmed/);
  // The onboarding marker on the Premium screen is still understood (older links).
  assert.equal(ui.isOnboardingVisit({ from: 'onboarding' }), true);
  assert.equal(ui.isOnboardingVisit({ from: ['onboarding'] }), true);
  assert.equal(ui.isOnboardingVisit({}), false);
  assert.equal(ui.isOnboardingVisit(undefined), false);
});

test('Continue with Free skips checkout and continues to profile setup', () => {
  const [, free] = ui.planChoices();
  assert.equal(free.route, AUTH_ROUTES.profileEdit);
  assert.equal(ui.PLAN_CHOICE_ROUTES.free, AUTH_ROUTES.profileEdit);
});

test('the plan screen calls no API, so choosing Free creates no subscription or payment', () => {
  const screen = code(read('choose-plan.js'));
  assert.doesNotMatch(screen, /from '\.\.\/api\//);
  assert.doesNotMatch(screen, /fetch\(|startPremiumCheckout|confirmPremiumCheckout|request\(/);
  // Both choices only navigate.
  assert.match(screen, /onPress=\{\(\) => router\.replace\(premium\.route\)\}/);
  assert.match(screen, /onPress=\{\(\) => router\.replace\(free\.route\)\}/);
  // No back button: the choice is made with one of the two buttons.
  assert.doesNotMatch(screen, /onBack=/);
});

test('leaving the Premium screen during onboarding continues to profile setup', () => {
  const screen = read('profile', 'subscription.js');
  assert.match(screen, /isOnboardingVisit\(useLocalSearchParams\(\)\)/);
  assert.match(screen, /if \(onboarding\) \{\s*router\.replace\(PLAN_CHOICE_ROUTES\.free\);/);
});

test('a new account with a session is sent to the plan choice', () => {
  const offer = ui.planOfferAfterSignUp({ session: { accessToken: 'x' }, requiresEmailConfirmation: false });
  assert.equal(offer.kind, 'choose');
  assert.deepEqual(offer.primary, { title: 'Choose your plan', route: '/choose-plan' });
});

test('email confirmation required: the offer is information only and the next step is signing in', () => {
  const offer = ui.planOfferAfterSignUp({ session: null, requiresEmailConfirmation: true });
  assert.equal(offer.kind, 'info');
  assert.equal(offer.primary, null);
  assert.match(offer.note, /USD 25 per month/);
  assert.match(offer.note, /confirm your email and sign in/);
  assert.match(offer.note, /Free plan/);
  const signUp = code(read('sign-up.js'));
  // Without a plan choice the existing "Go to sign in" button stays.
  assert.match(signUp, /offer\.kind === 'choose' \? \([\s\S]*?\) : \([\s\S]*?AUTH_COPY\.success\.goSignIn[\s\S]*?router\.replace\(AUTH_ROUTES\.signIn\)/);
  assert.match(signUp, /offer\.kind === 'info' \? <Text style=\{styles\.confirmBody\}>\{offer\.note\}<\/Text> : null/);
});

// Two ways in: the sign-up completion screen (sign-up returned a session) and, once, the first email sign-in
// after a sign-up without a session (src/lib/newRegistration.test.js).
test('only sign-up and the marked first sign-in lead to the plan choice', () => {
  const callers = [];
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.name.endsWith('.js') && /planOfferAfterSignUp|PLAN_CHOICE_ROUTES\.screen|['"]\/choose-plan/.test(code(fs.readFileSync(full, 'utf8')))) {
        callers.push(path.relative(appDir, full).replace(/\\/g, '/'));
      }
    }
  };
  walk(appDir);
  assert.deepEqual(callers.sort(), ['sign-in.js', 'sign-up.js']);
  const signUp = code(read('sign-up.js'));
  assert.match(signUp, /const offer = planOfferAfterSignUp\(completed\);/);
  // Sign-in reaches it only when the one-time new-registration marker matches.
  assert.match(code(read('sign-in.js')), /router\.replace\(firstSignIn \? PLAN_CHOICE_ROUTES\.screen : AUTH_ROUTES\.home\)/);
});

test('Google sign-up and sign-in skip the offer: a Google session does not say whether the account is new', () => {
  const signUp = code(read('sign-up.js'));
  const oauth = signUp.slice(signUp.indexOf('const startOAuth'), signUp.indexOf('const startOAuth') + 600);
  assert.match(oauth, /router\.replace\(AUTH_ROUTES\.home\)/);
  assert.doesNotMatch(oauth, /choose-plan|planOffer/);
  const signIn = code(read('sign-in.js'));
  const signInOauth = signIn.slice(signIn.indexOf('const startOAuth'), signIn.indexOf('const startOAuth') + 700);
  assert.match(signInOauth, /router\.replace\(AUTH_ROUTES\.home\)/);
  assert.doesNotMatch(signInOauth, /choose-plan|planOffer|PLAN_CHOICE_ROUTES|consumeFor/);
});

test('existing users are not sent through the plan choice again', () => {
  // Sign-in without a matching new-registration marker goes Home (src/lib/newRegistration.test.js).
  for (const file of ['index.js', 'home.js', 'welcome.js']) {
    assert.doesNotMatch(code(read(file)), /choose-plan|planOffer|planChoice/, file);
  }
});

test('Continue with Free is unchanged: plain profile setup with no Premium return', () => {
  const [, free] = ui.planChoices();
  assert.equal(free.route, '/profile/edit');
  assert.doesNotMatch(free.route, /returnTo/);
  assert.match(code(read('choose-plan.js')), /router\.replace\(free\.route\)/);
});
