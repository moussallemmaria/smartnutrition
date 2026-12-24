// FR-083 (proposed) onboarding plan choice (D11, C5): after a new email account is created, the user may choose
// Premium or continue with Free. Pure helpers (no React) so the rules can be tested in Node.
//
// Rules kept here:
// - The choice is optional. "Continue with Free" makes no request: Free users have no subscription row.
// - "Get Premium" only opens the existing Premium screen; Premium starts only after the backend confirms the
//   payment with the provider. Nothing here marks a user Premium.
// - Shown only from the sign-up completion screen. Sign-in, Google sign-in and existing users never see it:
//   a Google session does not say whether the account is new, so no guess is made.

const { AUTH_ROUTES } = require('./authUi');

const PLAN_CHOICE_ROUTES = Object.freeze({
  screen: '/choose-plan',
  // Profile setup first (it creates the account record checkout needs), then the Premium screen.
  premium: '/profile/edit?returnTo=premium',
  free: AUTH_ROUTES.profileEdit,
  signIn: AUTH_ROUTES.signIn,
});

const PLAN_CHOICE_COPY = Object.freeze({
  title: 'Choose your SmartNutrition plan',
  subtitle: 'You can change your mind later in Profile → Premium.',
  premiumTitle: 'Premium',
  premiumPrice: 'USD 25 per month',
  premiumBody:
    'Unlimited AI assistant and food photo analysis, weekly nutrition reports, unlimited meal swaps, multi-day plan editing, and advanced budget, grocery and progress tools.',
  premiumNote:
    "You'll set up your profile first, then pay. Premium starts only after your payment is confirmed. Test payments only: no real money is charged.",
  getPremium: 'Get Premium',
  freeTitle: 'Free',
  freePrice: 'USD 0',
  freeBody:
    'Nutrition assessment, meal plans and basic tools. Each month: 5 AI assistant uses and 3 food photo analyses; one meal swap a day.',
  continueFree: 'Continue with Free',
  choosePlan: 'Choose your plan',
  // Email confirmation required: no session yet, so checkout waits until the user signs in.
  confirmEmailOffer:
    'Premium costs USD 25 per month. After you confirm your email and sign in, you can get it in Profile → Premium. Until then you are on the Free plan.',
});

/**
 * What the sign-up completion screen offers. With a session the user goes to the plan choice; without one
 * (email confirmation required) the offer is information only and the next step is signing in.
 */
function planOfferAfterSignUp(completed) {
  if (completed?.session) {
    return { kind: 'choose', primary: { title: PLAN_CHOICE_COPY.choosePlan, route: PLAN_CHOICE_ROUTES.screen } };
  }
  return { kind: 'info', note: PLAN_CHOICE_COPY.confirmEmailOffer, primary: null };
}

/** The two choices on the plan screen. Neither creates a subscription or payment by itself. */
function planChoices() {
  return [
    {
      key: 'premium',
      title: PLAN_CHOICE_COPY.premiumTitle,
      price: PLAN_CHOICE_COPY.premiumPrice,
      body: PLAN_CHOICE_COPY.premiumBody,
      note: PLAN_CHOICE_COPY.premiumNote,
      action: PLAN_CHOICE_COPY.getPremium,
      route: PLAN_CHOICE_ROUTES.premium,
    },
    {
      key: 'free',
      title: PLAN_CHOICE_COPY.freeTitle,
      price: PLAN_CHOICE_COPY.freePrice,
      body: PLAN_CHOICE_COPY.freeBody,
      note: null,
      action: PLAN_CHOICE_COPY.continueFree,
      route: PLAN_CHOICE_ROUTES.free,
    },
  ];
}

/** True when the Premium screen was opened from the onboarding plan choice. */
function isOnboardingVisit(params) {
  const from = Array.isArray(params?.from) ? params.from[0] : params?.from;
  return from === 'onboarding';
}

module.exports = {
  PLAN_CHOICE_ROUTES,
  PLAN_CHOICE_COPY,
  planOfferAfterSignUp,
  planChoices,
  isOnboardingVisit,
};
