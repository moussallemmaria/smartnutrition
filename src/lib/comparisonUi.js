// FR-008 Comparison presentation helpers.

const {
  listRetainedAssessments,
  findAssessment,
} = require('./comparisonSample');

const COMPARISON_STATES = Object.freeze({
  LOADING: 'loading',
  ERROR: 'error',
  NONE: 'none',
  ONE: 'one',
  NO_PREVIOUS_RETAINED: 'no_previous_retained',
  READY: 'ready',
  UNAVAILABLE: 'unavailable',
});

function formatAssessmentDate(value) {
  if (!value) return '';
  // Accept date-only (YYYY-MM-DD) or full ISO timestamps from the API.
  const raw = String(value);
  const date = /^\d{4}-\d{2}-\d{2}$/.test(raw)
    ? new Date(`${raw}T12:00:00`)
    : new Date(raw);
  if (Number.isNaN(date.getTime())) return String(value);
  return date.toLocaleDateString(undefined, { dateStyle: 'medium' });
}

function toComparisonOption(item) {
  if (!item) return null;
  const id = item.id ?? item.bodyAssessmentId ?? item.BodyAssessmentId ?? null;
  if (!id) return null;
  const createdAt = item.createdAt ?? item.CreatedAt ?? item.recordedOn ?? null;
  const summary = item.estimateSummary ?? item.EstimateSummary ?? '';
  const comparable = item.comparable
    ?? item.retained
    ?? Boolean(String(summary).trim());
  const when = formatAssessmentDate(createdAt);
  return {
    id: String(id),
    title: when ? `Body assessment · ${when}` : 'Body assessment',
    recordedOn: createdAt,
    retained: Boolean(comparable),
    comparable: Boolean(comparable),
    note: item.note
      ?? (item.isSimulated || item.IsSimulated
        ? 'Simulated demonstration result'
        : item.hasBodyPhotos
          ? 'Completed assessment result'
          : 'Completed assessment result (photos not retained)'),
    estimateSummary: summary,
    photoRetentionStatus: item.photoRetentionStatus ?? item.PhotoRetentionStatus ?? null,
    photosRetained: item.photosRetained ?? item.PhotosRetained ?? false,
    hasBodyPhotos: item.hasBodyPhotos ?? item.HasBodyPhotos ?? false,
    isSimulated: item.isSimulated ?? item.IsSimulated ?? false,
  };
}

function listComparableAssessments(assessments) {
  return (assessments || [])
    .map(toComparisonOption)
    .filter((item) => item && item.comparable);
}

function assessmentOptionLabel(assessment) {
  if (!assessment) return '';
  const when = formatAssessmentDate(assessment.recordedOn);
  return when ? `${assessment.title}` : assessment.title;
}

function resolveComparisonState({
  loading = false,
  errorTitle = null,
  assessments,
  earlierId,
  newerId,
  totalAssessmentCount = null,
  comparisonAvailable = true,
} = {}) {
  if (loading) return COMPARISON_STATES.LOADING;
  if (errorTitle) return COMPARISON_STATES.ERROR;

  const comparable = listComparableAssessments(assessments);
  const total = totalAssessmentCount ?? (assessments || []).length;

  if (!comparisonAvailable && comparable.length >= 2 && earlierId && newerId && earlierId !== newerId) {
    return COMPARISON_STATES.UNAVAILABLE;
  }

  if (comparable.length === 0) {
    return total > 0 ? COMPARISON_STATES.NO_PREVIOUS_RETAINED : COMPARISON_STATES.NONE;
  }

  if (comparable.length === 1) {
    return COMPARISON_STATES.ONE;
  }

  if (earlierId && newerId && earlierId !== newerId) {
    return comparisonAvailable ? COMPARISON_STATES.READY : COMPARISON_STATES.UNAVAILABLE;
  }

  return COMPARISON_STATES.READY;
}

