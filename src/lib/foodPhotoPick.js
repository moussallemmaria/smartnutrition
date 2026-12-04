// FR-040. Pure helpers for choosing a food photo from camera or gallery.
// Screen wires ActionSheet / Alert; this module stays free of native UI side effects.

const IMAGE_SOURCES = Object.freeze({
  camera: 'camera',
  gallery: 'gallery',
});

const IMAGE_SOURCE_LABELS = Object.freeze({
  camera: 'Take a Photo',
  gallery: 'Choose from Gallery',
  cancel: 'Cancel',
});

const IMAGE_SOURCE_OPTIONS = Object.freeze([
  { id: IMAGE_SOURCES.camera, label: IMAGE_SOURCE_LABELS.camera },
  { id: IMAGE_SOURCES.gallery, label: IMAGE_SOURCE_LABELS.gallery },
]);

function choosePhotoButtonTitle(hasPicked) {
  return hasPicked ? 'Change food photo' : 'Choose food photo';
}

function permissionDeniedMessage(source) {
  if (source === IMAGE_SOURCES.camera) {
    return 'Allow camera access to take a food photo. You can enable it in Settings.';
  }
  if (source === IMAGE_SOURCES.gallery) {
    return 'Allow photo library access to choose a food photo. You can enable it in Settings.';
  }
  return 'Photo access was denied.';
}

function pickerCanceledMessage() {
  return null;
}

function pickerFailedMessage(source) {
  if (source === IMAGE_SOURCES.camera) {
    return 'The camera could not be opened. Try again or choose a photo from your library.';
  }
  return 'The photo library could not be opened. Try again.';
}

function unsupportedImageMessage() {
  return 'Use a JPEG, PNG, or WebP food photo.';
}

/**
 * @param {'camera'|'gallery'|null|undefined} choice
 * @returns {'camera'|'gallery'|null}
 */
function normalizeImageSourceChoice(choice) {
  if (choice === IMAGE_SOURCES.camera || choice === IMAGE_SOURCES.gallery) return choice;
  return null;
}

/**
 * Shape a successful picker asset into the upload payload used by analyzeFoodPhoto.
 * Returns { ok:true, picked } or { ok:false, title }.
 */
function resolvePickedAsset(asset, { platformOS = 'ios', normalizeMime } = {}) {
  if (!asset?.uri) {
    return { ok: false, title: unsupportedImageMessage() };
  }
  if (typeof normalizeMime !== 'function') {
    return { ok: false, title: unsupportedImageMessage() };
  }
  const mime = normalizeMime(asset.mimeType, asset.fileName, asset.uri);
  if (!mime?.ok) {
    return { ok: false, title: unsupportedImageMessage() };
  }
  const extension =
    mime.mime === 'image/png' ? 'png' : mime.mime === 'image/webp' ? 'webp' : 'jpg';
  return {
    ok: true,
    picked: {
      uri: asset.uri,
      name: asset.fileName || `food.${extension}`,
      mimeType: mime.mime,
      webFile: platformOS === 'web' ? asset.file ?? null : null,
      source: asset.source ?? null,
    },
  };
}

/**
 * Map an expo-image-picker result into a stable outcome for the screen.
 * @returns {{ kind:'canceled' } | { kind:'empty' } | { kind:'ready', asset: object } | { kind:'error', title: string }}
 */
function mapImagePickerResult(result, source) {
  if (!result) {
    return { kind: 'error', title: pickerFailedMessage(source) };
  }
  if (result.canceled) {
    return { kind: 'canceled' };
  }
  const asset = result.assets?.[0];
  if (!asset) {
    return { kind: 'empty' };
  }
  return { kind: 'ready', asset: { ...asset, source } };
}

function analyzeEnabled({ picked, canAnalyzeFeature, busy = false }) {
  return Boolean(picked) && canAnalyzeFeature === true && !busy;
}

module.exports = {
  IMAGE_SOURCES,
  IMAGE_SOURCE_LABELS,
  IMAGE_SOURCE_OPTIONS,
  choosePhotoButtonTitle,
  permissionDeniedMessage,
  pickerCanceledMessage,
  pickerFailedMessage,
  unsupportedImageMessage,
  normalizeImageSourceChoice,
  resolvePickedAsset,
  mapImagePickerResult,
  analyzeEnabled,
};
