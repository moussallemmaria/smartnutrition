const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  canCancelDeletionRequest,
  toDeletionRequestView,
  describePendingDeletion,
} = require('./deletionUi.js');

test('pending and unreviewed requests can be cancelled', () => {
  assert.equal(canCancelDeletionRequest('Pending'), true);
  assert.equal(canCancelDeletionRequest('Unreviewed'), true);
  assert.equal(canCancelDeletionRequest(null), false);
  assert.equal(canCancelDeletionRequest(''), false);
  assert.equal(canCancelDeletionRequest('Processing'), false);
  assert.equal(canCancelDeletionRequest('Failed'), false);
  assert.equal(canCancelDeletionRequest('Completed'), false);
  assert.equal(canCancelDeletionRequest('Cancelled'), false);
});

test('toDeletionRequestView normalizes API casing without inventing fields', () => {
  const view = toDeletionRequestView({
    deletionRequestId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    requestedAt: '2026-11-13T12:00:00Z',
    status: 'Pending',
    scheduledDeletionAt: '2026-12-13T12:00:00Z',
  });
  assert.equal(view.status, 'Pending');
  assert.equal(view.deletionRequestId, 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee');
  assert.equal(view.scheduledDeletionAt, '2026-12-13T12:00:00Z');
  assert.equal(toDeletionRequestView(null), null);
});

test('describePendingDeletion explains that data is not deleted yet', () => {
  const pending = describePendingDeletion({
    status: 'Pending',
    scheduledDeletionAt: '2026-12-13T12:00:00.000Z',
  });
  assert.equal(pending.kind, 'warning');
  assert.match(pending.title, /pending/i);
  assert.match(pending.title, /have not been deleted yet/i);

  const unreviewed = describePendingDeletion({ status: 'Unreviewed' });
  assert.match(unreviewed.title, /awaiting review/i);

  const processing = describePendingDeletion({ status: 'Processing' });
  assert.match(processing.title, /can no longer be cancelled/i);
  assert.equal(canCancelDeletionRequest('Processing'), false);
});
