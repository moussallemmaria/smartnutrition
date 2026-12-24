// FR-080 Progress Photos: pure helpers plus source checks on the screen, the API and the Progress link.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ui = require('./progressPhotosUi');

const root = path.join(__dirname, '..');
const read = (relative) => fs.readFileSync(path.join(root, relative), 'utf8');
const photo = (id, createdAt, url = `https://signed.example/${id}?token=t`) => ({ photoId: id, createdAt, url });

test('the gallery keeps well-formed photos newest first and drops non-https urls', () => {
  const photos = ui.pickPhotos({
    photos: [
      photo('a', '2026-11-01T08:00:00Z'),
      photo('c', '2026-12-01T08:00:00Z', 'http://public.example/x.jpg'),
      photo('b', '2026-11-15T08:00:00Z', null),
      { photoId: 'bad', createdAt: 'not a date' },
      null,
    ],
  });
  assert.deepEqual(photos.map((item) => item.photoId), ['c', 'b', 'a']);
  assert.equal(photos[0].url, null);
  assert.equal(photos[1].url, null);
  assert.match(photos[2].url, /^https:/);
  assert.deepEqual(ui.pickPhotos(null), []);
});

test('loading, error, empty and ready states', () => {
  assert.equal(ui.galleryState({ loading: true, error: null, photos: [] }), 'loading');
  assert.equal(ui.galleryState({ loading: false, error: 'x', photos: [] }), 'error');
  assert.equal(ui.galleryState({ loading: false, error: null, photos: [] }), 'empty');
  assert.equal(ui.galleryState({ loading: true, error: 'x', photos: [photo('a', '2026-12-01')] }), 'ready');
});

test('selection keeps at most two photos and a third tap replaces the oldest choice', () => {
  let selected = [];
  selected = ui.toggleCompareSelection(selected, 'a');
  assert.equal(ui.selectionHint(selected), ui.MESSAGES.pickOneMore);
  selected = ui.toggleCompareSelection(selected, 'b');
  assert.deepEqual(selected, ['a', 'b']);
  assert.equal(ui.selectionHint(selected), null);
  assert.deepEqual(ui.toggleCompareSelection(selected, 'c'), ['b', 'c']);
  assert.deepEqual(ui.toggleCompareSelection(selected, 'a'), ['b']);
  assert.equal(ui.selectionHint([]), ui.MESSAGES.pickTwo);
  assert.deepEqual(ui.pruneSelection(['a', 'gone'], [photo('a', '2026-12-01')]), ['a']);
});

test('the comparison puts the earlier photo first with both dates and the gap', () => {
  const photos = [photo('new', '2026-12-11T09:00:00Z'), photo('old', '2026-12-01T09:00:00Z')];
  const pair = ui.comparePair(photos, ['new', 'old'], 'en-GB');
  assert.equal(pair.before.photoId, 'old');
  assert.equal(pair.after.photoId, 'new');
  assert.equal(pair.daysApart, 10);
  assert.equal(pair.label, '10 days apart');
  assert.match(pair.before.dateLabel, /1 Dec 2026/);
  assert.match(pair.after.dateLabel, /11 Dec 2026/);
  assert.equal(ui.comparePair(photos, ['new']), null);
  assert.equal(ui.comparePair(photos, ['new', 'missing']), null);
  assert.equal(ui.comparePair([photo('x', '2026-12-01T10:00:00'), photo('y', '2026-12-01T12:00:00')], ['x', 'y']).label, 'Same day');
});

test('failure messages use the server wording for validation, role and limit answers', () => {
  const invalid = { title: 'The photo is not valid.', errors: { photo: ['Use a JPEG, PNG or WebP photo.'] } };
  assert.equal(ui.describePhotoFailure(400, invalid, 'x'), 'Use a JPEG, PNG or WebP photo.');
  assert.equal(ui.describePhotoFailure(403, null, 'x'), ui.MESSAGES.regularOnly);
  assert.equal(ui.describePhotoFailure(404, null, 'x'), ui.MESSAGES.notFound);
  assert.equal(ui.describePhotoFailure(409, { title: 'Limit.' }, 'x'), 'Limit.');
  assert.match(ui.describePhotoFailure(413, null, 'x'), /5 MB/);
  assert.equal(ui.describePhotoFailure(503, { title: 'Server detail' }, 'fallback'), 'fallback');
});

test('the API never sends a user id and uses the private endpoints only', () => {
  const api = read('api/progressPhotos.js');
  assert.match(api, /'\/api\/account\/progress-photos'/);
  assert.match(api, /method: 'POST'/);
  assert.match(api, /method: 'DELETE'/);
  assert.match(api, /Authorization: `Bearer \$\{token\}`/);
  assert.match(api, /buildNativeFoodPhotoFormData/);
  assert.doesNotMatch(api, /userId|UserID|storagePath|\/public\//);
});

test('the screen has the upload, gallery, compare, delete-confirm and state handling', () => {
  const screen = read('app/progress-photos/index.js');
  for (const needle of [
    'uploadProgressPhoto(',
    'listProgressPhotos(',
    'deleteProgressPhoto(',
    'launchCameraAsync',
    'launchImageLibraryAsync',
    'comparePair(',
    'toggleCompareSelection(',
    "state === 'loading'",
    "state === 'error'",
    "state === 'empty'",
    'Saving your photo',
    'MESSAGES.deleteTitle',
    'RefreshControl',
  ]) {
    assert.ok(screen.includes(needle), `missing ${needle}`);
  }
  // Delete runs only from the confirm step, and both upload and delete refresh the gallery.
  assert.match(screen, /confirmDelete \?[\s\S]*onPress=\{remove\}/);
  assert.ok((screen.match(/await load\(\{ soft: true \}\)/g) || []).length >= 2);
  // Personal tracking only: no AI analysis or body measurement calls.
  assert.doesNotMatch(screen, /analyzeFoodPhoto|analyzeBodyAssessment|estimate/);
});

test('iPhone library photos are requested in a compatible format, not HEIC', () => {
  const screen = read('app/progress-photos/index.js');
  assert.match(screen, /launchImageLibraryAsync\(\{[\s\S]*?preferredAssetRepresentationMode:\s*ImagePicker\.UIImagePickerPreferredAssetRepresentationMode\?\.Compatible/);
});

test('Progress links to the progress photos screen', () => {
  const progress = read('app/progress/index.js');
  assert.equal(ui.PROGRESS_PHOTOS_ROUTE, '/progress-photos');
  assert.match(progress, /router\.push\(PROGRESS_PHOTOS_ROUTE\)/);
  assert.ok(fs.existsSync(path.join(root, 'app/progress-photos/index.js')));
});
