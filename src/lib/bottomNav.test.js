const test = require('node:test');
const assert = require('node:assert/strict');
const { BOTTOM_NAV_TABS, activeTabFor } = require('./bottomNav');

test('tabs are Home, Nutrition, Body scan, Dietitians, Profile in order', () => {
  assert.deepEqual(
    BOTTOM_NAV_TABS.map((tab) => tab.label),
    ['Home', 'Nutrition', 'Body scan', 'Dietitians', 'Profile'],
  );
});

test('every tab has a line icon and a filled active icon; renamed tabs keep their full screen-reader name', () => {
  for (const tab of BOTTOM_NAV_TABS) {
    assert.match(tab.iconName, /-outline$/, tab.key);
    assert.equal(tab.iconNameActive, tab.iconName.replace(/-outline$/, ''), tab.key);
  }
  assert.equal(BOTTOM_NAV_TABS.find((tab) => tab.key === 'assessment').accessibilityLabel, 'AI Assessment');
});

test('each tab screen activates its own tab', () => {
  for (const tab of BOTTOM_NAV_TABS) {
    assert.equal(activeTabFor(tab.href)?.key, tab.key);
  }
  assert.equal(activeTabFor('/profile/')?.key, 'profile');
});

test('auth screens and the profile editor hide the bar', () => {
  // 2026-12-15 (Maria): Dietitians is a tab, so its list shows the bar; detail and dietitian tools still hide it.
  assert.equal(activeTabFor('/dietitians')?.key, 'dietitians');
  for (const path of ['/', '/welcome', '/sign-in', '/sign-up', '/app-introduction', '/profile/edit', '/dietitians/abc', '/clients', '/clients/abc', '/availability', '/availability/edit', '/unknown', '', null, undefined]) {
    assert.equal(activeTabFor(path), null, String(path));
  }
});

// FR-058: the assistant is reachable from the navigation.
const { ASSISTANT_SHORTCUT, showAssistantShortcut } = require('./bottomNav');

test('Ask AI shortcut opens the assistant and shows on Home only', () => {
  assert.equal(ASSISTANT_SHORTCUT.href, '/assistant');
  for (const tab of BOTTOM_NAV_TABS) {
    assert.equal(showAssistantShortcut(tab.href), tab.key === 'home', tab.href);
  }
  for (const path of ['/assistant', '/sign-in', '/profile/edit', '/plan', null]) {
    assert.equal(showAssistantShortcut(path), false, String(path));
  }
  assert.equal(BOTTOM_NAV_TABS.length, 5);
});

test('dietitian accounts get Home, Clients, Appointments, Availability, Profile and no Ask AI', () => {
  const nav = require('./bottomNav');
  assert.deepEqual(
    nav.DIETITIAN_NAV_TABS.map((tab) => tab.label),
    ['Home', 'Clients', 'Appointments', 'Availability', 'Profile'],
  );
  for (const tab of nav.DIETITIAN_NAV_TABS) {
    assert.equal(nav.activeTabFor(tab.href, 'dietitian')?.key, tab.key);
    assert.equal(nav.showAssistantShortcut(tab.href, 'dietitian'), false, tab.href);
  }
  // Regular User features are not dietitian tabs; dietitian pages are not Regular User tabs.
  for (const path of ['/nutrition-assessment', '/assessment', '/dietitians']) {
    assert.equal(nav.activeTabFor(path, 'dietitian'), null, path);
  }
  for (const path of ['/clients', '/appointments', '/availability']) {
    assert.equal(nav.activeTabFor(path, 'user'), null, path);
  }
});

test('account kind is remembered per user and resets for a different user', () => {
  const nav = require('./bottomNav');
  let calls = 0;
  const stop = nav.subscribeAccountKind(() => { calls += 1; });
  nav.setAccountKind('dietitian', 'diet-1');
  assert.equal(nav.getAccountKind(), 'dietitian');
  assert.equal(nav.activeTabFor('/clients')?.key, 'clients');
  nav.forgetAccountKindUnless('diet-1');
  assert.equal(nav.getAccountKind(), 'dietitian');
  nav.forgetAccountKindUnless('user-2');
  assert.equal(nav.getAccountKind(), 'user');
  assert.equal(nav.activeTabFor('/clients'), null);
  assert.equal(calls, 2);
  stop();
});

test('Home tells the bar when the account is a dietitian', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const home = fs.readFileSync(path.join(__dirname, '../app/home.js'), 'utf8');
  assert.match(home, /forgetAccountKindUnless\(session\.user\?\.id/);
  assert.match(home, /setAccountKind\('dietitian', session\.user\?\.id/);
});
