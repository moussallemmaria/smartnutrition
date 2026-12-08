'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickLanIpv4,
  resolveApiBaseUrl,
  deviceProxyUrl,
  buildEnvFileContents,
  hasStaleHardcodedLanFallback,
} = require('./api-env');

test('pickLanIpv4 prefers Wi-Fi and excludes VMware/Tailscale/APIPA', () => {
  const result = pickLanIpv4([
    { ip: '192.168.33.1', interfaceAlias: 'VMware Network Adapter VMnet8' },
    { ip: '100.81.1.30', interfaceAlias: 'Tailscale' },
    { ip: '169.254.1.2', interfaceAlias: 'Bluetooth Network Connection' },
    { ip: '192.168.10.45', interfaceAlias: 'Wi-Fi' },
  ]);
  assert.equal(result.ok, true);
  assert.equal(result.ip, '192.168.10.45');
});

test('pickLanIpv4 reports ambiguity instead of guessing', () => {
  const result = pickLanIpv4([
    { ip: '192.168.10.45', interfaceAlias: 'Wi-Fi' },
    { ip: '192.168.1.20', interfaceAlias: 'Wi-Fi 2' },
  ]);
  assert.equal(result.ok, false);
  assert.match(result.reason, /Multiple eligible/i);
});

test('deviceProxyUrl builds LAN proxy URL without hardcoding', () => {
  assert.equal(deviceProxyUrl('192.168.10.45', 5228), 'http://192.168.10.45:5228');
  assert.throws(() => deviceProxyUrl('127.0.0.1', 5228));
});

test('resolveApiBaseUrl local web uses localhost API port', () => {
  const result = resolveApiBaseUrl({ platform: 'web' });
  assert.equal(result.ok, true);
  assert.equal(result.url, 'http://localhost:5227');
});

test('resolveApiBaseUrl development uses explicit EXPO_PUBLIC_API_URL', () => {
  const result = resolveApiBaseUrl({
    EXPO_PUBLIC_API_URL: 'http://192.168.10.45:5228/',
  });
  assert.equal(result.ok, true);
  assert.equal(result.url, 'http://192.168.10.45:5228');
  assert.equal(result.source, 'EXPO_PUBLIC_API_URL');
});

test('resolveApiBaseUrl presentation requires HTTPS public host', () => {
  assert.equal(
    resolveApiBaseUrl({ envName: 'presentation', EXPO_PUBLIC_API_URL: 'http://example.com' }).ok,
    false,
  );
  assert.equal(
    resolveApiBaseUrl({ envName: 'presentation', EXPO_PUBLIC_API_URL: 'https://192.168.1.20' }).ok,
    false,
  );
  assert.equal(
    resolveApiBaseUrl({ envName: 'presentation', EXPO_PUBLIC_API_URL: 'https://localhost:5227' }).ok,
    false,
  );
  const ok = resolveApiBaseUrl({
    envName: 'presentation',
    EXPO_PUBLIC_API_URL: 'https://api.example.com/',
  });
  assert.equal(ok.ok, true);
  assert.equal(ok.url, 'https://api.example.com');
});

test('resolveApiBaseUrl missing development config fails clearly', () => {
  const result = resolveApiBaseUrl({ platform: 'ios' });
  assert.equal(result.ok, false);
  assert.match(result.reason, /start-smartnutrition-dev/i);
});

test('buildEnvFileContents writes Expo public keys only', () => {
  const text = buildEnvFileContents({ apiUrl: 'http://192.168.10.45:5228' });
  assert.match(text, /EXPO_PUBLIC_API_URL=http:\/\/192\.168\.10\.45:5228/);
  assert.match(text, /EXPO_PUBLIC_API_ENV=development/);
  assert.doesNotMatch(text, /password|secret|service_role/i);
});

test('buildEnvFileContents preserves Supabase public URLs from existing env', () => {
  const text = buildEnvFileContents({
    apiUrl: 'http://192.168.10.45:5228',
    existingEnvText: [
      'EXPO_PUBLIC_API_ENV=fr060',
      'EXPO_PUBLIC_API_URL=http://127.0.0.1:5257',
      'EXPO_PUBLIC_SUPABASE_URL=https://oyfkgluxjnflnppkijyb.supabase.co',
      'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER=https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1',
      '',
    ].join('\n'),
  });
  assert.match(text, /EXPO_PUBLIC_SUPABASE_URL=https:\/\/oyfkgluxjnflnppkijyb\.supabase\.co/);
  assert.match(
    text,
    /EXPO_PUBLIC_SUPABASE_AUTH_ISSUER=https:\/\/oyfkgluxjnflnppkijyb\.supabase\.co\/auth\/v1/,
  );
  assert.match(text, /EXPO_PUBLIC_API_URL=http:\/\/192\.168\.10\.45:5228/);
});

test('hasStaleHardcodedLanFallback detects the old failure mode', () => {
  assert.equal(
    hasStaleHardcodedLanFallback("export const DEV_API_URL = 'http://192.168.10.45:5228';"),
    true,
  );
  assert.equal(hasStaleHardcodedLanFallback('export const DEV_API_URL = null;'), false);
});

test('committed src/devApiUrl.js no longer hardcodes a LAN IP', () => {
  const fs = require('fs');
  const path = require('path');
  const source = fs.readFileSync(path.join(__dirname, '..', 'src', 'devApiUrl.js'), 'utf8');
  assert.equal(hasStaleHardcodedLanFallback(source), false);
  assert.match(source, /DEV_API_URL\s*=\s*null/);
});
