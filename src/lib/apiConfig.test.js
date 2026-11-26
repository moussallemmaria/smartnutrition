const test = require('node:test');
const assert = require('node:assert/strict');
const {
  resolveClientApiBaseUrl,
  describeConnectionFailure,
  isAuthenticationFailureStatus,
  isConnectionFailureResult,
} = require('./apiConfig');

test('development prefers configured Expo public URL', () => {
  const result = resolveClientApiBaseUrl({
    expoPublicApiUrl: 'http://192.168.10.45:5228',
    platform: 'ios',
  });
  assert.equal(result.ok, true);
  assert.equal(result.url, 'http://192.168.10.45:5228');
});

test('web development falls back to localhost API', () => {
  const result = resolveClientApiBaseUrl({ platform: 'web' });
  assert.equal(result.url, 'http://localhost:5227');
});

test('presentation rejects LAN and requires HTTPS', () => {
  assert.equal(
    resolveClientApiBaseUrl({
      envName: 'presentation',
      expoPublicApiUrl: 'http://192.168.10.45:5228',
    }).ok,
    false,
  );
  assert.equal(
    resolveClientApiBaseUrl({
      envName: 'presentation',
      expoPublicApiUrl: 'https://api.example.com',
    }).url,
    'https://api.example.com',
  );
});

test('missing config does not invent a stale IP', () => {
  const result = resolveClientApiBaseUrl({ platform: 'ios', isDev: true });
  assert.equal(result.ok, false);
  assert.equal(result.url, null);
  assert.doesNotMatch(String(result.reason), /192\.168\.10\.45/);
});

test('connection failure messaging is distinct from auth', () => {
  const connection = describeConnectionFailure('http://192.168.10.45:5228', { timedOut: true });
  assert.equal(connection.kind, 'connection');
  assert.match(connection.title, /Timed out/);
  assert.equal(isAuthenticationFailureStatus(401), true);
  assert.equal(isAuthenticationFailureStatus(200), false);
  assert.equal(isConnectionFailureResult({ status: 0, networkError: 'x' }), true);
  assert.equal(isConnectionFailureResult({ status: 401, networkError: null }), false);
});
