const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  NUTRITION_ASSESSMENT_STATES,
  describeMedicalNotice,
  formatAssessmentWhen,
  formatNumber,
  pickAssessmentFields,
  pickReadiness,
  resolveNutritionAssessmentState,
} = require('./nutritionAssessmentUi');

test('missing-information state wins over stale assessment', () => {
  assert.equal(
    resolveNutritionAssessmentState({
      readiness: { isReady: false, missingFields: [{ field: 'goal' }] },
      assessment: { assessmentId: 'x' },
    }),
    NUTRITION_ASSESSMENT_STATES.MISSING_PROFILE,
  );
});

test('loading calculating recalculating and error states', () => {
  assert.equal(resolveNutritionAssessmentState({ loading: true }), NUTRITION_ASSESSMENT_STATES.LOADING);
  assert.equal(resolveNutritionAssessmentState({ calculating: true }), NUTRITION_ASSESSMENT_STATES.CALCULATING);
  assert.equal(
    resolveNutritionAssessmentState({ recalculating: true }),
    NUTRITION_ASSESSMENT_STATES.RECALCULATING,
  );
  assert.equal(
    resolveNutritionAssessmentState({ errorTitle: 'failed' }),
    NUTRITION_ASSESSMENT_STATES.ERROR,
  );
});

test('ready and successful result display states', () => {
  assert.equal(
    resolveNutritionAssessmentState({ readiness: { isReady: true }, assessment: null }),
    NUTRITION_ASSESSMENT_STATES.READY_TO_CALCULATE,
  );
  assert.equal(
    resolveNutritionAssessmentState({
      readiness: { isReady: true },
      assessment: { assessmentId: 'a1' },
    }),
    NUTRITION_ASSESSMENT_STATES.SHOWING_RESULT,
  );
  assert.equal(resolveNutritionAssessmentState({}), NUTRITION_ASSESSMENT_STATES.UNAVAILABLE);
});

test('medical notice appears only when consultation is required', () => {
  assert.equal(describeMedicalNotice({ requiresDietitianConsultationBeforeMealPlanning: false }), null);
  const notice = describeMedicalNotice({ requiresDietitianConsultationBeforeMealPlanning: true });
  assert.match(notice.title, /Dietitian consultation/i);
  assert.match(notice.body, /BR-004/);
});

test('pick helpers normalize casing and formatters work', () => {
  const readiness = pickReadiness({
    IsReady: false,
    MissingFields: [{ Field: 'heightCm', Label: 'Height', Message: 'Enter height.' }],
    LatestAssessment: {
      AssessmentId: '11111111-1111-1111-1111-111111111111',
      EstimatedBmi: 23.9,
      Disclaimer: 'Estimates only.',
    },
    RequiresDietitianConsultationBeforeMealPlanning: true,
  });
  assert.equal(readiness.isReady, false);
  assert.equal(readiness.missingFields[0].field, 'heightCm');
  assert.equal(readiness.latestAssessment.estimatedBmi, 23.9);
  assert.equal(readiness.requiresDietitianConsultationBeforeMealPlanning, true);

  const assessment = pickAssessmentFields({
    assessmentId: 'a',
    calorieTarget: 1800,
    proteinTargetG: 120,
  });
  assert.equal(assessment.calorieTarget, 1800);
  assert.equal(formatNumber(23.91, 1), Number(23.9).toLocaleString(undefined, {
    minimumFractionDigits: 1,
    maximumFractionDigits: 1,
  }));
  assert.equal(formatNumber(undefined), '—');
  assert.ok(formatAssessmentWhen('2026-11-13T16:00:00Z'));
  assert.equal(formatAssessmentWhen('not-a-date'), null);
});

// FR-009 review.
const {
  buildPlanChecklist,
  describeOutdatedNotice,
  formatChange,
} = require('./nutritionAssessmentUi');

test('maps outdated flag, changes, and plan blockers from the API', () => {
  const assessment = pickAssessmentFields({
    assessmentId: 'a',
    isOutdated: true,
    changes: [{ metric: 'calorieTarget', label: 'Daily calories', unit: 'kcal', previous: 1800, current: 1950 }],
  });
  assert.equal(assessment.isOutdated, true);
  assert.deepEqual(assessment.changes[0], {
    metric: 'calorieTarget',
    label: 'Daily calories',
    unit: 'kcal',
    previous: 1800,
    current: 1950,
  });

  const readiness = pickReadiness({
    isReady: true,
    CanGeneratePlan: false,
    PlanBlockers: [{ Code: 'AssessmentOutdated', Message: 'Recalculate.' }],
  });
  assert.equal(readiness.canGeneratePlan, false);
  assert.deepEqual(readiness.planBlockers, [{ code: 'AssessmentOutdated', message: 'Recalculate.' }]);
});

test('older responses without FR-009 fields default to current and blocked', () => {
  assert.equal(pickAssessmentFields({ assessmentId: 'a' }).isOutdated, false);
  assert.deepEqual(pickAssessmentFields({ assessmentId: 'a' }).changes, []);
  assert.equal(pickReadiness({ isReady: true }).canGeneratePlan, false);
});

test('formats numeric and text-only changes', () => {
  assert.equal(
    formatChange({ metric: 'calorieTarget', label: 'Daily calories', unit: 'kcal', previous: 1800, current: 1950 }),
    'Daily calories: 1,800 → 1,950 kcal',
  );
  assert.equal(
    formatChange({ metric: 'estimatedBmi', label: 'BMI', unit: null, previous: 23.9, current: 25.7 }),
    'BMI: 23.9 → 25.7',
  );
  assert.equal(formatChange({ metric: 'nutritionalDirection', label: 'Nutritional direction' }), 'Nutritional direction: updated');
});

test('outdated notice only appears for an outdated assessment', () => {
  assert.equal(describeOutdatedNotice({ isOutdated: false, changes: [] }), null);
  assert.equal(describeOutdatedNotice(null), null);

  const notice = describeOutdatedNotice({
    isOutdated: true,
    changes: [{ metric: 'waterTargetMl', label: 'Daily water', unit: 'ml', previous: 2275, current: 2800 }],
  });
  assert.equal(notice.kind, 'warning');
  assert.deepEqual(notice.lines, ['Daily water: 2,275 → 2,800 ml']);

  const uncalculable = describeOutdatedNotice({ isOutdated: true, changes: [] });
  assert.deepEqual(uncalculable.lines, []);
  assert.match(uncalculable.body, /no longer/);
});

test('plan checklist marks each blocked step', () => {
  const ready = buildPlanChecklist({ planBlockers: [] });
  assert.equal(ready.length, 4);
  assert.ok(ready.every((step) => step.done));

  const blocked = buildPlanChecklist({
    planBlockers: [
      { code: 'AssessmentOutdated', message: 'Recalculate first.' },
      { code: 'DietitianReviewRequired', message: 'Dietitian review.' },
    ],
  });
  assert.deepEqual(
    blocked.map((step) => [step.code, step.done]),
    [
      ['ProfileIncomplete', true],
      ['NoAssessment', true],
      ['AssessmentOutdated', false],
      ['DietitianReviewRequired', false],
    ],
  );
  assert.equal(blocked[2].message, 'Recalculate first.');
});

test('without an assessment the matches-profile step is not done', () => {
  const steps = buildPlanChecklist({ planBlockers: [{ code: 'NoAssessment', message: 'Generate it.' }] });
  const outdated = steps.find((step) => step.code === 'AssessmentOutdated');
  assert.equal(outdated.done, false);
  assert.equal(outdated.message, null);
});
