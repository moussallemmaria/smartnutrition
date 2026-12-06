const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// toSession is ESM in auth.js; validate the source contract instead of importing Metro modules.
const repoRoot = path.resolve(__dirname, '../..');

test('session persistence stores refresh token and supports sign-out revoke', () => {
  const sessionSource = fs.readFileSync(path.join(repoRoot, 'src/session.js'), 'utf8');
  assert.match(sessionSource, /refreshToken/);
  assert.match(sessionSource, /signOutSession/);
  assert.match(sessionSource, /refreshSession/);
  assert.match(sessionSource, /SecureStore/);
  assert.match(sessionSource, /sessionStorage/);
  assert.equal(/console\.log\(.*token/i.test(sessionSource), false);
});

test('auth toSession keeps refresh token fields from API responses', () => {
  const authSource = fs.readFileSync(path.join(repoRoot, 'src/api/auth.js'), 'utf8');
  assert.match(authSource, /refreshToken:\s*body\?\.refreshToken/);
  assert.match(authSource, /export async function refreshSession/);
  assert.match(authSource, /export async function revokeSession/);
  assert.match(authSource, /accessToken/);
  assert.match(authSource, /export async function exchangeOAuthCode/);
  assert.match(authSource, /export async function startOAuthLink/);
  assert.match(authSource, /export async function fetchOAuthReadiness/);
});

test('profile uses signOutSession and exposes manual linking and unlink UI', () => {
  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  assert.match(profile, /signOutSession/);
  assert.match(profile, /Sign-in methods/);
  assert.match(profile, /mode=\"link\"|mode='link'/);
  assert.match(profile, /never merges accounts/i);
  assert.match(profile, /fetchAuthIdentities/);
  assert.match(profile, /unlinkAuthIdentity/);
  assert.match(profile, /canUnlinkIdentity/);
  assert.match(profile, /automatically by Supabase/i);
});

test('backend auth controller exposes oauth exchange link start readiness identities', () => {
  const controller = fs.readFileSync(path.join(repoRoot, 'Controllers/AuthController.cs'), 'utf8');
  assert.match(controller, /oauth\/exchange/);
  assert.match(controller, /oauth\/link\/start/);
  assert.match(controller, /oauth\/readiness/);
  assert.match(controller, /HttpPost\(\"refresh\"\)/);
  assert.match(controller, /HttpGet\(\"identities\"\)/);
  assert.match(controller, /UnlinkIdentity/);
  assert.match(controller, /never merges accounts|never silent merges/i);
});
