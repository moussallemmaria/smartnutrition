const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACTIVE_PALETTE,
  BOTANICAL_PALETTE,
  SOFT_BOTANICAL_PALETTE,
  FRESH_BOTANICAL_PALETTE,
  HONEY_LINDEN_PALETTE,
  SOFT_PEACH_PALETTE,
  VIDEO_WARM_PASTEL_PALETTE,
  BUTTER_YELLOW_TOKENS,
  ONBOARDING_TOKENS,
  resolveOnboardingTokens,
} = require('./onboardingTheme');

const repoRoot = path.resolve(__dirname, '../..');

test('video warm pastel experiment is the active palette', () => {
  assert.equal(ACTIVE_PALETTE, 'videoWarmPastel');
  assert.equal(VIDEO_WARM_PASTEL_PALETTE.warmBackground, '#FFF9F4');
  assert.equal(VIDEO_WARM_PASTEL_PALETTE.goldenButter, '#FFDC95');
  assert.equal(VIDEO_WARM_PASTEL_PALETTE.softCream, '#FFF0D5');
  assert.equal(VIDEO_WARM_PASTEL_PALETTE.paleYellow, '#FBECCC');
  assert.equal(VIDEO_WARM_PASTEL_PALETTE.lightPeach, '#FBECE0');
  assert.equal(VIDEO_WARM_PASTEL_PALETTE.mutedCreamSage, '#F3EED2');
  assert.equal(VIDEO_WARM_PASTEL_PALETTE.charcoal, '#252022');
  assert.equal(ONBOARDING_TOKENS.id, 'videoWarmPastel');
  assert.equal(ONBOARDING_TOKENS.background, '#FFF9F4');
  assert.equal(ONBOARDING_TOKENS.accent, '#FFDC95');
  assert.equal(ONBOARDING_TOKENS.glow, '#FBECCC');
  assert.equal(ONBOARDING_TOKENS.blobA, '#FFDC95');
  assert.equal(ONBOARDING_TOKENS.blobB, '#FFF0D5');
  assert.equal(ONBOARDING_TOKENS.peach, '#FBECE0');
  assert.equal(ONBOARDING_TOKENS.green, '#F3EED2');
  assert.equal(ONBOARDING_TOKENS.primaryButton, '#252022');
  assert.equal(ONBOARDING_TOKENS.charcoal, '#252022');
});

test('soft peach remains available for comparison', () => {
  const softPeach = resolveOnboardingTokens('softPeach');
  assert.equal(SOFT_PEACH_PALETTE.softPeach, '#FFECE1');
  assert.equal(softPeach.id, 'softPeach');
  assert.equal(softPeach.accent, '#FFECE1');
  assert.equal(softPeach.background, '#FFFEFC');
});

test('honey and linden remains available for comparison', () => {
  const honey = resolveOnboardingTokens('honeyLinden');
  assert.equal(HONEY_LINDEN_PALETTE.froth, '#FFFBF2');
  assert.equal(honey.id, 'honeyLinden');
  assert.equal(honey.background, '#FFFBF2');
  assert.equal(honey.accent, '#FEE099');
});

test('fresh botanical remains available for comparison', () => {
  const fresh = resolveOnboardingTokens('freshBotanical');
  assert.equal(FRESH_BOTANICAL_PALETTE.leafGreen, '#A3C45C');
  assert.equal(fresh.id, 'freshBotanical');
  assert.equal(fresh.background, '#DFFFCE');
  assert.equal(fresh.accent, '#A3C45C');
});

test('soft botanical remains available for comparison', () => {
  const soft = resolveOnboardingTokens('softBotanical');
  assert.equal(SOFT_BOTANICAL_PALETTE.softSage, '#AEC6A8');
  assert.equal(soft.id, 'softBotanical');
  assert.equal(soft.background, '#FAF9F2');
  assert.equal(soft.accent, '#AEC6A8');
  assert.equal(soft.primaryButton, '#6F8D6B');
});

test('previous botanical greens remain available for comparison', () => {
  const pine = resolveOnboardingTokens('deepPine');
  const olive = resolveOnboardingTokens('forestOlive');
  const sage = resolveOnboardingTokens('sageGreen');
  const light = resolveOnboardingTokens('lightSage');

  assert.equal(BOTANICAL_PALETTE.deepPine, '#162D18');
  assert.equal(BOTANICAL_PALETTE.forestOlive, '#475E37');
  assert.equal(BOTANICAL_PALETTE.sageGreen, '#7E9A77');
  assert.equal(BOTANICAL_PALETTE.lightSage, '#BDC8B3');
  assert.equal(pine.accent, '#162D18');
  assert.equal(olive.accent, '#475E37');
  assert.equal(sage.accent, '#7E9A77');
  assert.equal(light.accent, '#BDC8B3');
  assert.equal(pine.background, '#EEEED3');
  assert.equal(olive.background, '#EEEED3');
  assert.equal(sage.background, '#EEEED3');
  assert.equal(light.background, '#EEEED3');
});

test('butter yellow alternative remains available for comparison', () => {
  const butter = resolveOnboardingTokens('butterYellow');
  assert.equal(butter.id, 'butterYellow');
  assert.equal(butter.background, '#FFF8E4');
  assert.equal(butter.accent, '#FFF4C7');
  assert.equal(BUTTER_YELLOW_TOKENS.background, '#FFF8E4');
});

test('intro and welcome consume the shared onboarding theme', () => {
  const intro = fs.readFileSync(path.join(repoRoot, 'src/lib/introSplashUi.js'), 'utf8');
  const splash = fs.readFileSync(path.join(repoRoot, 'src/components/IntroSplash.js'), 'utf8');
  const welcome = fs.readFileSync(path.join(repoRoot, 'src/app/welcome.js'), 'utf8');
  const atmosphere = fs.readFileSync(path.join(repoRoot, 'src/components/WelcomeAtmosphere.js'), 'utf8');
  const theme = fs.readFileSync(path.join(repoRoot, 'src/lib/onboardingTheme.js'), 'utf8');

  assert.match(intro, /ONBOARDING_TOKENS/);
  assert.match(splash, /INTRO_TOKENS\.markCore|INTRO_TOKENS\.blobA/);
  assert.match(welcome, /ONBOARDING_TOKENS/);
  // 2026-12-08: the Welcome backdrop moved to the calm page color shared with Home.
  assert.match(atmosphere, /ui\.page/);
  assert.match(theme, /ACTIVE_PALETTE/);
  assert.match(theme, /videoWarmPastel/);
  assert.equal(/theme selector|ThemePicker|setActiveTheme/i.test(theme), false);
});
