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
