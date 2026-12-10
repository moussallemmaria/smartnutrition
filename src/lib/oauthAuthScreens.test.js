const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const repoRoot = path.resolve(__dirname, '../..');

test('sign-in and sign-up wire Google OAuth with loading guards', () => {
  const signIn = fs.readFileSync(path.join(repoRoot, 'src/app/sign-in.js'), 'utf8');
  const signUp = fs.readFileSync(path.join(repoRoot, 'src/app/sign-up.js'), 'utf8');
  for (const source of [signIn, signUp]) {
    assert.match(source, /AuthOAuthButtons/);
    assert.match(source, /AuthOAuthUnavailableNote/);
    assert.match(source, /startOAuth\('google'\)|onGooglePress/);
    assert.equal(/startOAuth\('apple'\)|onApplePress|Continue with Apple/.test(source), false);
    assert.match(source, /oauthBusy/);
    assert.match(source, /runOAuthProvider/);
    assert.match(source, /refreshOAuthReadiness/);
    assert.match(source, /saveSession/);
    assert.match(source, /normalizeAuthEmail/);
  }
});

test('OAuth unavailable note is rendered when Google is not certified', () => {
  const buttons = fs.readFileSync(path.join(repoRoot, 'src/components/AuthOAuthButtons.js'), 'utf8');
  assert.match(buttons, /export function AuthOAuthUnavailableNote/);
  assert.match(buttons, /unavailableReason|linkUnavailableReason/);
  assert.match(buttons, /Google sign-in appears here|reason/);
});

test('no production OAuth flags enabled in committed appsettings', () => {
  const root = fs.readFileSync(path.join(repoRoot, 'appsettings.json'), 'utf8');
  assert.equal(/GoogleEnabled"\s*:\s*true/.test(root), false);
  assert.equal(/AppleEnabled/.test(root), false);
  assert.equal(/ManualLinkingEnabled"\s*:\s*true/.test(root), false);
  const devPath = path.join(repoRoot, 'appsettings.Development.json');
  if (fs.existsSync(devPath)) {
    const dev = fs.readFileSync(devPath, 'utf8');
    assert.equal(/GoogleEnabled"\s*:\s*true/.test(dev), false);
    assert.equal(/AppleEnabled/.test(dev), false);
  }
});

test('OAuthLab example enables Google readiness for lab Auth only', () => {
  const lab = fs.readFileSync(path.join(repoRoot, 'appsettings.OAuthLab.example.json'), 'utf8');
  assert.match(lab, /"GoogleEnabled"\s*:\s*true/);
  assert.equal(/AppleEnabled/.test(lab), false);
  assert.match(lab, /"ManualLinkingEnabled"\s*:\s*true/);
  assert.match(lab, /oyfkgluxjnflnppkijyb/);
  assert.match(lab, /smartnutrition:\/\/auth\/callback/);
  assert.match(lab, /"AuthOnly"\s*:\s*true/);
  assert.equal(/punnhqbwgvprdjrvtwpf/.test(lab), false);
  assert.equal(/sb_secret_/.test(lab), false);
});

test('docs document same-email auto-link limitation without fake disable setting', () => {
  const docs = fs.readFileSync(path.join(repoRoot, 'Docs/implementation/oauth-authentication.md'), 'utf8');
  assert.match(docs, /automatic linking/i);
  assert.match(docs, /no.*Dashboard toggle|cannot be disabled/i);
  assert.equal(/AutomaticEmailLinkingDisabled/.test(docs), false);
  assert.match(docs, /Apple Sign-In is out of product scope/i);
});
