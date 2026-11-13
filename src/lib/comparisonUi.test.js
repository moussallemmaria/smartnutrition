const { test } = require('node:test');
const assert = require('node:assert/strict');
const { DEMO_SCENARIOS, listRetainedAssessments } = require('./comparisonSample');
const {
  COMPARISON_STATES,
  assessmentOptionLabel,
  buildSummaryComparisonRows,
  canShowComparisonResults,
  describeComparisonState,
  formatAssessmentDate,
  listComparableAssessments,
  orderAssessmentPair,
  resolveComparisonState,
  toComparisonOption,
  buildPlaceholderRows,
} = require('./comparisonUi');

test('sample assessments are clearly temporary and never claim live ids', () => {
  const ready = DEMO_SCENARIOS.ready.assessments;
  assert.ok(ready.length >= 2);
  for (const item of ready) {
    assert.match(item.id, /^sample-/);
    assert.match(item.note, /sample/i);
    assert.equal(item.retained, true);
  }
});

test('resolveComparisonState covers empty and ready layouts', () => {
  assert.equal(
    resolveComparisonState({ assessments: [], earlierId: null, newerId: null }),
    COMPARISON_STATES.NONE,
  );
  assert.equal(
    resolveComparisonState({
      assessments: DEMO_SCENARIOS.one.assessments,
      earlierId: null,
      newerId: null,
    }),
    COMPARISON_STATES.ONE,
  );
  assert.equal(
    resolveComparisonState({
      assessments: DEMO_SCENARIOS.unretained.assessments,
      earlierId: null,
      newerId: null,
    }),
    COMPARISON_STATES.NO_PREVIOUS_RETAINED,
  );

  const retained = listRetainedAssessments(DEMO_SCENARIOS.ready.assessments);
  assert.equal(
    resolveComparisonState({
      assessments: DEMO_SCENARIOS.ready.assessments,
      earlierId: retained[0].id,
      newerId: retained[1].id,
      comparisonAvailable: true,
    }),
    COMPARISON_STATES.READY,
  );
  assert.equal(
    resolveComparisonState({
      assessments: DEMO_SCENARIOS.unavailable.assessments,
      earlierId: DEMO_SCENARIOS.unavailable.assessments[0].id,
      newerId: DEMO_SCENARIOS.unavailable.assessments[1].id,
      comparisonAvailable: false,
    }),
    COMPARISON_STATES.UNAVAILABLE,
  );
});

test('loading and error states are distinct', () => {
  assert.equal(resolveComparisonState({ loading: true }), COMPARISON_STATES.LOADING);
  assert.equal(
    resolveComparisonState({ errorTitle: 'failed', assessments: [] }),
    COMPARISON_STATES.ERROR,
  );
});

test('results only show for a distinct ready pair', () => {
  assert.equal(canShowComparisonResults(COMPARISON_STATES.READY, 'a', 'b'), true);
  assert.equal(canShowComparisonResults(COMPARISON_STATES.READY, 'a', 'a'), false);
  assert.equal(canShowComparisonResults(COMPARISON_STATES.NONE, 'a', 'b'), false);
  assert.equal(canShowComparisonResults(COMPARISON_STATES.UNAVAILABLE, 'a', 'b'), false);
});

test('empty-state copy encourages completed assessments', () => {
  const none = describeComparisonState(COMPARISON_STATES.NONE);
  assert.match(none.title, /no completed assessments/i);
  assert.match(none.detail, /at least two completed/i);

  const one = describeComparisonState(COMPARISON_STATES.ONE);
  assert.match(one.detail, /another completed/i);
});

test('live options map from API without inventing metrics', () => {
  const option = toComparisonOption({
    bodyAssessmentId: '11111111-1111-1111-1111-111111111111',
    createdAt: '2026-11-10T12:00:00Z',
    estimateSummary: 'SIMULATED demonstration result',
    isSimulated: true,
    hasBodyPhotos: false,
  });
  assert.equal(option.comparable, true);
  assert.match(option.note, /photos not retained|Simulated/i);
  assert.doesNotMatch(option.estimateSummary, /bmi|body fat %/i);

  const rows = buildSummaryComparisonRows(option, {
    ...option,
    bodyAssessmentId: '22222222-2222-2222-2222-222222222222',
    createdAt: '2026-11-12T12:00:00Z',
    estimateSummary: 'Later SIMULATED result',
  });
  assert.equal(rows.length, 1);
  assert.match(rows[0].change, /No numerical measurements/i);
});

test('pair ordering uses recorded dates', () => {
  const newer = { id: 'n', recordedOn: '2026-11-12', estimateSummary: 'newer' };
  const earlier = { id: 'e', recordedOn: '2026-10-01', estimateSummary: 'earlier' };
  const ordered = orderAssessmentPair(newer, earlier);
  assert.equal(ordered.earlier.id, 'e');
  assert.equal(ordered.newer.id, 'n');
});

test('assessments without summaries are not comparable', () => {
  const list = listComparableAssessments([
    { id: 'a', retained: false, estimateSummary: '' },
    { id: 'b', bodyAssessmentId: 'b', estimateSummary: 'done', createdAt: '2026-11-01' },
  ]);
  assert.equal(list.length, 1);
  assert.equal(list[0].id, 'b');
});

test('placeholder rows stay field-agnostic', () => {
  const rows = buildPlaceholderRows();
  assert.ok(rows.length >= 1);
  for (const row of rows) {
    assert.equal(row.label, 'Assessment result');
    assert.doesNotMatch(row.earlier, /bmi|fat|calorie|waist/i);
  }
});

test('labels format dates without inventing metrics', () => {
  assert.ok(formatAssessmentDate('2026-10-02'));
  assert.match(
    assessmentOptionLabel({
      title: 'Body assessment · 2 Oct 2026',
      recordedOn: '2026-10-02',
    }),
    /Body assessment/,
  );
});
