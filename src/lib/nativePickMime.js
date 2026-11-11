// Normalize MIME from expo-image-picker assets for body-photo uploads.
// iOS library items are often HEIC; Compatible representation / quality may
// still leave mimeType as image/heic while the file bytes are JPEG.

const ALLOWED = new Set(['image/jpeg', 'image/png', 'image/webp']);

function mimeFromName(nameOrUri) {
  const lower = (nameOrUri || '').split('?')[0].toLowerCase();
  if (lower.endsWith('.png')) return 'image/png';
  if (lower.endsWith('.webp')) return 'image/webp';
  if (lower.endsWith('.jpg') || lower.endsWith('.jpeg')) return 'image/jpeg';
  return null;
}

function isHeicFamily(mime) {
  return (
    mime === 'image/heic' ||
    mime === 'image/heif' ||
    mime === 'image/heic-sequence' ||
    mime === 'image/heif-sequence'
  );
}

function normalizeNativePickMime(mimeType, fileName, uri) {
  const raw = (mimeType || mimeFromName(fileName) || mimeFromName(uri) || '')
    .toLowerCase()
    .split(';')[0]
    .trim();

  if (ALLOWED.has(raw)) {
    return { ok: true, mime: raw, reason: 'allowed' };
  }

  if (isHeicFamily(raw) || raw === '') {
    const fromUri = mimeFromName(uri);
    if (fromUri) {
      return { ok: true, mime: fromUri, reason: 'uri-extension-after-heic-or-empty' };
    }
    // Compatible iOS representation + quality export yields JPEG bytes for
    // library photos even when the asset metadata still says HEIC / omits type.
    return { ok: true, mime: 'image/jpeg', reason: 'ios-compatible-jpeg-fallback' };
  }

  return { ok: false, mime: raw || null, reason: 'unsupported' };
}

module.exports = {
  mimeFromName,
  isHeicFamily,
  normalizeNativePickMime,
  ALLOWED_NATIVE_PHOTO_TYPES: ALLOWED,
};
