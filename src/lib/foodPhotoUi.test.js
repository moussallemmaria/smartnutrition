const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickAnalysis,
  describeAccess,
  canAnalyze,
  canConfirm,
  describeConfirmState,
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
  assert.match(describeAccess(access), /this month/);
  assert.match(subscriptionPrompt(access).body, /Limit reached|Premium/);
});

test('free remaining food photo usage uses monthly wording', () => {
  const access = pickAccess({
    planCode: 'Free',
    canAnalyze: true,
    usageLimit: 3,
    usedCount: 1,
    remaining: 2,
  });
  assert.equal(describeAccess(access), '2 of 3 analyses remaining this month');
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

test('pending analysis with items can be confirmed', () => {
  const analysis = pickAnalysis({
    analysisId: 'a1',
    status: 'PendingConfirmation',
    items: [{ itemId: 'i1', description: 'Rice' }],
  });
  assert.equal(canConfirm(analysis), true);
  assert.equal(describeConfirmState(analysis, false).disabled, false);
  assert.match(describeConfirmState(analysis, false).title, /Confirm/);
});

test('confirmed discarded empty and busy analyses cannot confirm', () => {
  assert.equal(
    canConfirm(pickAnalysis({ status: 'Confirmed', items: [{ itemId: 'i1', description: 'x' }] })),
    false,
  );
  assert.equal(
    canConfirm(pickAnalysis({ status: 'Discarded', items: [{ itemId: 'i1', description: 'x' }] })),
    false,
  );
  assert.equal(canConfirm(pickAnalysis({ status: 'PendingConfirmation', items: [] })), false);
  assert.equal(
    describeConfirmState(
      pickAnalysis({ status: 'PendingConfirmation', items: [{ itemId: 'i1', description: 'x' }] }),
      true,
    ).disabled,
    true,
  );
  assert.match(
    describeConfirmState(pickAnalysis({ status: 'Confirmed', foodLogId: 'f1', items: [] }), false).title,
    /Already/,
  );
});

test('confirmed analysis maps food log link fields', () => {
  const analysis = pickAnalysis({
    analysisId: 'a1',
    status: 'Confirmed',
    foodLogId: 'flog',
    confirmedAt: '2026-11-15T12:00:00Z',
    items: [{ itemId: 'i1', description: 'Soup', foodLogItemId: 'fli1' }],
  });
  assert.equal(analysis.foodLogId, 'flog');
  assert.equal(analysis.items[0].foodLogItemId, 'fli1');
});
