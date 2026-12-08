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
  for (const path of ['/', '/welcome', '/sign-in', '/sign-up', '/app-introduction', '/profile/edit', '/unknown', '', null, undefined]) {
    assert.equal(activeTabFor(path), null, String(path));
  }
});

// FR-058: the assistant is reachable from the navigation.
const { ASSISTANT_SHORTCUT, showAssistantShortcut } = require('./bottomNav');

test('Ask AI shortcut opens the assistant on every tab screen only', () => {
  assert.equal(ASSISTANT_SHORTCUT.href, '/assistant');
  for (const tab of BOTTOM_NAV_TABS) {
    assert.equal(showAssistantShortcut(tab.href), true, tab.href);
  }
  for (const path of ['/assistant', '/sign-in', '/profile/edit', '/plan', null]) {
    assert.equal(showAssistantShortcut(path), false, String(path));
  }
  assert.equal(BOTTOM_NAV_TABS.length, 5);
});
