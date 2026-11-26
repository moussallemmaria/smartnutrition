/**
 * Shared Intro Splash + Get Started color experiment config.
 *
 * Switch palettes by changing ONLY this one value:
 *   ACTIVE_PALETTE
 *
 * Reload the Expo app after changing. No in-app theme picker.
 */

/**
 * @typedef {'butterYellow' | 'deepPine' | 'forestOlive' | 'sageGreen' | 'lightSage' | 'softBotanical' | 'freshBotanical' | 'honeyLinden' | 'softPeach' | 'videoWarmPastel'} OnboardingPaletteId
 */

/**
 * Active preview palette.
 * butterYellow · deepPine · forestOlive · sageGreen · lightSage · softBotanical · freshBotanical · honeyLinden · softPeach · videoWarmPastel
 */
const ACTIVE_PALETTE = /** @type {OnboardingPaletteId} */ ('videoWarmPastel');

/** Previous botanical-green experiment family (soft cream + stronger greens). */
const BOTANICAL_PALETTE = Object.freeze({
  deepPine: '#162D18',
  forestOlive: '#475E37',
  sageGreen: '#7E9A77',
  lightSage: '#BDC8B3',
  softCream: '#EEEED3',
});

/** Soft Botanical experiment — pastel sage on warm ivory. */
const SOFT_BOTANICAL_PALETTE = Object.freeze({
  softSage: '#AEC6A8', // Main Sage — dominant accent
  paleMint: '#E3EDE0',
  eucalyptus: '#91AD8D',
  mutedSage: '#6F8D6B',
  warmIvory: '#FAF9F2',
  darkCharcoal: '#252525',
});

/** Fresh Botanical experiment — lively mint, leaf green, citrus accent. */
const FRESH_BOTANICAL_PALETTE = Object.freeze({
  freshMint: '#DFFFCE',
  lemonSage: '#E4E79A',
  leafGreen: '#A3C45C',
  oliveGreen: '#668643',
  citrusOrange: '#F8AF47',
  warmIvory: '#FAF9F2',
  darkCharcoal: '#252525',
});

/** Honey & Linden experiment — creamy froth with warm honey and soft green. */
const HONEY_LINDEN_PALETTE = Object.freeze({
  froth: '#FFFBF2',
  honey: '#FEE099',
  linden: '#CAD182',
  persimmon: '#E88D5F',
  darkCharcoal: '#252525',
});

/** Soft Peach experiment — original SmartNutrition design-system peach direction. */
const SOFT_PEACH_PALETTE = Object.freeze({
  softPeach: '#FFECE1',
  warmWhite: '#FFFEFC',
  butterYellow: '#FFF4C7',
  softGreen: '#E5F3DC',
  babyBlue: '#E3F1FF',
  babyPink: '#FCE5EE',
  lavender: '#EEE7FA',
  charcoal: '#252525',
});

/** Video Warm Pastel — colors matched to the attached warm-pastel reference video. */
const VIDEO_WARM_PASTEL_PALETTE = Object.freeze({
  warmBackground: '#FFF9F4',
  goldenButter: '#FFDC95',
  softCream: '#FFF0D5',
  paleYellow: '#FBECCC',
  lightPeach: '#FBECE0',
  mutedCreamSage: '#F3EED2',
  charcoal: '#252022',
});

