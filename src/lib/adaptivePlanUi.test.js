const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  describeAdaptationLevel,
  isPlanningReviewPath,
  isProfileOrSettingsPath,
  pickAdaptivePlan,
  pickQuestionnaire,
  pickReviewStatus,
  shouldLockMainApp,
} = require('./adaptivePlanUi.js');

test('review status defaults safely and locks the main app when required', () => {
  const locked = pickReviewStatus({
    reviewRequired: true,
    mainAppLocked: true,
    questionnaireCompleted: false,
    canGenerate: false,
    access: { planCode: 'Free', adaptationLevel: 'Basic', isAdvanced: false },
    message: 'Complete the questionnaire.',
  });
  assert.equal(locked.reviewRequired, true);
  assert.equal(shouldLockMainApp(locked), true);
  assert.equal(describeAdaptationLevel(locked.access).includes('basic'), true);
});

test('premium advanced access is described without inventing features', () => {
  const access = pickReviewStatus({
    reviewRequired: false,
    mainAppLocked: false,
    access: { planCode: 'Premium', isPremium: true, adaptationLevel: 'Advanced', isAdvanced: true },
  }).access;
  assert.equal(access.isAdvanced, true);
  assert.match(describeAdaptationLevel(access), /advanced/i);
});

test('questionnaire pick maps current question and reasons preview', () => {
  const q = pickQuestionnaire({
    questionnaireId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    status: 'Pending',
    currentIndex: 1,
    questions: [
      { questionCode: 'period_days', prompt: 'Days?', inputType: 'choice', choices: ['7'], required: true, answerText: '7' },
      { questionCode: 'keep_meal_pattern', prompt: 'Keep?', inputType: 'choice', choices: ['yes', 'no'], required: true },
    ],
    adaptationReasonsPreview: ['Using your current profile and nutrition assessment targets.'],
    access: { adaptationLevel: 'Basic' },
  });
  assert.equal(q.questions.length, 2);
  assert.equal(q.currentIndex, 1);
  assert.equal(q.adaptationReasonsPreview.length, 1);
});

test('adaptive plan pick keeps reasons without inventing meals', () => {
  const result = pickAdaptivePlan({
    plan: { planId: 'p1', status: 'Active' },
    adaptationLevel: 'Advanced',
    adaptationReasons: ['Applying advanced personalization from your Premium adaptive meal plan access.'],
    access: { isAdvanced: true, adaptationLevel: 'Advanced' },
  });
  assert.equal(result.adaptationLevel, 'Advanced');
  assert.equal(result.plan.planId, 'p1');
  assert.equal(result.adaptationReasons.length, 1);
});

test('profile remains accessible while review routes are recognized', () => {
  assert.equal(isPlanningReviewPath('/planning-review'), true);
  assert.equal(isProfileOrSettingsPath('/profile'), true);
  assert.equal(isProfileOrSettingsPath('/profile/edit'), true);
  assert.equal(isProfileOrSettingsPath('/home'), false);
});

// FR-055: the generated plan is shown right away.
const { summarizeGeneratedPlan } = require('./adaptivePlanUi');

test('generated plan summary shows length, dates and the first day', () => {
  const summary = summarizeGeneratedPlan({
    planId: 'p',
    startDate: '2026-12-06',
    endDate: '2026-12-12',
    targets: {},
    days: [
      {
        planDayId: 'd1',
        date: '2026-12-06',
        slots: [
          { slotId: 's1', slotType: 'Breakfast', options: [{ mealId: 'm1', name: 'Oatmeal' }, { mealId: 'm2', name: 'Eggs' }, { mealId: 'm3', name: 'Yogurt' }] },
          { slotId: 's2', slotType: 'Drink', options: [{ mealId: 'm4', name: 'Tea' }] },
        ],
      },
      { planDayId: 'd2', date: '2026-12-07', slots: [] },
    ],
  });
  assert.equal(summary.dayCount, 2);
  assert.ok(summary.range.length > 0);
  assert.deepEqual(summary.firstDay[0], { label: 'Breakfast', name: 'Oatmeal', optionCount: 3 });
  assert.equal(summary.firstDay[1].optionCount, 1);
  assert.equal(summarizeGeneratedPlan(null), null);
  assert.equal(summarizeGeneratedPlan({ days: [] }), null);
});

// ---- Planning review, one question per screen (2026-12-08 redesign) -----------------
const {
  QUESTION_LOOK,
  adaptationChip,
  answerSummary,
  appendSuggestion,
  choiceLabel,
  cleanPrompt,
  firstOpenStep,
  missingRequired,
  questionLook,
  stepAfter,
  stepBefore,
} = require('./adaptivePlanUi');

