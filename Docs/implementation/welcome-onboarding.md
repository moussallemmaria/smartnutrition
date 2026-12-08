# Welcome Onboarding — Five-Screen App Introduction

## Summary

SmartNutrition keeps the existing animated opening splash and Welcome screen appearance unchanged. Both **Get Started** and **Sign In** route through the five-card introduction with a preserved destination. Authenticated users skip the introduction and go to Home.

## Preserved screens

| Screen | Route | Notes |
|--------|-------|--------|
| Animated intro splash | `/` | Unchanged; unauthenticated → `/welcome`, authenticated → `/home` |
| Welcome | `/welcome` | Branding, copy, and button labels unchanged; destinations now pass through introduction |

## Five introduction screens

Route: `/app-introduction` (`src/app/app-introduction/index.js`)

| # | Id | Heading | Illustration |
|---|----|---------|--------------|
| 1 | introduction | Meet your new nutrition companion! | Fresh produce arrangement |
| 2 | meal-planning | Meals made around you! | Personalized meal bowl |
| 3 | food-intelligence | Get to know your food! | Plate + magnifier + nutrition bars |
| 4 | progress-tracking | Celebrate every little step! | Water bottle + chart + steps |
| 5 | personalization | Let's make it yours! | Profile checklist + preference chips |

Each screen keeps: large illustration area, heading, description, progress dots / “n of 5”, Skip (one card), Back (hidden on card 1), Continue / destination CTA, horizontal swipe.

## Illustrations

Implemented in `src/components/AppIntroductionIllustrations.js` as five **distinct View compositions** (same technique as `WelcomeHeroPlate`):

- No shared mascot / character reused across cards
- Pastel palette from `ONBOARDING_TOKENS`
- No emoji, no `react-native-svg` dependency (Expo Go safe)
- Consistent stage size / soft glow / soft shadows

The previous `SmartNutritionMascot` component was removed.

## Navigation and auth state

| App state | Expected path |
|-----------|----------------|
| Opens, not authenticated | Splash → Welcome |
| Get Started | `/app-introduction?next=sign-up` → Create My Journey → `/sign-up` |
| Sign In | `/app-introduction?next=sign-in` → Sign In CTA → `/sign-in` |
| Completes Sign Up / Sign In | Existing authenticated flows |
| Opens while authenticated | Splash → Home |
| Signs out, opens again | Splash → Welcome → introduction again via Get Started / Sign In |
| Profile Replay | `/app-introduction?mode=replay` → Done → `/profile` |

Authenticated users who open `/app-introduction` without `mode=replay` are sent to `/home`.

## Persistence

- Introduction is **not** a one-time completed onboarding gate.
- Mid-flow card index is **never** persisted; every open starts at card 1.
- `appIntroductionStore.js` remains as a legacy local store but is **not** used to skip or gate the introduction.
- Auth session, profile, and meal plans are never modified by the introduction.

## Profile replay

**Replay App Introduction** remains on Profile for authenticated users who want to re-view the cards. It does not interfere with unauthenticated launch behavior.

## Tests

`src/lib/appIntroductionUi.test.js` covers distinct illustrations, destination preservation, auth gating, restart-at-card-1, splash/welcome preservation, and Profile replay.

Also updated: `welcomeUi.test.js`.

Run:

```bash
npm test
```

**Session results:** full frontend suite **301/301 passed**. No backend files modified.
