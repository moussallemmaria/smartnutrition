const test = require('node:test');
const assert = require('node:assert/strict');
const { UI_PALETTES, ACTIVE_UI_PALETTE, activeUiPalette } = require('./palette');

const hex = /^#[0-9A-F]{6}$/i;

test('both palettes define every color the app uses', () => {
  const keys = Object.keys(UI_PALETTES.calm).sort();
  assert.deepEqual(Object.keys(UI_PALETTES.greens).sort(), keys);
  for (const palette of Object.values(UI_PALETTES)) {
    for (const value of Object.values(palette)) assert.match(value, hex);
  }
});

test('the active palette is one of the palettes; unknown names fall back to calm', () => {
  assert.ok(UI_PALETTES[ACTIVE_UI_PALETTE]);
  assert.equal(activeUiPalette('nope'), UI_PALETTES.calm);
  assert.equal(activeUiPalette('greens'), UI_PALETTES.greens);
});

test('errors stay red in every palette', () => {
  for (const palette of Object.values(UI_PALETTES)) {
    assert.equal(palette.alertInk, '#8A2F3F');
    assert.equal(palette.alert, '#F6E4E8');
  }
});