const reviewQuestions = {
  questions: [
    { questionCode: 'period_days', inputType: 'choice', required: true, answerText: '7' },
    { questionCode: 'keep_meal_pattern', inputType: 'choice', required: true, answerText: null },
    { questionCode: 'upcoming_preferences', inputType: 'text', required: false, answerText: null },
    { questionCode: 'desired_meals', inputType: 'text', required: false, answerText: 'Soups' },
  ],
};

test('every server question code has an icon; choices get friendly labels', () => {
  for (const code of ['period_days', 'keep_meal_pattern', 'upcoming_preferences', 'desired_meals', 'prefer_variety', 'busy_schedule', 'goal_check_in']) {
    assert.ok(QUESTION_LOOK[code]?.iconName, code);
  }
  assert.equal(questionLook('unknown').iconName, 'help-circle-outline');
  assert.equal(choiceLabel('period_days', '14'), '14 days');
  assert.equal(choiceLabel('keep_meal_pattern', 'yes'), 'Yes, keep it');
  assert.equal(choiceLabel('busy_schedule', 'NO'), 'No, a usual week');
  assert.equal(choiceLabel('unknown', 'maybe'), 'Maybe');
  assert.equal(choiceLabel('unknown', ''), '');
});

test('optional prompts drop the "(optional)" suffix', () => {
  assert.equal(cleanPrompt('Any preferences for the upcoming period? (optional)'), 'Any preferences for the upcoming period?');
  assert.equal(cleanPrompt('How many days?'), 'How many days?');
  assert.equal(cleanPrompt(null), '');
});

test('review summary: friendly choice, typed text, skipped, or missing', () => {
  const [period, keep, upcoming, desired] = reviewQuestions.questions;
  assert.equal(answerSummary(period), '7 days');
  assert.equal(answerSummary(keep), 'Not answered yet');
  assert.equal(answerSummary(upcoming), 'Skipped');
  assert.equal(answerSummary(desired), 'Soups');
});

test('suggestion chips add to the typed answer without duplicates', () => {
  assert.equal(appendSuggestion('', 'Salads'), 'Salads');
  assert.equal(appendSuggestion('Soups', 'Salads'), 'Soups, Salads');
  assert.equal(appendSuggestion('Soups, salads', 'Salads'), 'Soups, salads');
});

test('steps: start at the first missing required answer, skip forward, review at the end', () => {
  assert.equal(firstOpenStep(reviewQuestions), 1);
  assert.deepEqual(missingRequired(reviewQuestions).map((item) => item.questionCode), ['keep_meal_pattern']);
  assert.equal(stepAfter(2, reviewQuestions), 3);
  assert.equal(stepAfter(3, reviewQuestions), 'review');
  assert.equal(stepBefore('review', reviewQuestions), 3);
  assert.equal(stepBefore(1, reviewQuestions), 0);
  assert.equal(stepBefore(0, reviewQuestions), 'welcome');
  const allAnswered = { questions: [{ questionCode: 'a', required: true, answerText: 'x' }] };
  assert.equal(firstOpenStep(allAnswered), 'review');
  assert.equal(firstOpenStep({ questions: [{ required: false, answerText: '' }] }), 0);
});

test('plan level chip', () => {
  assert.equal(adaptationChip({ isAdvanced: true }), 'Premium · advanced personalization');
  assert.equal(adaptationChip({ isAdvanced: false }), 'Free · basic personalization');
  assert.equal(adaptationChip(null), null);
});

test('changing the meal pattern offers the profile meals-per-day range', () => {
  const { mealsPerDayChoices } = require('./adaptivePlanUi');
  const choices = mealsPerDayChoices({ minMealsPerDay: 2, maxMealsPerDay: 5 }, 3);
  assert.deepEqual(choices.map((item) => item.value), [2, 3, 4, 5]);
  assert.equal(choices.find((item) => item.current).value, 3);
  assert.equal(choices[0].label, '2 meals a day');
  assert.deepEqual(mealsPerDayChoices(null, null).map((item) => item.value), [2, 3, 4, 5, 6]);
});

test('Create my plan refreshes the assessment only when that is the sole blocker', () => {
  const { canRefreshAssessment } = require('./adaptivePlanUi');
  assert.equal(canRefreshAssessment(['AssessmentOutdated']), true);
  assert.equal(canRefreshAssessment(['NoAssessment']), true);
  assert.equal(canRefreshAssessment(['AssessmentOutdated', 'ProfileIncomplete']), false);
  assert.equal(canRefreshAssessment(['DietitianReviewRequired']), false);
  assert.equal(canRefreshAssessment([]), false);
  assert.equal(canRefreshAssessment(undefined), false);
});
