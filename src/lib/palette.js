// App color palettes (2026-12-08). The whole app (theme.js `ui`) and the sign-in screens
// (authUi.js) read the active palette from here, so switching is a one-line change.
//
// To go back to the original calm palette, set ACTIVE_UI_PALETTE to 'calm'.
// Errors keep their red `alert` tone in every palette so a problem never looks like success.

const ALERT = Object.freeze({ alert: '#F6E4E8', alertInk: '#8A2F3F' });

const CALM = Object.freeze({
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
  ...ALERT,
});

// All greens (2026-12-09): light green tiles (sage, mint, pistachio, olive, seafoam) and
// one dark green for every icon and tile label.
const ICON_GREEN = '#1E4A2D';

const GREENS = Object.freeze({
  page: '#FFFFFF',
  ink: '#16251C',
  inkSoft: '#2F4237',
  muted: '#566A5D',
  faint: '#87988C',
  card: '#FFFFFF',
  line: '#E2EBE1',
  lineStrong: '#C8D7C7',
  // sage (main green)
  sage: '#D8EBD9',
  sageInk: ICON_GREEN,
  sageTrack: '#BCD9C0',
  // mint (was lavender)
  lavender: '#D5EEE3',
  lavenderInk: ICON_GREEN,
  // pistachio (was blush)
  blush: '#E5F0D3',
  blushInk: ICON_GREEN,
  // olive cream (was sand)
  sand: '#ECEFD6',
  sandInk: ICON_GREEN,
  // seafoam (was mist)
  mist: '#D4ECE6',
  mistInk: ICON_GREEN,
  mistGlass: '#2C7A5F',
  mistGlassEmpty: '#A6CDBE',
  ...ALERT,
});

const UI_PALETTES = Object.freeze({ calm: CALM, greens: GREENS });

const ACTIVE_UI_PALETTE = 'greens';

function activeUiPalette(name = ACTIVE_UI_PALETTE) {
  return UI_PALETTES[name] ?? CALM;
}

module.exports = { UI_PALETTES, ACTIVE_UI_PALETTE, activeUiPalette };
