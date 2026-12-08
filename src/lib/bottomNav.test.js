const test = require('node:test');
const assert = require('node:assert/strict');
const { BOTTOM_NAV_TABS, activeTabFor } = require('./bottomNav');

test('tabs are Home, Nutrition, AI Assessment, Comparison, Profile in order', () => {
  assert.deepEqual(
    BOTTOM_NAV_TABS.map((tab) => tab.label),
    ['Home', 'Nutrition', 'AI Assessment', 'Comparison', 'Profile'],
  );
});

test('each tab screen activates its own tab', () => {
  for (const tab of BOTTOM_NAV_TABS) {
    assert.equal(activeTabFor(tab.href)?.key, tab.key);
  }
  assert.equal(activeTabFor('/profile/')?.key, 'profile');
});

test('auth screens and the profile editor hide the bar', () => {
  for (const path of ['/', '/welcome', '/sign-in', '/sign-up', '/app-introduction', '/profile/edit', '/dietitians', '/dietitians/abc', '/clients', '/clients/abc', '/availability', '/availability/edit', '/unknown', '', null, undefined]) {
    assert.equal(activeTabFor(path), null, String(path));
  }
});