const BUTTER_YELLOW_TOKENS = Object.freeze({
  id: 'butterYellow',
  background: '#FFF8E4',
  cream: '#FFFEFC',
  accent: '#FFF4C7',
  accentDeep: '#FFE59A',
  accentSoft: '#FFF4C7',
  secondary: '#FFECE1',
  surfaceSoft: '#E5F3DC',
  lavender: '#EEE7FA',
  blue: '#E3F1FF',
  peach: '#FFECE1',
  green: '#E5F3DC',
  charcoal: '#252525',
  muted: '#696969',
  primaryButton: '#252525',
  primaryButtonText: '#FFFEFC',
  orbit: 'rgba(201, 181, 122, 0.35)',
  orbitSoft: 'rgba(255, 254, 252, 0.75)',
  orbitInner: 'rgba(201, 181, 122, 0.28)',
  shadow: '#C9B57A',
  markCore: '#FFE59A',
  markLeaf: '#7E9A77',
  glow: '#FFF4C7',
  blobA: '#FFF4C7',
  blobB: '#FFECE1',
  blobC: '#E5F3DC',
  blobD: '#EEE7FA',
  plateRim: 'rgba(201, 181, 122, 0.28)',
  plateRimFill: 'rgba(255,244,199,0.28)',
  plateWell: 'rgba(255,254,252,0.72)',
  mealGreens: Object.freeze(['#D7EBC8', '#C5DFB0', '#E5F3DC']),
  mealBroccoli: Object.freeze(['#B5D39A', '#9DC484', '#C8E0B4']),
  mealStem: '#C5DFB0',
  mealGrain: '#FFE59A',
  mealGrainEdge: '#F5D78A',
  mealGrainSpeck: '#FFF8E4',
  mealProtein: '#FFD4C2',
  mealProteinEdge: '#F5BFA8',
  mealTomato: '#F5C4C0',
  mealTomatoEdge: '#E8A8A4',
  mealAvocado: '#C5DFB0',
  mealAvocadoEdge: '#9DC484',
  mealPit: '#C4A484',
  mealCucumber: Object.freeze(['#D7EBC8', '#E5F3DC']),
  mealLemon: '#FFF4C7',
  mealLemonEdge: '#FFE59A',
  // Aliases used by Welcome screens previously keyed as butterYellow/butterDeep
  butterYellow: '#FFF4C7',
  butterDeep: '#FFE59A',
  buttonRadius: 22,
});

function hexToRgba(hex, alpha) {
  const raw = hex.replace('#', '');
  const value = raw.length === 3
    ? raw.split('').map((c) => c + c).join('')
    : raw;
  const n = Number.parseInt(value, 16);
  const r = (n >> 16) & 255;
  const g = (n >> 8) & 255;
  const b = n & 255;
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}

function buildBotanicalTokens(dominantKey) {
  const p = BOTANICAL_PALETTE;
  const dominant = p[dominantKey] || p.sageGreen;
  const cream = p.softCream;
  const light = p.lightSage;
  const sage = p.sageGreen;
  const olive = p.forestOlive;
  const pine = p.deepPine;

  // Keep the screen light: cream background even when the dominant accent is dark.
  const button = dominantKey === 'lightSage' || dominantKey === 'sageGreen' ? olive : pine;
  const buttonText = cream;
  const text = pine;
  const muted = olive;

  return Object.freeze({
    id: dominantKey,
    botanicalDominant: dominantKey,
    background: cream,
    cream,
    accent: dominant,
    accentDeep: olive,
    accentSoft: light,
    secondary: olive,
    surfaceSoft: light,
    lavender: light,
    blue: light,
    peach: light,
    green: light,
    charcoal: text,
    muted,
    primaryButton: button,
    primaryButtonText: buttonText,
    orbit: hexToRgba(dominant, 0.38),
    orbitSoft: hexToRgba(light, 0.85),
    orbitInner: hexToRgba(olive, 0.32),
    shadow: olive,
    markCore: dominant,
    markLeaf: dominantKey === 'deepPine' ? sage : pine,
    glow: light,
    blobA: light,
    blobB: hexToRgba(sage, 0.55),
    blobC: hexToRgba(olive, 0.28),
    blobD: hexToRgba(dominant, 0.22),
    plateRim: hexToRgba(olive, 0.28),
    plateRimFill: hexToRgba(light, 0.45),
    plateWell: 'rgba(255,254,252,0.78)',
    mealGreens: Object.freeze([light, sage, cream]),
    mealBroccoli: Object.freeze([sage, olive, light]),
    mealStem: light,
    mealGrain: cream,
    mealGrainEdge: light,
    mealGrainSpeck: '#FFFEFC',
    mealProtein: '#E8D9C8',
    mealProteinEdge: light,
    mealTomato: '#E5C9C0',
    mealTomatoEdge: '#D4B0A6',
    mealAvocado: sage,
    mealAvocadoEdge: olive,
    mealPit: olive,
    mealCucumber: Object.freeze([light, cream]),
    mealLemon: cream,
    mealLemonEdge: light,
    butterYellow: light,
    butterDeep: dominant,
    buttonRadius: 22,
  });
}

