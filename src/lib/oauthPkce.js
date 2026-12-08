/**
 * PKCE + OAuth state helpers for SmartNutrition.
 * Prefer Web Crypto (Node/browser). On React Native, fall back to expo-crypto.
 * Never require Node's `crypto` builtin (Metro cannot resolve it on device).
 * Never falls back to Math.random.
 */

const VERIFIER_CHARSET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~';

function randomString(length, charset, randomValues) {
  const chars = charset || VERIFIER_CHARSET;
  const size = Math.max(43, Math.min(128, Number(length) || 64));
  const bytes = randomValues(size);
  let out = '';
  for (let i = 0; i < size; i += 1) {
    out += chars[bytes[i] % chars.length];
  }
  return out;
}

function tryExpoRandomBytes(size) {
  try {
    // eslint-disable-next-line global-require
    const ExpoCrypto = require('expo-crypto');
    if (typeof ExpoCrypto.getRandomBytes === 'function') {
      return ExpoCrypto.getRandomBytes(size);
    }
    if (typeof ExpoCrypto.getRandomValues === 'function') {
      const bytes = new Uint8Array(size);
      ExpoCrypto.getRandomValues(bytes);
      return bytes;
    }
  } catch {
    return null;
  }
  return null;
}

function defaultRandomValues(size) {
  if (typeof globalThis.crypto?.getRandomValues === 'function') {
    const bytes = new Uint8Array(size);
    globalThis.crypto.getRandomValues(bytes);
    return bytes;
  }

  const fromExpo = tryExpoRandomBytes(size);
  if (fromExpo) {
    return fromExpo;
  }

  throw new Error('Secure randomness is unavailable for PKCE.');
}

function base64UrlEncode(bytes) {
  let binary = '';
  for (let i = 0; i < bytes.length; i += 1) {
    binary += String.fromCharCode(bytes[i]);
  }
  const base64 =
    typeof globalThis.btoa === 'function'
      ? globalThis.btoa(binary)
      : Buffer.from(bytes).toString('base64');
  return base64.replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
}

function base64ToBase64Url(base64) {
  return String(base64).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
}

async function tryExpoSha256Base64Url(text) {
  try {
    // eslint-disable-next-line global-require
    const ExpoCrypto = require('expo-crypto');
    if (typeof ExpoCrypto.digestStringAsync !== 'function') {
      return null;
    }
    const encoding =
      ExpoCrypto.CryptoEncoding?.BASE64 ||
      ExpoCrypto.CryptoEncoding?.Base64 ||
      'base64';
    const algorithm = ExpoCrypto.CryptoDigestAlgorithm?.SHA256 || 'SHA-256';
    const digest = await ExpoCrypto.digestStringAsync(algorithm, text, { encoding });
    return base64ToBase64Url(digest);
  } catch {
    return null;
  }
}

async function sha256Base64Url(text) {
  if (typeof globalThis.crypto?.subtle?.digest === 'function') {
    const data = new TextEncoder().encode(text);
    const digest = await globalThis.crypto.subtle.digest('SHA-256', data);
    return base64UrlEncode(new Uint8Array(digest));
  }

  const fromExpo = await tryExpoSha256Base64Url(text);
  if (fromExpo) {
    return fromExpo;
  }

  throw new Error('Secure SHA-256 is unavailable for PKCE.');
}

async function createPkcePair(options = {}) {
  const randomValues = options.randomValues || defaultRandomValues;
  const verifier = randomString(options.verifierLength || 64, VERIFIER_CHARSET, randomValues);
  const challenge = await sha256Base64Url(verifier);
  return Object.freeze({
    verifier,
    challenge,
    method: 'S256',
  });
}

function createOAuthState(options = {}) {
  const randomValues = options.randomValues || defaultRandomValues;
  return randomString(options.length || 32, VERIFIER_CHARSET, randomValues);
}

function validateOAuthState(expected, actual) {
  if (!expected || !actual || typeof expected !== 'string' || typeof actual !== 'string') {
    return { ok: false, reason: 'missing-state' };
  }
  if (expected.length < 16 || actual.length < 16) {
    return { ok: false, reason: 'state-too-short' };
  }
  if (expected !== actual) {
    return { ok: false, reason: 'state-mismatch' };
  }
  return { ok: true, reason: null };
}

function isValidPkceVerifier(verifier) {
  if (typeof verifier !== 'string') return false;
  if (verifier.length < 43 || verifier.length > 128) return false;
  return /^[A-Za-z0-9\-._~]+$/.test(verifier);
}

module.exports = {
  VERIFIER_CHARSET,
  createPkcePair,
  createOAuthState,
  validateOAuthState,
  isValidPkceVerifier,
  base64UrlEncode,
  sha256Base64Url,
  defaultRandomValues,
};
