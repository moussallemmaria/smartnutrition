// FR-007 photo retention presentation helpers.

const PHOTO_RETENTION_STATUSES = Object.freeze({
  NOT_APPLICABLE: 'NotApplicable',
  DECISION_REQUIRED: 'DecisionRequired',
  RETAINED: 'Retained',
  DELETION_PENDING: 'DeletionPending',
  DELETED: 'Deleted',
});

function pickRetentionFields(raw) {
  if (!raw) return null;
  const status =
    raw.photoRetentionStatus
    ?? raw.PhotoRetentionStatus
    ?? PHOTO_RETENTION_STATUSES.NOT_APPLICABLE;
  return {
    photoRetentionChoice: raw.photoRetentionChoice ?? raw.PhotoRetentionChoice ?? false,
    photoRetentionDecidedAt: raw.photoRetentionDecidedAt ?? raw.PhotoRetentionDecidedAt ?? null,
    photoRetentionDecisionRequired:
      raw.photoRetentionDecisionRequired
      ?? raw.PhotoRetentionDecisionRequired
      ?? status === PHOTO_RETENTION_STATUSES.DECISION_REQUIRED,
    photoRetentionStatus: status,
    pendingCleanups: raw.pendingCleanups ?? raw.PendingCleanups ?? [],
    estimateSummary: raw.estimateSummary ?? raw.EstimateSummary ?? null,
    photos: raw.photos ?? raw.Photos ?? [],
  };
}

function describePhotoRetentionStatus(status) {
  switch (status) {
    case PHOTO_RETENTION_STATUSES.DECISION_REQUIRED:
      return {
        kind: 'warning',
        title: 'Photo retention decision required',
        body: 'Choose whether to save or delete the body assessment photographs for this assessment. Closing the app does not save consent to keep them.',
      };
    case PHOTO_RETENTION_STATUSES.RETAINED:
      return {
        kind: 'success',
        title: 'Photos retained',
        body: 'Your body assessment photographs stay in your private account storage for this assessment.',
      };
    case PHOTO_RETENTION_STATUSES.DELETION_PENDING:
      return {
        kind: 'warning',
        title: 'Photo deletion pending',
        body: 'Photographs were removed from your assessment, but private Storage cleanup is still pending. Use Retry cleanup. Do not treat this as fully deleted yet.',
      };
    case PHOTO_RETENTION_STATUSES.DELETED:
      return {
        kind: 'success',
        title: 'Photos deleted',
        body: 'Body assessment photographs for this assessment were deleted. The assessment result remains available without the photos.',
      };
    default:
      return null;
  }
}

function shouldPromptPhotoRetention(assessment) {
  const fields = pickRetentionFields(assessment);
  return Boolean(fields?.photoRetentionDecisionRequired);
}

module.exports = {
  PHOTO_RETENTION_STATUSES,
  pickRetentionFields,
  describePhotoRetentionStatus,
  shouldPromptPhotoRetention,
};
