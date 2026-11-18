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
