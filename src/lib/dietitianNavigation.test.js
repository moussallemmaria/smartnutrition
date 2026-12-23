const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { BOTTOM_NAV_TABS, activeTabFor } = require('./bottomNav');

const repoRoot = path.resolve(__dirname, '../..');

test('dietitian login stays on Home hub instead of forced /clients redirect', () => {
  const home = fs.readFileSync(path.join(repoRoot, 'src/app/home.js'), 'utf8');
  const signIn = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');

  assert.match(signIn, /AUTH_ROUTES\.home|\/home/);
  assert.match(home, /listDietitianClients/);
  assert.match(home, /status: 'dietitian'/);
  // 2026-12-23: the dietitian Home moved to components/DietitianHome.js, and My clients,
  // My appointments, My availability and Profile became dietitian bottom-bar tabs (lib/bottomNav.js).
  assert.match(home, /return <DietitianHome /);
  const { DIETITIAN_NAV_TABS } = require('./bottomNav');
  const hrefs = DIETITIAN_NAV_TABS.map((tab) => tab.href);
  for (const href of ['/clients', '/appointments', '/availability', '/profile']) {
    assert.ok(hrefs.includes(href), href);
  }
  assert.equal(/router\.replace\(\s*['"]\/clients['"]\s*\)/.test(home), false);
});

test('Profile uses dietitian account path instead of Regular User sync error', () => {
  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(profile, /status: 'dietitian'/);
  assert.match(profile, /listDietitianClients/);
  assert.match(profile, /regularUserOnly|syncResult\.forbidden/);
  assert.match(profile, /Dietitian account|dietitian account/);
  assert.match(profile, /title="My clients"/);
  assert.match(profile, /title="My appointments"/);
  assert.match(profile, /title="My availability"/);
  assert.match(profile, /router\.push\('\/clients'\)/);
  assert.match(profile, /router\.push\('\/appointments'\)/);
  assert.match(profile, /router\.push\('\/availability'\)/);
  assert.equal(/Account data is for user accounts/.test(profile), false);
});

test('Home and Profile remain bottom-nav destinations; feature screens stay full-screen', () => {
  assert.equal(activeTabFor('/home')?.key, 'home');
  assert.equal(activeTabFor('/profile')?.key, 'profile');
  assert.ok(BOTTOM_NAV_TABS.some((tab) => tab.href === '/profile'));
  assert.equal(activeTabFor('/clients'), null);
  assert.equal(activeTabFor('/availability'), null);
  assert.equal(activeTabFor('/availability/edit'), null);
});

test('dietitian-only screens keep auth session gates and forbidden handling', () => {
  const clients = fs.readFileSync(path.join(repoRoot, 'src/app/clients/index.js'), 'utf8');
  const availability = fs.readFileSync(path.join(repoRoot, 'src/app/availability/index.js'), 'utf8');
  for (const source of [clients, availability]) {
    assert.match(source, /loadSession/);
    assert.match(source, /unauthorized/);
    assert.match(source, /\/sign-in\?expired=1/);
    assert.match(source, /forbidden/);
  }
});

test('regular User Home still loads sync Today path without dietitian hub', () => {
  const home = fs.readFileSync(path.join(repoRoot, 'src/app/home.js'), 'utf8');
  assert.match(home, /getSync\(session\.accessToken,\s*\{\s*force:\s*true\s*\}\)/);
  assert.match(home, /buildTodaySummary\(today, assessment\)/);
  assert.match(home, /SideMenu/);
  assert.match(home, /describeRenewReminder|pickNextStep/);
  // Dietitian hub is a separate branch; Regular Users with successful sync never enter it.
  assert.match(home, /if \(state\.status === 'dietitian'\)/);
});
