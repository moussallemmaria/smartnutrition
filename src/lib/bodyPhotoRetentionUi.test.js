const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  PHOTO_RETENTION_STATUSES,
  describePhotoRetentionStatus,
  pickRetentionFields,
  shouldPromptPhotoRetention,
} = require('./bodyPhotoRetentionUi');

test('decision required prompts after assessment until the user chooses', () => {
  const assessment = {
    photoRetentionDecisionRequired: true,
    photoRetentionStatus: PHOTO_RETENTION_STATUSES.DECISION_REQUIRED,
    estimateSummary: 'SIMULATED result',
  };
  assert.equal(shouldPromptPhotoRetention(assessment), true);
  const copy = describePhotoRetentionStatus(PHOTO_RETENTION_STATUSES.DECISION_REQUIRED);
  assert.match(copy.title, /decision required/i);
  assert.match(copy.body, /does not save consent/i);
});

test('retained and deleted states do not re-prompt', () => {
  assert.equal(
    shouldPromptPhotoRetention({
      photoRetentionDecisionRequired: false,
      photoRetentionStatus: PHOTO_RETENTION_STATUSES.RETAINED,
    }),
    false,
  );
  assert.equal(
    shouldPromptPhotoRetention({
      photoRetentionDecisionRequired: false,
      photoRetentionStatus: PHOTO_RETENTION_STATUSES.DELETED,
    }),
    false,
  );
  assert.match(
    describePhotoRetentionStatus(PHOTO_RETENTION_STATUSES.RETAINED).title,
    /retained/i,
  );
  assert.match(
    describePhotoRetentionStatus(PHOTO_RETENTION_STATUSES.DELETED).body,
    /assessment result remains/i,
  );
});

test('deletion pending never claims full deletion success', () => {
  const copy = describePhotoRetentionStatus(PHOTO_RETENTION_STATUSES.DELETION_PENDING);
  assert.match(copy.title, /pending/i);
  assert.match(copy.body, /Do not treat this as fully deleted/i);
});

test('pickRetentionFields normalizes casing', () => {
  const fields = pickRetentionFields({
    PhotoRetentionChoice: true,
    PhotoRetentionDecidedAt: '2026-11-13T16:00:00Z',
    PhotoRetentionDecisionRequired: false,
    PhotoRetentionStatus: 'Retained',
    PendingCleanups: [{ CleanupId: 'c1' }],
  });
  assert.equal(fields.photoRetentionChoice, true);
  assert.equal(fields.photoRetentionStatus, 'Retained');
  assert.equal(fields.pendingCleanups.length, 1);
});
