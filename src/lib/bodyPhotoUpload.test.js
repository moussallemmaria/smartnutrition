const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  PHOTO_PATH_TEMPLATE,
  UPLOAD_TIMEOUT_MS,
  PENDING_CLEANUP_TITLE,
  assertNotRnUriFormPart,
  buildNativePhotoFormData,
  buildPhotoUploadHeaders,
  buildPhotoUploadUrl,
  buildWebPhotoFormData,
  describeNativeUploadParts,
  describeUploadHeaders,
  executePhotoUpload,
  mapPhotoUploadHttpResult,
} = require('./bodyPhotoUpload.js');

class FakeFormData {
  constructor() {
    this.parts = [];
  }

  append(name, value) {
    this.parts.push({ name, value });
  }
}

function fakeExpoFile(uri = 'file:///tmp/photo.jpg') {
  return {
    uri,
    name: 'photo.jpg',
    // Expo File implements Blob-like bytes/arrayBuffer — RN uri objects do not.
    bytes: async () => new Uint8Array([1, 2, 3]),
    arrayBuffer: async () => new ArrayBuffer(3),
  };
}

test('native multipart uses view + Expo File and rejects RN uri objects', () => {
  const expoFile = fakeExpoFile();
  const form = buildNativePhotoFormData('Front', expoFile, FakeFormData);
  assert.deepEqual(
    form.parts.map((p) => p.name),
    ['view', 'file'],
  );
  assert.equal(form.parts[0].value, 'Front');
  assert.equal(form.parts[1].value, expoFile);

  assert.throws(
    () =>
      buildNativePhotoFormData(
        'Front',
        { uri: 'file:///tmp/x.jpg', name: 'x.jpg', type: 'image/jpeg' },
        FakeFormData,
      ),
    /Unsupported FormDataPart implementation/,
  );
  assert.throws(
    () =>
      assertNotRnUriFormPart({
        uri: 'file:///tmp/x.jpg',
        name: 'x.jpg',
        type: 'image/jpeg',
      }),
    /Unsupported FormDataPart implementation/,
  );
});

test('web multipart keeps browser file field contract', () => {
  const webFile = { name: 'shot.png', type: 'image/png', size: 12 };
  const form = buildWebPhotoFormData('Side', webFile, FakeFormData);
  assert.deepEqual(
    form.parts.map((p) => p.name),
    ['view', 'file'],
  );
  assert.equal(form.parts[0].value, 'Side');
  assert.equal(form.parts[1].value, webFile);
});

test('authorization header is Bearer token and Content-Type is omitted', () => {
  const headers = buildPhotoUploadHeaders('access-token-value');
  assert.equal(headers.Accept, 'application/json');
  assert.equal(headers.Authorization, 'Bearer access-token-value');
  assert.equal(Object.prototype.hasOwnProperty.call(headers, 'Content-Type'), false);

  const described = describeUploadHeaders(headers);
  assert.equal(described.hasAuthorizationHeader, true);
  assert.equal(described.authorizationRedacted, 'Bearer [redacted]');
  assert.equal(described.contentTypeHeaderSet, false);
  assert.doesNotMatch(JSON.stringify(described), /access-token-value/);
});