function describeComparisonState(state, errorTitle = null) {
  switch (state) {
    case COMPARISON_STATES.LOADING:
      return {
        kind: 'warning',
        title: 'Loading your assessments…',
        detail: 'Fetching completed body assessment results for comparison.',
      };
    case COMPARISON_STATES.ERROR:
      return {
        kind: 'danger',
        title: errorTitle || 'Comparison could not be loaded',
        detail: 'Check your connection and try again.',
      };
    case COMPARISON_STATES.NONE:
      return {
        kind: 'warning',
        title: 'No completed assessments yet',
        detail:
          'Comparison needs at least two completed body assessments. Run the AI Assessment demonstration and keep the assessment result.',
      };
    case COMPARISON_STATES.ONE:
      return {
        kind: 'warning',
        title: 'Only one completed assessment is available',
        detail:
          'Add another completed body assessment to compare earlier and newer results side by side.',
      };
    case COMPARISON_STATES.NO_PREVIOUS_RETAINED:
      return {
        kind: 'warning',
        title: 'No completed assessment results yet',
        detail:
          'Assessment records may exist, but comparison only uses assessments that have a saved result summary. Complete the demonstration on at least two assessments.',
      };
    case COMPARISON_STATES.UNAVAILABLE:
      return {
        kind: 'warning',
        title: 'Comparison information unavailable',
        detail:
          'These assessments cannot show differences yet.',
      };
    case COMPARISON_STATES.READY:
    default:
      return null;
  }
}

function canShowComparisonResults(state, earlierId, newerId) {
  return (
    state === COMPARISON_STATES.READY &&
    Boolean(earlierId) &&
    Boolean(newerId) &&
    earlierId !== newerId
  );
}

function orderAssessmentPair(first, second) {
  if (!first || !second) return { earlier: first, newer: second };
  const firstTime = Date.parse(first.recordedOn || first.createdAt || 0);
  const secondTime = Date.parse(second.recordedOn || second.createdAt || 0);
  if (Number.isFinite(firstTime) && Number.isFinite(secondTime) && firstTime > secondTime) {
    return { earlier: second, newer: first };
  }
  return { earlier: first, newer: second };
}

function buildSummaryComparisonRows(earlier, newer, apiRows = null) {
  if (Array.isArray(apiRows) && apiRows.length > 0) {
    return apiRows;
  }
  const ordered = orderAssessmentPair(earlier, newer);
  const earlierSummary = ordered.earlier?.estimateSummary?.trim()
    || 'No assessment summary is stored for the earlier assessment.';
  const newerSummary = ordered.newer?.estimateSummary?.trim()
    || 'No assessment summary is stored for the newer assessment.';
  return [
    {
      id: 'estimate-summary',
      label: 'Assessment result',
      earlier: earlierSummary,
      newer: newerSummary,
      change:
        'Stored assessment summaries are shown side by side. No numerical measurements are stored for automatic percentage or metric change calculations.',
    },
  ];
}

// Kept for sample/demo tests only. Live Comparison never invents metrics.
function buildPlaceholderRows() {
  return [
    {
      id: 'result-1',
      label: 'Assessment result',
      earlier: 'Earlier assessment information',
      newer: 'Newer assessment information',
      change: 'Available comparison information',
    },
  ];
}

function selectionSummary(assessments, earlierId, newerId) {
  const earlier = findAssessment(assessments, earlierId) || listComparableAssessments(assessments).find((item) => item.id === earlierId);
  const newer = findAssessment(assessments, newerId) || listComparableAssessments(assessments).find((item) => item.id === newerId);
  if (!earlier || !newer) {
    return 'Choose an earlier and a newer completed assessment to compare saved results.';
  }
  return `Comparing ${formatAssessmentDate(earlier.recordedOn)} with ${formatAssessmentDate(newer.recordedOn)}.`;
}

module.exports = {
  COMPARISON_STATES,
  formatAssessmentDate,
  toComparisonOption,
  listComparableAssessments,
  assessmentOptionLabel,
  resolveComparisonState,
  describeComparisonState,
  canShowComparisonResults,
  buildSummaryComparisonRows,
  orderAssessmentPair,
  buildPlaceholderRows,
  selectionSummary,
  // Back-compat alias used by sample tests.
  listRetainedAssessments,
};