function buildSoftBotanicalTokens() {
  const p = SOFT_BOTANICAL_PALETTE;
  const ivory = p.warmIvory;
  const mint = p.paleMint;
  const soft = p.softSage;
  const eucalyptus = p.eucalyptus;
  const muted = p.mutedSage;
  const charcoal = p.darkCharcoal;

  return Object.freeze({
    id: 'softBotanical',
    background: ivory,
    cream: ivory,
    accent: soft,
    accentDeep: eucalyptus,
    accentSoft: mint,
    secondary: eucalyptus,
    surfaceSoft: mint,
    lavender: mint,
    blue: mint,
    peach: mint,
    green: soft,
    charcoal,
    muted,
    primaryButton: muted,
    primaryButtonText: ivory,
    orbit: hexToRgba(eucalyptus, 0.42),
    orbitSoft: hexToRgba(mint, 0.9),
    orbitInner: hexToRgba(soft, 0.4),
    shadow: eucalyptus,
    markCore: soft,
    markLeaf: muted,
    glow: mint,
    blobA: mint,
    blobB: hexToRgba(soft, 0.55),
    blobC: hexToRgba(eucalyptus, 0.28),
    blobD: hexToRgba(soft, 0.2),
    plateRim: hexToRgba(eucalyptus, 0.3),
    plateRimFill: hexToRgba(mint, 0.55),
    plateWell: 'rgba(255,254,252,0.82)',
    // Meal stays colorful/recognizable; greens lean soft botanical.
    mealGreens: Object.freeze([soft, eucalyptus, mint]),
    mealBroccoli: Object.freeze([eucalyptus, muted, soft]),
    mealStem: soft,
    mealGrain: '#F0E6C8',
    mealGrainEdge: eucalyptus,
    mealGrainSpeck: ivory,
    mealProtein: '#E8D9C8',
    mealProteinEdge: '#D4C4B0',
    mealTomato: '#E5C9C0',
    mealTomatoEdge: '#D4B0A6',
    mealAvocado: eucalyptus,
    mealAvocadoEdge: muted,
    mealPit: '#C4A484',
    mealCucumber: Object.freeze([soft, mint]),
    mealLemon: '#F3EBD0',
    mealLemonEdge: eucalyptus,
    butterYellow: soft,
    butterDeep: soft,
    buttonRadius: 22,
  });
}

const SOFT_BOTANICAL_TOKENS = buildSoftBotanicalTokens();

