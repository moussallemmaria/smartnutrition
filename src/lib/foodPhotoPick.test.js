const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  IMAGE_SOURCES,
  IMAGE_SOURCE_LABELS,
  IMAGE_SOURCE_OPTIONS,
  analyzeEnabled,
  choosePhotoButtonTitle,
  mapImagePickerResult,
  normalizeImageSourceChoice,
  permissionDeniedMessage,
  resolvePickedAsset,
} = require('./foodPhotoPick');

const repoRoot = path.join(__dirname, '..', '..');

test('image source dialog exposes camera gallery and cancel labels', () => {
  assert.deepEqual(
    IMAGE_SOURCE_OPTIONS.map((item) => item.id),
    [IMAGE_SOURCES.camera, IMAGE_SOURCES.gallery],
  );
  assert.equal(IMAGE_SOURCE_LABELS.camera, 'Take a Photo');
  assert.equal(IMAGE_SOURCE_LABELS.gallery, 'Choose from Gallery');
  assert.equal(IMAGE_SOURCE_LABELS.cancel, 'Cancel');
  assert.equal(normalizeImageSourceChoice('camera'), 'camera');
  assert.equal(normalizeImageSourceChoice('gallery'), 'gallery');
  assert.equal(normalizeImageSourceChoice('cancel'), null);
  assert.equal(normalizeImageSourceChoice(undefined), null);
});

test('choose photo button title is Add photos before and after a pick', () => {
  assert.equal(choosePhotoButtonTitle(false), 'Add photos');
  assert.equal(choosePhotoButtonTitle(true), 'Add photos');
});

test('permission denial messages are source-specific and actionable', () => {
  assert.match(permissionDeniedMessage(IMAGE_SOURCES.camera), /camera/i);
  assert.match(permissionDeniedMessage(IMAGE_SOURCES.gallery), /library|photo/i);
  assert.match(permissionDeniedMessage(IMAGE_SOURCES.camera), /Settings/);
});

test('mapImagePickerResult handles cancel empty success and failure', () => {
  assert.equal(mapImagePickerResult({ canceled: true }, IMAGE_SOURCES.camera).kind, 'canceled');
  assert.equal(mapImagePickerResult({ canceled: false, assets: [] }, IMAGE_SOURCES.gallery).kind, 'empty');
  assert.equal(mapImagePickerResult(null, IMAGE_SOURCES.camera).kind, 'error');
  const ready = mapImagePickerResult(
    { canceled: false, assets: [{ uri: 'file:///food.jpg', mimeType: 'image/jpeg' }] },
    IMAGE_SOURCES.camera,
  );
  assert.equal(ready.kind, 'ready');
  assert.equal(ready.asset.source, IMAGE_SOURCES.camera);
  assert.equal(ready.asset.uri, 'file:///food.jpg');
});

test('resolvePickedAsset accepts camera and gallery assets without inventing mime', () => {
  const normalizeMime = (mimeType) =>
    mimeType === 'image/jpeg' ? { ok: true, mime: 'image/jpeg' } : { ok: false };

  const camera = resolvePickedAsset(
    { uri: 'file:///cam.jpg', mimeType: 'image/jpeg', fileName: 'cam.jpg', source: 'camera' },
    { platformOS: 'ios', normalizeMime },
  );
  assert.equal(camera.ok, true);
  assert.equal(camera.picked.source, 'camera');
  assert.equal(camera.picked.mimeType, 'image/jpeg');

  const gallery = resolvePickedAsset(
    { uri: 'file:///lib.png', mimeType: 'image/jpeg', source: 'gallery' },
    { platformOS: 'android', normalizeMime },
  );
  assert.equal(gallery.ok, true);
  assert.equal(gallery.picked.source, 'gallery');
  assert.equal(gallery.picked.webFile, null);

  const bad = resolvePickedAsset(
    { uri: 'file:///x.bmp', mimeType: 'image/bmp' },
    { platformOS: 'ios', normalizeMime },
  );
  assert.equal(bad.ok, false);
  assert.match(bad.title, /JPEG|PNG|WebP/i);
});

test('analyze stays disabled without a picked image and enables after camera or gallery pick', () => {
  assert.equal(analyzeEnabled({ picked: null, canAnalyzeFeature: true }), false);
  assert.equal(
    analyzeEnabled({
      picked: { uri: 'file:///cam.jpg' },
      canAnalyzeFeature: true,
    }),
    true,
  );
  assert.equal(
    analyzeEnabled({
      picked: { uri: 'file:///lib.jpg' },
      canAnalyzeFeature: true,
    }),
    true,
  );
  assert.equal(
    analyzeEnabled({
      picked: { uri: 'file:///cam.jpg' },
      canAnalyzeFeature: false,
    }),
    false,
  );
  assert.equal(
    analyzeEnabled({
      picked: { uri: 'file:///cam.jpg' },
      canAnalyzeFeature: true,
      busy: true,
    }),
    false,
  );
});

test('food photo screen wires source dialog camera gallery and permissions', () => {
  const source = fs.readFileSync(path.join(repoRoot, 'src/app/food-photo/index.js'), 'utf8');
  assert.match(source, /IMAGE_SOURCE_OPTIONS|Take a Photo|Choose from Gallery/);
  assert.match(source, /ActionSheetIOS|Alert\.alert/);
  assert.match(source, /launchCameraAsync/);
  assert.match(source, /launchImageLibraryAsync/);
  assert.match(source, /requestCameraPermissionsAsync/);
  assert.match(source, /requestMediaLibraryPermissionsAsync/);
  assert.match(source, /choosePhotoButtonTitle/);
  assert.match(source, /analyzeEnabled|!picked/);
  // Camera permission only after camera choice — not at dialog open.
  assert.match(source, /source === IMAGE_SOURCES\.camera[\s\S]*requestCameraPermissionsAsync/);
});

test('app.json declares camera permission for expo-image-picker', () => {
  const app = JSON.parse(fs.readFileSync(path.join(repoRoot, 'app.json'), 'utf8'));
  const plugin = app.expo.plugins.find(
    (entry) => Array.isArray(entry) && entry[0] === 'expo-image-picker',
  );
  assert.ok(plugin);
  assert.match(plugin[1].cameraPermission, /camera|photo/i);
  assert.match(plugin[1].photosPermission, /photo|library|gallery/i);
  assert.ok(app.expo.android.permissions.includes('CAMERA'));
});
