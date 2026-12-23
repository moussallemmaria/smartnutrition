// FR-080 Progress Photos. Pure helpers for the gallery, the comparison and the messages (no React, no network).
// Photos are private: the API returns short-lived signed URLs only, never a storage path or a public link.

const PROGRESS_PHOTOS_ROUTE = '/progress-photos';
const MAX_COMPARE = 2;
const DAY_MS = 24 * 60 * 60 * 1000;

const MESSAGES = Object.freeze({
  loadFailed: 'Your progress photos could not be loaded.',
  uploadFailed: 'The photo could not be saved. Nothing was stored. Try again.',
  deleteFailed: 'The photo could not be deleted. Nothing was removed. Try again.',
  notFound: 'This photo was already removed.',
  regularOnly: 'Progress photos are available to regular users.',
  saved: 'Progress photo saved.',
  deleted: 'Progress photo deleted.',
  empty: 'No progress photos yet. Add your first one to start tracking how you change over time.',
  noPreview: 'Preview unavailable. Pull to refresh.',
  pickTwo: 'Choose two photos to compare.',
  pickOneMore: 'Choose one more photo to compare.',
  deleteTitle: 'Delete this progress photo?',
  deleteBody: 'The photo is removed from your account and private storage. This cannot be undone.',
});

function validDate(value) {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? null : date;
}

// Keep only well-formed items and order them newest first (the server already does; this keeps the UI stable).
function pickPhotos(body) {
  const list = Array.isArray(body?.photos) ? body.photos : [];
  return list
    .filter((item) => item && typeof item.photoId === 'string' && validDate(item.createdAt))
    .map((item) => ({
      photoId: item.photoId,
      createdAt: item.createdAt,
      url: typeof item.url === 'string' && /^https:\/\//i.test(item.url) ? item.url : null,
    }))
    .sort((a, b) => validDate(b.createdAt) - validDate(a.createdAt) || (a.photoId < b.photoId ? 1 : -1));
}

function formatPhotoDate(value, locale) {
  const date = validDate(value);
  if (!date) return '';
  return date.toLocaleDateString(locale, { day: 'numeric', month: 'short', year: 'numeric' });
}

// Tap to select, tap again to unselect; a third tap replaces the oldest choice.
function toggleCompareSelection(selected, photoId) {
  const current = Array.isArray(selected) ? selected.filter(Boolean) : [];
  if (current.includes(photoId)) return current.filter((id) => id !== photoId);
  const next = [...current, photoId];
  return next.slice(-MAX_COMPARE);
}

// Drop selections whose photo no longer exists (after delete or refresh).
function pruneSelection(selected, photos) {
  const ids = new Set((photos || []).map((photo) => photo.photoId));
  return (selected || []).filter((id) => ids.has(id));
}

function selectionHint(selected) {
  const count = (selected || []).length;
  if (count >= MAX_COMPARE) return null;
  return count === 1 ? MESSAGES.pickOneMore : MESSAGES.pickTwo;
}

// The two chosen photos as { before, after, daysApart, label }, earlier on the left; null until two are chosen.
function comparePair(photos, selected, locale) {
  if (!Array.isArray(selected) || selected.length !== MAX_COMPARE) return null;
  const chosen = selected.map((id) => (photos || []).find((photo) => photo.photoId === id)).filter(Boolean);
  if (chosen.length !== MAX_COMPARE) return null;
  const [before, after] = [...chosen].sort((a, b) => validDate(a.createdAt) - validDate(b.createdAt));
  // Calendar days between the two dates (local time), so two photos taken the same day read "Same day".
  const dayStart = (value) => { const date = validDate(value); return new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime(); };
  const daysApart = Math.round(Math.abs(dayStart(after.createdAt) - dayStart(before.createdAt)) / DAY_MS);
  const label = daysApart === 0 ? 'Same day' : daysApart === 1 ? '1 day apart' : `${daysApart} days apart`;
  return {
    before: { ...before, dateLabel: formatPhotoDate(before.createdAt, locale) },
    after: { ...after, dateLabel: formatPhotoDate(after.createdAt, locale) },
    daysApart,
    label,
  };
}

// One screen state from the loading flags: loading | error | empty | ready.
function galleryState({ loading, error, photos }) {
  if (loading && !(photos || []).length) return 'loading';
  if (error && !(photos || []).length) return 'error';
  if (!(photos || []).length) return 'empty';
  return 'ready';
}

function firstFieldError(body) {
  const errors = body?.errors;
  if (!errors || typeof errors !== 'object') return null;
  for (const value of Object.values(errors)) {
    if (Array.isArray(value) && typeof value[0] === 'string' && value[0]) return value[0];
  }
  return null;
}

// Plain message for a failed API call. The server's own wording is used for validation, limit and role answers.
function describePhotoFailure(status, body, fallback) {
  if (status === 400) return firstFieldError(body) || body?.title || fallback;
  if (status === 403) return body?.title || MESSAGES.regularOnly;
  if (status === 404) return MESSAGES.notFound;
  if (status === 409) return body?.title || fallback;
  if (status === 413) return 'The photo is larger than 5 MB. Choose a smaller photo.';
  return fallback;
}

module.exports = {
  PROGRESS_PHOTOS_ROUTE,
  MAX_COMPARE,
  MESSAGES,
  pickPhotos,
  formatPhotoDate,
  toggleCompareSelection,
  pruneSelection,
  selectionHint,
  comparePair,
  galleryState,
  describePhotoFailure,
};