function buildFreshBotanicalTokens() {
  const p = FRESH_BOTANICAL_PALETTE;
  const mint = p.freshMint;
  const lemon = p.lemonSage;
  const leaf = p.leafGreen;
  const olive = p.oliveGreen;
  const citrus = p.citrusOrange;
  const ivory = p.warmIvory;
  const charcoal = p.darkCharcoal;

  return Object.freeze({
    id: 'freshBotanical',
    background: mint,
    cream: ivory,
    accent: leaf,
    accentDeep: olive,
    accentSoft: lemon,
    secondary: olive,
    surfaceSoft: lemon,
    lavender: lemon,
    blue: mint,
    // Citrus only as a small decorative highlight (intro dots / sparse accents).
    peach: citrus,
    green: leaf,
    charcoal,
    muted: olive,
    primaryButton: olive,
    primaryButtonText: ivory,
    orbit: hexToRgba(leaf, 0.4),
    orbitSoft: hexToRgba(ivory, 0.82),
    orbitInner: hexToRgba(olive, 0.3),
    shadow: olive,
    markCore: leaf,
    markLeaf: olive,
    glow: lemon,
    blobA: lemon,
    blobB: hexToRgba(leaf, 0.35),
    blobC: hexToRgba(olive, 0.22),
    blobD: hexToRgba(citrus, 0.22),
    plateRim: hexToRgba(olive, 0.28),
    plateRimFill: hexToRgba(lemon, 0.4),
    plateWell: 'rgba(250,249,242,0.88)',
    // Meal stays colorful; plate greens lean leaf/olive, citrus used sparingly on lemon.
    mealGreens: Object.freeze([leaf, mint, lemon]),
    mealBroccoli: Object.freeze([leaf, olive, mint]),
    mealStem: leaf,
    mealGrain: lemon,
    mealGrainEdge: leaf,
    mealGrainSpeck: ivory,
    mealProtein: '#E8D9C8',
    mealProteinEdge: '#D4C4B0',
    mealTomato: '#E5C9C0',
    mealTomatoEdge: '#D4B0A6',
    mealAvocado: leaf,
    mealAvocadoEdge: olive,
    mealPit: '#C4A484',
    mealCucumber: Object.freeze([mint, leaf]),
    mealLemon: lemon,
    mealLemonEdge: citrus,
    butterYellow: lemon,
    butterDeep: leaf,
    buttonRadius: 22,
  });
}

const FRESH_BOTANICAL_TOKENS = buildFreshBotanicalTokens();

function buildHoneyLindenTokens() {
  const p = HONEY_LINDEN_PALETTE;
  const froth = p.froth;
  const honey = p.honey;
  const linden = p.linden;
  const persimmon = p.persimmon;
  const charcoal = p.darkCharcoal;

  return Object.freeze({
    id: 'honeyLinden',
    background: froth,
    cream: froth,
    accent: honey,
    accentDeep: linden,
    accentSoft: honey,
    secondary: linden,
    surfaceSoft: honey,
    lavender: honey,
    blue: froth,
    // Persimmon only as a small decorative highlight.
    peach: persimmon,
    green: linden,
    charcoal,
    muted: '#6F6A5E',
    primaryButton: charcoal,
    primaryButtonText: froth,
    orbit: hexToRgba(honey, 0.45),
    orbitSoft: hexToRgba(froth, 0.88),
    orbitInner: hexToRgba(linden, 0.32),
    shadow: '#C9B57A',
    markCore: honey,
    markLeaf: linden,
    glow: honey,
    blobA: honey,
    blobB: hexToRgba(linden, 0.4),
    blobC: hexToRgba(honey, 0.28),
    blobD: hexToRgba(persimmon, 0.2),
    plateRim: hexToRgba(linden, 0.3),
    plateRimFill: hexToRgba(honey, 0.42),
    plateWell: 'rgba(255,251,242,0.9)',
    mealGreens: Object.freeze([linden, '#D7EBC8', honey]),
    mealBroccoli: Object.freeze([linden, '#9DC484', '#C8E0B4']),
    mealStem: linden,
    mealGrain: honey,
    mealGrainEdge: '#F0C96A',
    mealGrainSpeck: froth,
    mealProtein: '#E8D9C8',
    mealProteinEdge: '#D4C4B0',
    mealTomato: '#E8B5A0',
    mealTomatoEdge: persimmon,
    mealAvocado: linden,
    mealAvocadoEdge: '#9CAA5E',
    mealPit: '#C4A484',
    mealCucumber: Object.freeze([linden, froth]),
    mealLemon: honey,
    mealLemonEdge: persimmon,
    butterYellow: honey,
    butterDeep: honey,
    buttonRadius: 22,
  });
}

const HONEY_LINDEN_TOKENS = buildHoneyLindenTokens();

