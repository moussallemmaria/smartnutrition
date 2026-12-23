const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { ALREADY_REMOVED_TITLE, afterRemovalFailure, needsRefresh } = require('./bodyPhotoRemoval.js');
const { executePhotoUpload } = require('./bodyPhotoUpload.js');

const ID = 'a1b2c3d4-0000-4000-8000-000000000001';

test('after a failed removal, a view the server no longer has is reported as already removed', () => {
  const latest = { ok: true, assessment: { bodyAssessmentId: ID, uploadedViews: ['Side'] } };
  const check = afterRemovalFailure('Front', ID, latest);
  assert.equal(check.kind, 'already-removed');
  assert.equal(check.notice.kind, 'success');
  assert.equal(check.notice.title, 'This photo was already removed.');
  assert.equal(ALREADY_REMOVED_TITLE, 'This photo was already removed.');

  // PascalCase payloads are read too.
  assert.equal(afterRemovalFailure('Front', ID, { ok: true, assessment: { BodyAssessmentId: ID, UploadedViews: [] } }).kind, 'already-removed');
});

test('after a failed removal, the original error stays when the photo is still there or the state is unknown', () => {
  const present = { ok: true, assessment: { bodyAssessmentId: ID, uploadedViews: ['Front'] } };
  assert.equal(afterRemovalFailure('Front', ID, present).kind, 'still-present');
  // The reload failed, or returned another assessment: never claim it was removed.
  assert.equal(afterRemovalFailure('Front', ID, { ok: false }).kind, 'unknown');
  assert.equal(afterRemovalFailure('Front', ID, null).kind, 'unknown');
  assert.equal(afterRemovalFailure('Front', ID, { ok: true, assessment: null }).kind, 'unknown');
  assert.equal(
    afterRemovalFailure('Front', ID, { ok: true, assessment: { bodyAssessmentId: 'other', uploadedViews: [] } }).kind,
    'unknown',
  );
  assert.equal(afterRemovalFailure('Front', null, present).kind, 'unknown');
});

test('a successful removal whose read-back failed asks the screen to reload', () => {
  assert.equal(needsRefresh({ ok: true, photo: { refreshNeeded: true } }), true);
  assert.equal(needsRefresh({ ok: true, photo: { RefreshNeeded: true } }), true);
  assert.equal(needsRefresh({ ok: true, photo: { refreshNeeded: false } }), false);
  assert.equal(needsRefresh({ ok: true, photo: {} }), false);
  assert.equal(needsRefresh({ ok: false, photo: { refreshNeeded: true } }), false);
  assert.equal(needsRefresh(null), false);
});

test('photo removal and cleanup retry are never retried automatically', () => {
  const api = fs.readFileSync(path.join(__dirname, '../api/bodyAssessment.js'), 'utf8');
  assert.match(api, /photos\/\$\{encodeURIComponent\(view\)\}`,\s*\{ method: 'DELETE', token, retry: false \}/);
  assert.match(api, /photo-cleanups\/\$\{cleanupId\}\/retry`,\s*\{ method: 'POST', token, retry: false \}/);

  // The shared client honours retry: false before any automatic repeat.
  const http = fs.readFileSync(path.join(__dirname, '../api/http.js'), 'utf8');
  assert.match(http, /if \(options\.retry === false \|\| !shouldRetry\(first\)\) return reported\(path, first\);/);
});

test('a photo upload makes exactly one request, even when the server answers 503', async () => {
  let calls = 0;
  const result = await executePhotoUpload({
    baseUrl: 'http://127.0.0.1:5228',
    token: 'test-token',
    assessmentId: ID,
    form: {},
    fetchImpl: async () => {
      calls += 1;
      return { status: 503, json: async () => ({ title: 'Body assessment is temporarily unavailable.' }) };
    },
    AbortControllerCtor: class { constructor() { this.signal = {}; } abort() {} },
    setTimeoutFn: () => 0,
    clearTimeoutFn: () => {},
  });
  assert.equal(calls, 1);
  assert.equal(result.ok, false);
});

test('the screen reloads after a failed removal without repeating it, and reloads on refresh-needed', () => {
  const screen = fs.readFileSync(path.join(__dirname, '../app/assessment/index.js'), 'utf8');
  const start = screen.indexOf('const onRemove = useCallback(');
  const end = screen.indexOf('const onRetryCleanup = useCallback(');
  const onRemove = screen.slice(start, end);
  assert.ok(start > 0 && end > start);
  assert.equal((onRemove.match(/removeBodyPhoto\(/g) || []).length, 1);
  assert.match(onRemove, /if \(!removed\.ok\) \{[\s\S]*?getLatestBodyAssessment\(session\.accessToken\)[\s\S]*?afterRemovalFailure\(view, id, latest\)/);
  assert.match(onRemove, /check\.kind === 'already-removed'[\s\S]*?setNotice\(check\.notice\)/);
  assert.match(onRemove, /if \(needsRefresh\(removed\)\) \{[\s\S]*?await refresh\(\);/);

  const onRetry = screen.slice(end, screen.indexOf('const onAnalyze = useCallback('));
  assert.equal((onRetry.match(/retryBodyPhotoCleanup\(/g) || []).length, 1);
  assert.match(onRetry, /if \(needsRefresh\(retried\)\) \{[\s\S]*?await refresh\(\);/);
});
