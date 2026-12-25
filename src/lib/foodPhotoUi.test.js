const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickAnalysis,
  pickItem,
  describeAccess,
  canAnalyze,
  canConfirm,
  canCorrect,
  canSaveCorrections,
  correctionDraftsAreDirty,
  draftsFromAnalysis,
  validateCorrectionDrafts,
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
    items: [{ itemId: 'i1', description: 'Rice', quantityGrams: 120 }],
  });
  assert.equal(canConfirm(analysis), true);
  assert.equal(describeConfirmState(analysis, false).disabled, false);
  assert.match(describeConfirmState(analysis, false).title, /Confirm/);
});

test('confirmed discarded empty and busy analyses cannot confirm', () => {
  assert.equal(
    canConfirm(
      pickAnalysis({
        status: 'Confirmed',
        items: [{ itemId: 'i1', description: 'x', quantityGrams: 50 }],
      }),
    ),
    false,
  );
  assert.equal(
    canConfirm(
      pickAnalysis({
        status: 'Discarded',
        items: [{ itemId: 'i1', description: 'x', quantityGrams: 50 }],
      }),
    ),
    false,
  );
  assert.equal(canConfirm(pickAnalysis({ status: 'PendingConfirmation', items: [] })), false);
  assert.equal(
    describeConfirmState(
      pickAnalysis({
        status: 'PendingConfirmation',
        items: [{ itemId: 'i1', description: 'x', quantityGrams: 40 }],
      }),
      true,
    ).disabled,
    true,
  );
  assert.match(
    describeConfirmState(pickAnalysis({ status: 'Confirmed', foodLogId: 'f1', items: [] }), false).title,
    /Already/,
  );
});

