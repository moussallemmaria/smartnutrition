// FR-005 UI state helpers — pure functions for screen tests.

const NUTRITION_ASSESSMENT_STATES = Object.freeze({
  LOADING: 'loading',
  MISSING_PROFILE: 'missing_profile',
  READY_TO_CALCULATE: 'ready_to_calculate',
  SHOWING_RESULT: 'showing_result',
  CALCULATING: 'calculating',
  RECALCULATING: 'recalculating',
  UNAVAILABLE: 'unavailable',
  ERROR: 'error',
});

function resolveNutritionAssessmentState({
  loading = false,
  calculating = false,
  recalculating = false,
  readiness = null,
  assessment = null,
  errorTitle = null,
} = {}) {
  if (loading) return NUTRITION_ASSESSMENT_STATES.LOADING;
  if (calculating) return NUTRITION_ASSESSMENT_STATES.CALCULATING;
  if (recalculating) return NUTRITION_ASSESSMENT_STATES.RECALCULATING;
  if (errorTitle) return NUTRITION_ASSESSMENT_STATES.ERROR;
  if (readiness && readiness.isReady === false) return NUTRITION_ASSESSMENT_STATES.MISSING_PROFILE;
  if (assessment) return NUTRITION_ASSESSMENT_STATES.SHOWING_RESULT;
  if (readiness && readiness.isReady) return NUTRITION_ASSESSMENT_STATES.READY_TO_CALCULATE;
  return NUTRITION_ASSESSMENT_STATES.UNAVAILABLE;
}

function formatAssessmentWhen(iso) {
  if (!iso) return null;
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return null;
  return date.toLocaleString(undefined, {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

function formatNumber(value, digits = 0) {
  const number = Number(value);
  if (!Number.isFinite(number)) return '—';
  return number.toLocaleString(undefined, {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
  });
}

function describeMedicalNotice(assessmentOrReadiness) {
  const requires =
    assessmentOrReadiness?.requiresDietitianConsultationBeforeMealPlanning
    ?? assessmentOrReadiness?.RequiresDietitianConsultationBeforeMealPlanning
    ?? false;
  if (!requires) return null;
  return {
    kind: 'warning',
    title: 'Dietitian consultation required before automatic meal planning',
    body: 'Your profile lists medical conditions. SmartNutrition can show nutritional estimates, but automatic meal planning stays paused until a dietitian consultation allows it (BR-004).',
  };
}

function pickAssessmentFields(raw) {
  if (!raw) return null;
  return {
    assessmentId: raw.assessmentId ?? raw.AssessmentId ?? null,
    assessedAt: raw.assessedAt ?? raw.AssessedAt ?? null,
    estimatedBmi: raw.estimatedBmi ?? raw.EstimatedBmi ?? null,
    bmiCategory: raw.bmiCategory ?? raw.BmiCategory ?? null,
    estimatedBmr: raw.estimatedBmr ?? raw.EstimatedBmr ?? null,
    estimatedTdee: raw.estimatedTdee ?? raw.EstimatedTdee ?? null,
    calorieTarget: raw.calorieTarget ?? raw.CalorieTarget ?? null,
    proteinTargetG: raw.proteinTargetG ?? raw.ProteinTargetG ?? null,
    carbTargetG: raw.carbTargetG ?? raw.CarbTargetG ?? null,
    fatTargetG: raw.fatTargetG ?? raw.FatTargetG ?? null,
    waterTargetMl: raw.waterTargetMl ?? raw.WaterTargetMl ?? null,
    nutritionalDirection: raw.nutritionalDirection ?? raw.NutritionalDirection ?? '',
    bmrEquation: raw.bmrEquation ?? raw.BmrEquation ?? '',
    activityFactor: raw.activityFactor ?? raw.ActivityFactor ?? null,
    disclaimer: raw.disclaimer ?? raw.Disclaimer ?? '',
    requiresDietitianConsultationBeforeMealPlanning:
      raw.requiresDietitianConsultationBeforeMealPlanning
      ?? raw.RequiresDietitianConsultationBeforeMealPlanning
      ?? false,
    medicalConditionNames: raw.medicalConditionNames ?? raw.MedicalConditionNames ?? [],
    allergyNames: raw.allergyNames ?? raw.AllergyNames ?? [],
    dietaryPreferenceNames: raw.dietaryPreferenceNames ?? raw.DietaryPreferenceNames ?? [],
    foodDislikes: raw.foodDislikes ?? raw.FoodDislikes ?? [],
  };
}

function pickReadiness(raw) {
  if (!raw) return null;
  const missing = raw.missingFields ?? raw.MissingFields ?? [];
  return {
    isReady: raw.isReady ?? raw.IsReady ?? false,
    missingFields: missing.map((item) => ({
      field: item.field ?? item.Field ?? '',
      label: item.label ?? item.Label ?? '',
      message: item.message ?? item.Message ?? '',
    })),
    latestAssessment: pickAssessmentFields(raw.latestAssessment ?? raw.LatestAssessment),
    requiresDietitianConsultationBeforeMealPlanning:
      raw.requiresDietitianConsultationBeforeMealPlanning
      ?? raw.RequiresDietitianConsultationBeforeMealPlanning
      ?? false,
    disclaimer: raw.disclaimer ?? raw.Disclaimer ?? '',
  };
}

module.exports = {
  NUTRITION_ASSESSMENT_STATES,
  resolveNutritionAssessmentState,
  formatAssessmentWhen,
  formatNumber,
  describeMedicalNotice,
  pickAssessmentFields,
  pickReadiness,
};
