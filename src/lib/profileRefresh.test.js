const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { shouldReloadProfileOnAppState } = require('./profileRefresh');

const repoRoot = path.join(__dirname, '..', '..');

test('AppState reload only when focused Profile returns from background or inactive', () => {
  assert.equal(shouldReloadProfileOnAppState('background', 'active', true), true);
  assert.equal(shouldReloadProfileOnAppState('inactive', 'active', true), true);
  assert.equal(shouldReloadProfileOnAppState('active', 'active', true), false);
  assert.equal(shouldReloadProfileOnAppState('background', 'active', false), false);
  assert.equal(shouldReloadProfileOnAppState('background', 'background', true), false);
  assert.equal(shouldReloadProfileOnAppState('active', 'background', true), false);
});

test('Profile wires focus cleanup and AppState through shouldReloadProfileOnAppState', () => {
  const source = fs.readFileSync(path.join(repoRoot, 'src', 'app', 'profile', 'index.js'), 'utf8');
  assert.match(source, /shouldReloadProfileOnAppState/);
  assert.match(source, /focusedRef\.current = true/);
  assert.match(source, /focusedRef\.current = false/);
  assert.match(source, /appStateRef\.current/);
  assert.doesNotMatch(source, /if \(next === 'active'\) load\(\)/);
});
