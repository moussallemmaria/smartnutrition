// FR-006 / FR-007 photo removal: what the screen does after a removal attempt.
// Removing a photo cannot be safely repeated, so the client never retries it automatically
// (src/api/bodyAssessment.js passes retry: false). After a failed attempt the screen reloads the
// assessment and decides from the server's real state, instead of showing a misleading error.

const ALREADY_REMOVED_TITLE = 'This photo was already removed.';

function idOf(value) {
  return value?.bodyAssessmentId ?? value?.BodyAssessmentId ?? null;
}

function viewsOf(value) {
  const views = value?.uploadedViews ?? value?.UploadedViews;
  return Array.isArray(views) ? views : [];
}

// latest: the getLatestBodyAssessment result loaded after the failed removal.
// Returns 'already-removed' only when the server shows the same assessment without that view.
function afterRemovalFailure(view, assessmentId, latest) {
  if (!latest || latest.ok !== true || !latest.assessment) return { kind: 'unknown' };
  if (!assessmentId || idOf(latest.assessment) !== assessmentId) return { kind: 'unknown' };
  if (viewsOf(latest.assessment).includes(view)) return { kind: 'still-present' };
  return {
    kind: 'already-removed',
    notice: { kind: 'success', title: ALREADY_REMOVED_TITLE, fieldErrors: {}, errors: [] },
  };
}

// The server succeeded but could not read the assessment back; its placeholder lists are not the
// real state, so the screen must reload instead of applying them.
function needsRefresh(result) {
  const photo = result?.photo;
  return result?.ok === true && (photo?.refreshNeeded ?? photo?.RefreshNeeded) === true;
}

module.exports = {
  ALREADY_REMOVED_TITLE,
  afterRemovalFailure,
  needsRefresh,
};
