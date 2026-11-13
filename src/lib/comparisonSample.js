// FR-008 temporary sample assessments for Comparison UI only.
// Not real user data. Never persisted. Replace when Body Assessment (Maria) is ready.

const SAMPLE_ASSESSMENTS = Object.freeze([
  Object.freeze({
    id: 'sample-assessment-a',
    title: 'Sample retained assessment',
    recordedOn: '2026-08-18',
    retained: true,
    note: 'Temporary UI sample — not a live assessment.',
  }),
  Object.freeze({
    id: 'sample-assessment-b',
    title: 'Sample retained assessment',
    recordedOn: '2026-10-02',
    retained: true,
    note: 'Temporary UI sample — not a live assessment.',
  }),
  Object.freeze({
    id: 'sample-assessment-c',
    title: 'Sample retained assessment',
    recordedOn: '2026-11-10',
    retained: true,
    note: 'Temporary UI sample — not a live assessment.',
  }),
  Object.freeze({
    id: 'sample-assessment-unretained',
    title: 'Sample assessment (not retained)',
    recordedOn: '2026-11-01',
    retained: false,
    note: 'Temporary UI sample — shows a record that was not kept for comparison.',
  }),
]);

const DEMO_SCENARIOS = Object.freeze({
  ready: Object.freeze({
    id: 'ready',
    label: 'Two samples ready',
    assessments: SAMPLE_ASSESSMENTS.filter((item) => item.retained),
    comparisonAvailable: true,
  }),
  none: Object.freeze({
    id: 'none',
    label: 'No saved assessments',
    assessments: [],
    comparisonAvailable: true,
  }),
  one: Object.freeze({
    id: 'one',
    label: 'Only one assessment',
    assessments: SAMPLE_ASSESSMENTS.filter((item) => item.id === 'sample-assessment-c'),
    comparisonAvailable: true,
  }),
  unretained: Object.freeze({
    id: 'unretained',
    label: 'No previous retained',
    assessments: SAMPLE_ASSESSMENTS.filter((item) => !item.retained),
    comparisonAvailable: true,
  }),
  unavailable: Object.freeze({
    id: 'unavailable',
    label: 'Comparison unavailable',
    assessments: SAMPLE_ASSESSMENTS.filter((item) => item.retained).slice(0, 2),
    comparisonAvailable: false,
  }),
});

function listRetainedAssessments(assessments) {
  return (assessments || []).filter((item) => item && item.retained);
}

function findAssessment(assessments, id) {
  if (!id) return null;
  return (assessments || []).find((item) => item.id === id) || null;
}

module.exports = {
  SAMPLE_ASSESSMENTS,
  DEMO_SCENARIOS,
  listRetainedAssessments,
  findAssessment,
};
