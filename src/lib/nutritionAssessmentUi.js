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

const { pickExpiredPlan } = require('./planExpiryUi');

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
    isOutdated: raw.isOutdated ?? raw.IsOutdated ?? false,
    changes: (raw.changes ?? raw.Changes ?? []).map(pickChange),
    // FR-082. Present only on the recalculation that expired a plan.
    expiredPlan: pickExpiredPlan(raw),
  };
}

function pickChange(raw) {
  return {
    metric: raw?.metric ?? raw?.Metric ?? '',
    label: raw?.label ?? raw?.Label ?? '',
    unit: raw?.unit ?? raw?.Unit ?? null,
    previous: raw?.previous ?? raw?.Previous ?? null,
    current: raw?.current ?? raw?.Current ?? null,
  };
}

// FR-009. Digits match how each metric is shown on the review screen.
const CHANGE_DIGITS = Object.freeze({
  estimatedBmi: 1,
  proteinTargetG: 1,
  carbTargetG: 1,
  fatTargetG: 1,
});

function formatChange(change) {
  if (!change) return '';
  if (change.previous == null || change.current == null) {
    return `${change.label}: updated`;
  }
  const digits = CHANGE_DIGITS[change.metric] ?? 0;
  const unit = change.unit ? ` ${change.unit}` : '';
  return `${change.label}: ${formatNumber(change.previous, digits)} → ${formatNumber(change.current, digits)}${unit}`;
}

function describeOutdatedNotice(assessment) {
  if (!assessment?.isOutdated) return null;
  const lines = (assessment.changes ?? []).map(formatChange).filter(Boolean);
  return {
    kind: 'warning',
    title: 'Your profile changed since this assessment',
    body: lines.length
      ? 'Recalculate to update these values:'
      : 'Your current profile can no longer produce these values. Review your profile, then recalculate.',
    lines,
  };
}

function pickBlocker(raw) {
  return {
    code: raw?.code ?? raw?.Code ?? '',
    message: raw?.message ?? raw?.Message ?? '',
  };
}

// FR-009 checklist shown before plan generation (FR-010). Order is fixed so the
// screen reads the same way every time; each step is done unless a blocker names it.
const PLAN_STEPS = Object.freeze([
  { code: 'ProfileIncomplete', label: 'Required profile information complete' },
  { code: 'NoAssessment', label: 'Nutrition assessment generated' },
  { code: 'AssessmentOutdated', label: 'Assessment matches your current profile' },
  { code: 'DietitianReviewRequired', label: 'No dietitian review pending' },
]);

function buildPlanChecklist(readiness) {
  const blockers = readiness?.planBlockers ?? [];
  const byCode = Object.fromEntries(blockers.map((blocker) => [blocker.code, blocker]));
  const noAssessment = Boolean(byCode.NoAssessment);
  return PLAN_STEPS.map((step) => {
    const blocker = byCode[step.code];
    // Without an assessment there is nothing to compare, so that step is not done either.
    const done = !blocker && !(noAssessment && step.code === 'AssessmentOutdated');
    return { code: step.code, label: step.label, done, message: blocker?.message ?? null };
  });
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
    canGeneratePlan: raw.canGeneratePlan ?? raw.CanGeneratePlan ?? false,
    planBlockers: (raw.planBlockers ?? raw.PlanBlockers ?? []).map(pickBlocker),
    // FR-082. An expired plan with no replacement yet.
    expiredPlan: pickExpiredPlan(raw),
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
  formatChange,
  describeOutdatedNotice,
  buildPlanChecklist,
};
