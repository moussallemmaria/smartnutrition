const { test } = require('node:test');
const assert = require('node:assert/strict');
const { normalizeNativePickMime } = require('./nativePickMime.js');

test('accepts jpeg/png/webp as-is', () => {
  assert.equal(normalizeNativePickMime('image/jpeg', null, null).mime, 'image/jpeg');
  assert.equal(normalizeNativePickMime('image/png', null, null).mime, 'image/png');
  assert.equal(normalizeNativePickMime('image/webp', null, null).mime, 'image/webp');
});

test('maps iOS HEIC metadata to jpeg so upload is not blocked before fetch', () => {
  const result = normalizeNativePickMime(
    'image/heic',
    null,
    'file:///var/mobile/Containers/Data/Application/tmp/ImagePicker/ABC123',
  );
  assert.equal(result.ok, true);
  assert.equal(result.mime, 'image/jpeg');
});

test('prefers uri extension when HEIC metadata pairs with a .jpg path', () => {
  const result = normalizeNativePickMime(
    'image/heic',
    'IMG_0001.HEIC',
    'file:///tmp/ImagePicker/photo.jpg',
  );
  assert.equal(result.ok, true);
  assert.equal(result.mime, 'image/jpeg');
});

test('rejects truly unsupported types', () => {
  const result = normalizeNativePickMime('image/gif', 'a.gif', 'file:///tmp/a.gif');
  assert.equal(result.ok, false);
});