function buildSoftPeachTokens() {
  const p = SOFT_PEACH_PALETTE;
  const peach = p.softPeach;
  const white = p.warmWhite;
  const butter = p.butterYellow;
  const green = p.softGreen;
  const blue = p.babyBlue;
  const pink = p.babyPink;
  const lavender = p.lavender;
  const charcoal = p.charcoal;

  return Object.freeze({
    id: 'softPeach',
    // Soft Peach leads; Warm White keeps the canvas calm (not all-pink).
    background: white,
    cream: white,
    accent: peach,
    accentDeep: butter,
    accentSoft: peach,
    secondary: peach,
    surfaceSoft: peach,
    lavender,
    blue,
    peach,
    green,
    charcoal,
    muted: '#696969',
    primaryButton: charcoal,
    primaryButtonText: white,
    orbit: hexToRgba(peach, 0.5),
    orbitSoft: hexToRgba(white, 0.88),
    orbitInner: hexToRgba(butter, 0.35),
    shadow: '#C9B57A',
    markCore: peach,
    markLeaf: green,
    glow: peach,
    blobA: peach,
    blobB: hexToRgba(butter, 0.45),
    blobC: hexToRgba(green, 0.35),
    blobD: hexToRgba(lavender, 0.4),
    plateRim: hexToRgba(peach, 0.45),
    plateRimFill: hexToRgba(peach, 0.35),
    plateWell: 'rgba(255,254,252,0.86)',
    mealGreens: Object.freeze([green, '#D7EBC8', peach]),
    mealBroccoli: Object.freeze(['#B5D39A', '#9DC484', green]),
    mealStem: green,
    mealGrain: butter,
    mealGrainEdge: '#F5D78A',
    mealGrainSpeck: white,
    mealProtein: peach,
    mealProteinEdge: '#F5BFA8',
    mealTomato: '#F5C4C0',
    mealTomatoEdge: '#E8A8A4',
    mealAvocado: green,
    mealAvocadoEdge: '#9DC484',
    mealPit: '#C4A484',
    mealCucumber: Object.freeze([green, white]),
    mealLemon: butter,
    mealLemonEdge: peach,
    butterYellow: butter,
    butterDeep: peach,
    buttonRadius: 22,
  });
}

const SOFT_PEACH_TOKENS = buildSoftPeachTokens();

function buildVideoWarmPastelTokens() {
  const p = VIDEO_WARM_PASTEL_PALETTE;
  const bg = p.warmBackground;
  const golden = p.goldenButter;
  const cream = p.softCream;
  const pale = p.paleYellow;
  const peach = p.lightPeach;
  const sage = p.mutedCreamSage;
  const charcoal = p.charcoal;

  return Object.freeze({
    id: 'videoWarmPastel',
    background: bg,
    cream: bg,
    accent: golden,
    accentDeep: cream,
    accentSoft: pale,
    secondary: peach,
    surfaceSoft: pale,
    lavender: sage,
    blue: cream,
    peach,
    green: sage,
    charcoal,
    muted: '#6B655C',
    primaryButton: charcoal,
    primaryButtonText: bg,
    orbit: hexToRgba(golden, 0.42),
    orbitSoft: hexToRgba(bg, 0.88),
    orbitInner: hexToRgba(cream, 0.4),
    shadow: '#D4B878',
    markCore: golden,
    markLeaf: sage,
    glow: pale,
    // Large atmospheric shapes: Golden Butter + Soft Cream.
    blobA: golden,
    blobB: cream,
    blobC: hexToRgba(peach, 0.55),
    blobD: hexToRgba(sage, 0.5),
    plateRim: hexToRgba(golden, 0.35),
    plateRimFill: hexToRgba(pale, 0.5),
    plateWell: 'rgba(255,249,244,0.9)',
    // Meal stays natural; atmosphere uses pale yellow / soft cream support.
    mealGreens: Object.freeze(['#D7EBC8', '#C5DFB0', sage]),
    mealBroccoli: Object.freeze(['#B5D39A', '#9DC484', '#C8E0B4']),
    mealStem: '#C5DFB0',
    mealGrain: golden,
    mealGrainEdge: '#F0C96A',
    mealGrainSpeck: cream,
    mealProtein: peach,
    mealProteinEdge: '#F0D8C8',
    mealTomato: '#F5C4C0',
    mealTomatoEdge: '#E8A8A4',
    mealAvocado: '#C5DFB0',
    mealAvocadoEdge: '#9DC484',
    mealPit: '#C4A484',
    mealCucumber: Object.freeze(['#D7EBC8', sage]),
    mealLemon: cream,
    mealLemonEdge: golden,
    butterYellow: golden,
    butterDeep: golden,
    buttonRadius: 22,
  });
}

