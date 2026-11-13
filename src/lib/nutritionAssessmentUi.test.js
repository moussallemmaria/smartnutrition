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
