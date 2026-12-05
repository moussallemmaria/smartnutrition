// FR-025 / FR-052–FR-055. Pure shaping for adaptive next-plan screens.

function pickAccess(raw) {
  return {
    planCode: raw?.planCode ?? 'Free',
    isPremium: raw?.isPremium === true,
    adaptationLevel: raw?.adaptationLevel ?? 'Basic',
    isAdvanced: raw?.isAdvanced === true,
    message: raw?.message ?? null,
  };
}

function pickReviewStatus(raw) {
  return {
    reviewRequired: raw?.reviewRequired === true,
    mainAppLocked: raw?.mainAppLocked === true,
    questionnaireCompleted: raw?.questionnaireCompleted === true,
    canGenerate: raw?.canGenerate === true,
    questionnaireId: raw?.questionnaireId ?? null,
    previousPlanId: raw?.previousPlanId ?? null,
    previousPlanEndDate: raw?.previousPlanEndDate ?? null,
    access: pickAccess(raw?.access),
    message: raw?.message ?? null,
  };
}

function pickQuestion(raw) {
  return {
    questionCode: raw?.questionCode ?? '',
    questionKind: raw?.questionKind ?? 'Core',
    prompt: raw?.prompt ?? '',
    inputType: raw?.inputType ?? 'text',
    choices: Array.isArray(raw?.choices) ? raw.choices.map(String) : null,
    answerText: raw?.answerText ?? null,
    required: raw?.required === true,
  };
}

function pickQuestionnaire(raw) {
  const questions = Array.isArray(raw?.questions) ? raw.questions.map(pickQuestion) : [];
  return {
    questionnaireId: raw?.questionnaireId ?? '',
    status: raw?.status ?? 'Pending',
    completed: raw?.completed === true,
    currentIndex: Number.isFinite(raw?.currentIndex) ? raw.currentIndex : 0,
    questions,
    access: pickAccess(raw?.access),
    adaptationReasonsPreview: Array.isArray(raw?.adaptationReasonsPreview)
      ? raw.adaptationReasonsPreview.map(String)
      : [],
  };
}

function pickAdaptivePlan(raw) {
  return {
    plan: raw?.plan ?? null,
    adaptationLevel: raw?.adaptationLevel ?? 'Basic',
    adaptationReasons: Array.isArray(raw?.adaptationReasons) ? raw.adaptationReasons.map(String) : [],
    access: pickAccess(raw?.access),
  };
}

// FR-055. What the "Next plan ready" screen shows: dates, length, and the first day's meals.
function summarizeGeneratedPlan(rawPlan) {
  const { formatPlanRange, pickPlan, slotLabel } = require('./mealPlanUi');
  const plan = pickPlan(rawPlan);
  if (!plan || !plan.days.length) return null;
  const first = plan.days[0];
  return {
    range: formatPlanRange(plan),
    dayCount: plan.days.length,
    firstDay: first.slots.map((slot) => ({
      label: slotLabel(slot.slotType),
      name: slot.options[0]?.name ?? null,
      optionCount: slot.options.length,
    })),
  };
}

function describeAdaptationLevel(access) {
  if (!access) return 'Checking adaptive access…';
  if (access.isAdvanced) return 'Premium: advanced adaptive personalization for your next plan.';
  return 'Free: basic adaptive personalization for your next plan.';
}

function shouldLockMainApp(review) {
  return Boolean(review?.mainAppLocked);
}

function isPlanningReviewPath(pathname) {
  if (typeof pathname !== 'string') return false;
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname;
  return path === '/planning-review';
}

function isProfileOrSettingsPath(pathname) {
  if (typeof pathname !== 'string') return false;
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname;
  return path === '/profile' || path.startsWith('/profile/');
}

module.exports = {
  pickAccess,
  pickReviewStatus,
  pickQuestion,
  pickQuestionnaire,
  pickAdaptivePlan,
  describeAdaptationLevel,
  summarizeGeneratedPlan,
  shouldLockMainApp,
  isPlanningReviewPath,
  isProfileOrSettingsPath,
};