const VIDEO_WARM_PASTEL_TOKENS = buildVideoWarmPastelTokens();

const BOTANICAL_GREEN_IDS = Object.freeze([
  'deepPine',
  'forestOlive',
  'sageGreen',
  'lightSage',
]);

/**
 * Resolve tokens for a palette id.
 * @param {OnboardingPaletteId} [paletteId]
 */
function resolveOnboardingTokens(paletteId = ACTIVE_PALETTE) {
  if (paletteId === 'videoWarmPastel') {
    return VIDEO_WARM_PASTEL_TOKENS;
  }
  if (paletteId === 'softPeach') {
    return SOFT_PEACH_TOKENS;
  }
  if (paletteId === 'honeyLinden') {
    return HONEY_LINDEN_TOKENS;
  }
  if (paletteId === 'freshBotanical') {
    return FRESH_BOTANICAL_TOKENS;
  }
  if (paletteId === 'softBotanical') {
    return SOFT_BOTANICAL_TOKENS;
  }
  if (paletteId === 'butterYellow') {
    return BUTTER_YELLOW_TOKENS;
  }
  if (BOTANICAL_GREEN_IDS.includes(paletteId)) {
    return buildBotanicalTokens(paletteId);
  }
  return VIDEO_WARM_PASTEL_TOKENS;
}

/** @deprecated Prefer ACTIVE_PALETTE — kept so older call sites still compile during experiments. */
const ACTIVE_THEME = ACTIVE_PALETTE === 'butterYellow'
  ? 'butterYellow'
  : ACTIVE_PALETTE === 'softBotanical'
    || ACTIVE_PALETTE === 'freshBotanical'
    || ACTIVE_PALETTE === 'honeyLinden'
    || ACTIVE_PALETTE === 'softPeach'
    || ACTIVE_PALETTE === 'videoWarmPastel'
    ? ACTIVE_PALETTE
    : 'botanicalGreen';

/** @deprecated Prefer ACTIVE_PALETTE. */
const ACTIVE_BOTANICAL_GREEN = BOTANICAL_GREEN_IDS.includes(ACTIVE_PALETTE)
  ? ACTIVE_PALETTE
  : 'sageGreen';

const ONBOARDING_TOKENS = resolveOnboardingTokens();

module.exports = {
  ACTIVE_PALETTE,
  ACTIVE_THEME,
  ACTIVE_BOTANICAL_GREEN,
  BOTANICAL_PALETTE,
  SOFT_BOTANICAL_PALETTE,
  SOFT_BOTANICAL_TOKENS,
  FRESH_BOTANICAL_PALETTE,
  FRESH_BOTANICAL_TOKENS,
  HONEY_LINDEN_PALETTE,
  HONEY_LINDEN_TOKENS,
  SOFT_PEACH_PALETTE,
  SOFT_PEACH_TOKENS,
  VIDEO_WARM_PASTEL_PALETTE,
  VIDEO_WARM_PASTEL_TOKENS,
  BUTTER_YELLOW_TOKENS,
  BOTANICAL_GREEN_IDS,
  ONBOARDING_TOKENS,
  resolveOnboardingTokens,
  buildBotanicalTokens,
  buildSoftBotanicalTokens,
  buildFreshBotanicalTokens,
  buildHoneyLindenTokens,
  buildSoftPeachTokens,
  buildVideoWarmPastelTokens,
  hexToRgba,
};