test('request URL matches body-assessment photo contract', () => {
  assert.equal(
    buildPhotoUploadUrl('http://192.168.0.110:5228', 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee'),
    'http://192.168.0.110:5228/api/account/body-assessments/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee/photos',
  );
  assert.equal(PHOTO_PATH_TEMPLATE, '/api/account/body-assessments/{id}/photos');
  assert.equal(UPLOAD_TIMEOUT_MS, 120000);

  const parts = describeNativeUploadParts('Back', 'file:///private/var/photo.jpg', fakeExpoFile());
  assert.equal(parts.transport, 'expo-file-expo-fetch');
  assert.equal(parts.fileKind, 'expo-file-system.File');
  assert.deepEqual(parts.fields, ['view', 'file']);
  assert.doesNotMatch(JSON.stringify(parts), /private\/var/);
});

test('HTTP 200 success and HTTP 202 pending-cleanup mapping', () => {
  const ok = mapPhotoUploadHttpResult(200, { uploadedViews: ['Front'] });
  assert.equal(ok.ok, true);
  assert.equal(ok.complete, true);
  assert.equal(ok.pendingCleanup, false);

  const pending = mapPhotoUploadHttpResult(202, { uploadedViews: ['Front'] });
  assert.equal(pending.ok, true);
  assert.equal(pending.complete, false);
  assert.equal(pending.pendingCleanup, true);
  assert.equal(pending.title, PENDING_CLEANUP_TITLE);
});

test('HTTP error and unauthorized mapping', () => {
  const unauthorized = mapPhotoUploadHttpResult(401, null);
  assert.equal(unauthorized.ok, false);
  assert.equal(unauthorized.unauthorized, true);

  const bad = mapPhotoUploadHttpResult(400, { title: 'Use a JPEG, PNG, or WebP image.' });
  assert.equal(bad.ok, false);
  assert.equal(bad.httpError, true);
  assert.equal(bad.status, 400);
  assert.equal(bad.title, 'Use a JPEG, PNG, or WebP image.');
});

test('executePhotoUpload posts multipart with auth and maps success', async () => {
  const expoFile = fakeExpoFile();
  const form = buildNativePhotoFormData('Front', expoFile, FakeFormData);
  let captured;

  const result = await executePhotoUpload({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok_abc',
    assessmentId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    form,
    fetchImpl: async (url, options) => {
      captured = { url, options };
      return {
        status: 200,
        ok: true,
        json: async () => ({ uploadedViews: ['Front'], photos: [] }),
      };
    },
  });

  assert.equal(
    captured.url,
    'http://192.168.0.110:5228/api/account/body-assessments/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee/photos',
  );
  assert.equal(captured.options.method, 'POST');
  assert.equal(captured.options.headers.Authorization, 'Bearer tok_abc');
  assert.equal(captured.options.headers.Accept, 'application/json');
  assert.equal(Object.prototype.hasOwnProperty.call(captured.options.headers, 'Content-Type'), false);
  assert.equal(captured.options.body, form);
  assert.equal(result.ok, true);
  assert.equal(result.complete, true);
});

test('executePhotoUpload maps HTTP 202 pending cleanup', async () => {
  const result = await executePhotoUpload({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok',
    assessmentId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    form: buildNativePhotoFormData('Front', fakeExpoFile(), FakeFormData),
    fetchImpl: async () => ({
      status: 202,
      ok: true,
      json: async () => ({ pendingCleanups: [{ id: 'c1' }] }),
    }),
  });
  assert.equal(result.ok, true);
  assert.equal(result.pendingCleanup, true);
  assert.equal(result.complete, false);
});

test('executePhotoUpload maps HTTP errors', async () => {
  const result = await executePhotoUpload({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok',
    assessmentId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    form: buildNativePhotoFormData('Front', fakeExpoFile(), FakeFormData),
    fetchImpl: async () => ({
      status: 413,
      ok: false,
      json: async () => ({ title: 'The image must be 5 MB or smaller.' }),
    }),
  });
  assert.equal(result.ok, false);
  assert.equal(result.httpError, true);
  assert.equal(result.status, 413);
});

test('executePhotoUpload treats abort as timeout', async () => {
  class FakeAbortController {
    constructor() {
      this.signal = { aborted: false };
      this.abort = () => {
        this.signal.aborted = true;
      };
    }
  }

  const result = await executePhotoUpload({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok',
    assessmentId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    form: buildNativePhotoFormData('Front', fakeExpoFile(), FakeFormData),
    timeoutMs: 5,
    AbortControllerCtor: FakeAbortController,
    setTimeoutFn: (fn) => {
      fn();
      return 1;
    },
    clearTimeoutFn: () => {},
    fetchImpl: async () => {
      const err = new Error('aborted');
      err.name = 'AbortError';
      throw err;
    },
  });

  assert.equal(result.ok, false);
  assert.equal(result.timedOut, true);
  assert.match(result.title, /timed out after \d+ seconds/);
});
