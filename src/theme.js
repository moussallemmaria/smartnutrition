// Mirrors the design tokens in wwwroot/css/sn-design.css.
export const colors = {
  yellow: '#FFF4C7',
  blue: '#E3F1FF',
  green: '#E5F3DC',
  pink: '#FCE5EE',
  lavender: '#EEE7FA',
  peach: '#FFECE1',
  background: '#FFFEFC',
  text: '#252525',
  muted: '#696969',
  border: '#EEE9E5',
  inputBorder: '#E5E1DB',
  focus: '#8CAD9D',
  buttonText: '#2D3B2C',
  white: '#FFFFFF',
  danger: '#9B2C3F',
  success: '#2D5A27',
  warning: '#6B5300',
};

export const radius = {
  tile: 22,
  card: 28,
  input: 14,
  pill: 999,
};

// Modern "calm tiles" design (2026-12). Big soft tiles for numbers, white rows for
// lists, near-black for main actions. Existing `colors` stay for screens not yet moved
// (sign-in and sign-out screens keep the original design).
export const ui = {
  page: '#F7F7F4',
  ink: '#1B1F1D',
  inkSoft: '#3A403C',
  muted: '#5F6662',
  faint: '#8C928E',
  card: '#FFFFFF',
  line: '#ECECE7',
  lineStrong: '#D6D6CF',
  sage: '#DCEBDD',
  sageInk: '#2F5A3F',
  sageTrack: '#C3DBC6',
  lavender: '#ECE8F6',
  lavenderInk: '#4A4170',
  blush: '#F6E4E8',
  blushInk: '#73384A',
  sand: '#F4EEDD',
  sandInk: '#6A5620',
  mist: '#E2ECF3',
  mistInk: '#2C4C63',
  mistGlass: '#3E7699',
  mistGlassEmpty: '#A9C3D4',
};

export const uiRadius = {
  tile: 20,
  row: 16,
  pill: 999,
};

// Poppins is loaded once in app/_layout.js.
export const font = {
  regular: 'Poppins_400Regular',
  medium: 'Poppins_500Medium',
  semibold: 'Poppins_600SemiBold',
  bold: 'Poppins_700Bold',
  heavy: 'Poppins_800ExtraBold',
};

// The classic `colors` keys mapped onto the calm palette, so inner screens can move to
// the modern look without rewriting every style. Sign-in, sign-up and welcome keep `colors`.
export const calmColors = {
  yellow: ui.sand,
  blue: ui.mist,
  green: ui.sage,
  pink: ui.blush,
  lavender: ui.lavender,
  peach: ui.blush,
  background: ui.page,
  text: ui.ink,
  muted: ui.muted,
  border: ui.line,
  inputBorder: ui.lineStrong,
  focus: ui.sageInk,
  buttonText: ui.ink,
  white: ui.card,
  danger: ui.blushInk,
  success: ui.sageInk,
  warning: ui.sandInk,
};

export const calmRadius = {
  tile: uiRadius.tile,
  card: uiRadius.tile,
  input: 14,
  pill: uiRadius.pill,
};
