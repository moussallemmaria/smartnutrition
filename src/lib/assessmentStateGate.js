// Guards assessment UI state against stale refresh after the native image
// picker blurs/refocuses the screen (common on iOS Replace flows).

function bumpAssessmentEpoch(epoch) {
  return (Number.isFinite(epoch) ? epoch : 0) + 1;
}

function shouldAcceptAssessmentRefresh(startedAtEpoch, latestEpoch) {
  return startedAtEpoch === latestEpoch;
}

module.exports = {
  bumpAssessmentEpoch,
  shouldAcceptAssessmentRefresh,
};