test('pending analysis with missing or invalid grams cannot confirm', () => {
  const missing = pickAnalysis({
    status: 'PendingConfirmation',
    items: [{ itemId: 'i1', description: 'Rice', quantityGrams: null }],
  });
  assert.equal(canConfirm(missing), false);
  const state = describeConfirmState(missing, false);
  assert.equal(state.disabled, true);
  assert.match(state.title, /Missing portion/);
  assert.match(state.hint || '', /portion/);

  assert.equal(
    canConfirm(
      pickAnalysis({
        status: 'PendingConfirmation',
        items: [{ itemId: 'i1', description: 'Rice', quantityGrams: 0 }],
      }),
    ),
    false,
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

test('FR-042 correction drafts validate food name and positive grams', () => {
  const pending = pickAnalysis({
    status: 'PendingConfirmation',
    items: [
      {
        itemId: 'i1',
        description: 'Rice',
        quantityGrams: 120,
        nutritionSource: 'AiEstimate',
        nutritionNote: 'from AI',
      },
    ],
  });
  assert.equal(canCorrect(pending), true);
  assert.equal(canCorrect(pickAnalysis({ status: 'Confirmed', items: pending.items })), false);

  const drafts = draftsFromAnalysis(pending);
  assert.equal(drafts[0].quantityGrams, '120');
  assert.equal(validateCorrectionDrafts(drafts).ok, true);
  assert.equal(canSaveCorrections(pending, drafts, false), true);

  const bad = validateCorrectionDrafts([{ itemId: 'i1', description: '', quantityGrams: '0' }]);
  assert.equal(bad.ok, false);
  assert.ok(bad.errors['description-0']);
  assert.ok(bad.errors['quantity-0']);

  const item = pickItem({
    itemId: 'x',
    description: 'Soup',
    isUserCorrected: true,
    nutritionSource: 'ProportionalAiPortion',
    nutritionNote: 'scaled',
  });
  assert.equal(item.isUserCorrected, true);
  assert.equal(item.nutritionSource, 'ProportionalAiPortion');

  assert.equal(correctionDraftsAreDirty(pending, drafts), false);
  const dirtyDrafts = [{ itemId: 'i1', description: 'Rice', quantityGrams: '200' }];
  assert.equal(correctionDraftsAreDirty(pending, dirtyDrafts), true);
  const blocked = describeConfirmState(pending, false, dirtyDrafts);
  assert.equal(blocked.disabled, true);
  assert.match(blocked.title, /Save corrections/i);
});

test('food photo screen wires FR-042 correction save path', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const source = fs.readFileSync(path.join(__dirname, '../app/food-photo/index.js'), 'utf8');
  assert.match(source, /correctFoodPhotoItems/);
  // 2026-12-08: each food is saved on its own with a Save button (still saveCorrections).
  assert.match(source, /Save corrections|saveCorrections/);
  assert.match(source, /validateCorrectionDrafts/);
  assert.match(source, /correctionDraftsAreDirty/);
  const api = fs.readFileSync(path.join(__dirname, '../api/foodPhoto.js'), 'utf8');
  assert.match(api, /\/items/);
  assert.match(api, /method:\s*'PUT'/);
});

// ---- Food photo redesign (2026-12-08) ----------------------------------------------------
const { allowanceChip, analysisTotals, portionPresets, stepGrams, historyStatusChip } = require('./foodPhotoUi');

test('allowance chip shows what is left this month, or Premium', () => {
  assert.equal(allowanceChip({ isUnlimited: true }), 'Premium');
  assert.equal(allowanceChip({ usageLimit: 5, remaining: 2 }), '2 of 5 left');
  assert.equal(allowanceChip({ usageLimit: 5, usedCount: 5, remaining: null }), '0 of 5 left');
  assert.equal(allowanceChip({ usageLimit: null }), null);
  assert.equal(allowanceChip(null), null);
});

test('totals add up the detected foods', () => {
  assert.deepEqual(
    analysisTotals([
      { estimatedCalories: 250.4, proteinG: 30, carbsG: 0, fatG: 12 },
      { estimatedCalories: 230, proteinG: 4, carbsG: 50.6, fatG: null },
    ]),
    { calories: 480, proteinG: 34, carbsG: 51, fatG: 12 },
  );
  assert.deepEqual(analysisTotals(null), { calories: 0, proteinG: 0, carbsG: 0, fatG: 0 });
});

test('portion presets and the minus / plus step', () => {
  assert.deepEqual(
    portionPresets(180).map((size) => [size.label, size.grams]),
    [['Small', 135], ['Medium', 180], ['Large', 225]],
  );
  assert.deepEqual(portionPresets(null), []);
  assert.equal(stepGrams('180', 10), '190');
  assert.equal(stepGrams('5', -10), '1');
  assert.equal(stepGrams('', 10), '10');
});

test('recent list chips', () => {
  assert.deepEqual(historyStatusChip('Confirmed'), { label: 'Logged', tone: 'sage' });
  assert.deepEqual(historyStatusChip('PendingConfirmation'), { label: 'Not logged', tone: 'sand' });
  assert.equal(historyStatusChip('Discarded').label, 'Discarded');
});

test('FR-024 results: pastel-pink Add to today\'s log saves; Back to Food Log leaves without saving', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const screen = fs.readFileSync(path.join(__dirname, '../app/food-photo/index.js'), 'utf8');
  const actions = screen.slice(screen.indexOf('FR-024: saving is the pastel-pink'), screen.indexOf('// Step 3: edit one food'));

  // Both actions are offered together on the results.
  assert.match(actions, /"Add to today's log"/);
  assert.match(actions, /title="Back to Food Log"/);

  // Saving still goes through confirm, which is the only caller of the save request.
  assert.match(actions, /onPress=\{confirm\}/);
  const confirmFn = screen.slice(screen.indexOf('const confirm = async'), screen.indexOf('const startOver'));
  assert.match(confirmFn, /await confirmFoodPhotoAnalysis\(/);
  assert.equal((screen.match(/confirmFoodPhotoAnalysis\(/g) || []).length, 1);

  // Back only resets the view: it neither saves nor starts another analysis.
  assert.match(actions, /title="Back to Food Log"\s+onPress=\{startOver\}/);
  const startOver = screen.slice(screen.indexOf('const startOver'), screen.indexOf('const cancelEdit'));
  assert.match(startOver, /setStartView\(true\)/);
  assert.doesNotMatch(startOver, /await|confirmFoodPhotoAnalysis|analyzeFoodPhoto|ImagePicker/);

  // The primary button uses the existing pastel pink token (ui.blush), not black.
  const style = screen.slice(screen.indexOf('logButton: {'), screen.indexOf('logButtonOff:'));
  assert.match(style, /backgroundColor: ui\.blush/);
  assert.doesNotMatch(style, /ui\.ink|#000|black/);
  assert.match(screen, /logButtonText: \{[^}]*color: ui\.ink/);
});

test('FR-024 results: Take another photo is Food Log green and the back arrow returns to the Food Log start', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const screen = fs.readFileSync(path.join(__dirname, '../app/food-photo/index.js'), 'utf8');

  // Both "Take another photo" spots use the one green button, which keeps the startOver action.
  assert.equal((screen.match(/renderRetakeButton\(\)/g) || []).length, 3); // definition + 2 uses
  assert.doesNotMatch(screen, /<PillButton title="Take another photo"/);
  const retake = screen.slice(screen.indexOf('function renderRetakeButton'), screen.indexOf('// Step 3: edit one food'));
  assert.match(retake, /onPress=\{startOver\}/);
  assert.match(retake, /styles\.retakeButton/);
  assert.match(retake, />Take another photo</);
  // Same pastel green as the Food Log's own cards (ui.sage), with readable ink text.
  const style = screen.slice(screen.indexOf('retakeButton: {'), screen.indexOf('logButtonOff:'));
  assert.match(style, /backgroundColor: ui\.sage\b/);
  assert.doesNotMatch(style, /ui\.ink|#000|black/);
  assert.match(screen, /mealCard: \{[^}]*backgroundColor: ui\.sage\b/);

  // Back from the results goes to the Food Log start view, not Home; elsewhere it keeps the usual back.
  assert.match(screen, /const backFromScreen = \(\) => \(showEstimate \? startOver\(\) : back\(\)\);/);
  assert.match(screen, /onBack=\{backFromScreen\} topTitle=\{headerTitle\}/);
  const startOver = screen.slice(screen.indexOf('const startOver'), screen.indexOf('const cancelEdit'));
  assert.doesNotMatch(startOver, /await|confirmFoodPhotoAnalysis|analyzeFoodPhoto|ImagePicker|router\./);
});
