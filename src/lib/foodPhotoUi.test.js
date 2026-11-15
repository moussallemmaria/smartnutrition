const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickAnalysis,
  describeAccess,
  canAnalyze,
  subscriptionPrompt,
  formatMacro,
} = require('./foodPhotoUi');

test('food photo access defaults safely', () => {
  const access = pickAccess(null);
  assert.equal(access.canAnalyze, false);
  assert.equal(access.providerConfigured, false);
  assert.equal(canAnalyze(access), false);
});

test('premium unlimited food photo access reads clearly', () => {
  const access = pickAccess({
    planCode: 'Premium',
    isPremium: true,
    canAnalyze: true,
    isUnlimited: true,
    usedCount: 4,
    providerConfigured: true,
  });
  assert.match(describeAccess(access), /Premium/);
  assert.equal(canAnalyze(access), true);
  assert.equal(subscriptionPrompt(access), null);
});

test('exhausted free food photo allowance shows Premium prompt', () => {
  const access = pickAccess({
    planCode: 'Free',
    canAnalyze: false,
    usageLimit: 2,
    usedCount: 2,
    remaining: 0,
    message: 'Limit reached',
  });
  assert.equal(canAnalyze(access), false);
  assert.match(subscriptionPrompt(access).body, /Limit reached|Premium/);
});

test('analysis pick maps items without inventing food names', () => {
  const analysis = pickAnalysis({
    analysisId: 'a1',
    items: [{ itemId: 'i1', description: 'Grilled chicken', estimatedCalories: 220 }],
    access: { canAnalyze: true, isUnlimited: true, planCode: 'Premium' },
    providerIsLive: true,
  });
  assert.equal(analysis.providerIsLive, true);
  assert.equal(analysis.items[0].description, 'Grilled chicken');
  assert.equal(formatMacro(220, 'kcal'), '220 kcal');
});
