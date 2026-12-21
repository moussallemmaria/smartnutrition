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


// ---- Planning review, one question per screen (2026-12-08 redesign) -----------------

// How each question looks: a line icon, friendly answer labels (the server values are
// unchanged), and quick suggestions for the optional text questions.
const QUESTION_LOOK = Object.freeze({
  period_days: {
    iconName: 'calendar-outline',
    choices: { 3: '3 days', 7: '7 days', 14: '14 days' },
  },
  keep_meal_pattern: {
    iconName: 'restaurant-outline',
    choices: { yes: 'Yes, keep it', no: 'No, change it' },
  },
  upcoming_preferences: {
    iconName: 'chatbubble-ellipses-outline',
    suggestions: ['Quick meals', 'Easy to prep', 'More variety', 'Lighter dinners', 'Eating out more'],
  },
  desired_meals: {
    iconName: 'heart-outline',
    suggestions: ['Breakfast ideas', 'Salads', 'Soups', 'Lebanese dishes', 'Grilled chicken', 'Fish'],
  },
  prefer_variety: {
    iconName: 'repeat-outline',
    choices: { yes: 'Yes, mix it up', no: 'No, repeats are fine' },
  },
  busy_schedule: {
    iconName: 'time-outline',
    choices: { yes: 'Yes, busier', no: 'No, a usual week' },
  },
  goal_check_in: {
    iconName: 'flag-outline',
    choices: { yes: 'Yes, keep my goal', no: 'No, ease off' },
  },
});

function questionLook(questionCode) {
  return QUESTION_LOOK[questionCode] ?? { iconName: 'help-circle-outline' };
}

// The prompt without the "(optional)" suffix; optional questions show a "Skip" instead.
function cleanPrompt(prompt) {
  return String(prompt ?? '')
    .replace(/\s*\(optional\)\s*$/i, '')
    .trim();
}

function choiceLabel(questionCode, value) {
  const labels = questionLook(questionCode).choices;
  const key = String(value ?? '').trim().toLowerCase();
  if (labels && labels[key]) return labels[key];
  if (!key) return '';
  return key.charAt(0).toUpperCase() + key.slice(1);
}

// Short text for the review list.
function answerSummary(question) {
  const answer = String(question?.answerText ?? '').trim();
  if (!answer) return question?.required ? 'Not answered yet' : 'Skipped';
  return question.inputType === 'choice' ? choiceLabel(question.questionCode, answer) : answer;
}

// Tapping a suggestion adds it to the typed answer (comma separated, no duplicates).
function appendSuggestion(draft, suggestion) {
  const parts = String(draft ?? '')
    .split(',')
    .map((part) => part.trim())
    .filter(Boolean);
  if (parts.some((part) => part.toLowerCase() === String(suggestion).toLowerCase())) return parts.join(', ');
  return [...parts, suggestion].join(', ');
}

function missingRequired(questionnaire) {
  return (questionnaire?.questions ?? []).filter((item) => item.required && !String(item.answerText ?? '').trim());
}

// Where "Start" goes: the first unanswered required question, else the first unanswered one, else the review.
function firstOpenStep(questionnaire) {
  const questions = questionnaire?.questions ?? [];
  const required = questions.findIndex((item) => item.required && !String(item.answerText ?? '').trim());
  if (required >= 0) return required;
  const any = questions.findIndex((item) => !String(item.answerText ?? '').trim());
  return any >= 0 ? any : 'review';
}

// The step after a question: the next question, or the review at the end.
function stepAfter(index, questionnaire) {
  const count = questionnaire?.questions?.length ?? 0;
  return index + 1 < count ? index + 1 : 'review';
}

function stepBefore(step, questionnaire) {
  const count = questionnaire?.questions?.length ?? 0;
  if (step === 'review') return count > 0 ? count - 1 : 'welcome';
  if (typeof step === 'number' && step > 0) return step - 1;
  return 'welcome';
}

function adaptationChip(access) {
  if (!access) return null;
  return access.isAdvanced ? 'Premium · advanced personalization' : 'Free · basic personalization';
}

// "No, change it" on the meal pattern question (2026-12-21): the meals-per-day numbers to
// offer. The answer itself is only yes/no, so the new number is saved on the profile,
// which the next plan reads.
function mealsPerDayChoices(options, current) {
  const min = Number.isInteger(options?.minMealsPerDay) ? options.minMealsPerDay : 2;
  const max = Number.isInteger(options?.maxMealsPerDay) ? options.maxMealsPerDay : 6;
  return Array.from({ length: Math.max(0, max - min + 1) }, (_, index) => {
    const meals = min + index;
    return { value: meals, label: `${meals} meals a day`, current: meals === current };
  });
}

// Blockers that "Create my plan" can clear by itself: recalculating the nutrition
// assessment from the current profile (2026-12-21). Others need the user.
const SELF_FIXABLE_BLOCKERS = new Set(['AssessmentOutdated', 'NoAssessment']);
function canRefreshAssessment(blockerCodes) {
  return Array.isArray(blockerCodes) && blockerCodes.length > 0 && blockerCodes.every((code) => SELF_FIXABLE_BLOCKERS.has(code));
}

module.exports = {
  canRefreshAssessment,
  mealsPerDayChoices,
  QUESTION_LOOK,
  questionLook,
  cleanPrompt,
  choiceLabel,
  answerSummary,
  appendSuggestion,
  missingRequired,
  firstOpenStep,
  stepAfter,
  stepBefore,
  adaptationChip,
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
