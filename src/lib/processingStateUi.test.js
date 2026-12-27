// NFR-003. A visible processing state with words during every AI and planning operation.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { analyzingText } = require('./bodyAssessmentAiUi.js');
const { NUTRITION_ASSESSMENT_STATES, resolveNutritionAssessmentState } = require('./nutritionAssessmentUi.js');

const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8').replace(/\r\n/g, '\n');

// The processing flag is on before the request starts and off when it returns.
function assertFlagAroundRequest(source, on, request, off) {
  const requestAt = source.indexOf(request);
  assert.ok(requestAt > 0, `${request} not found`);
  const onAt = source.lastIndexOf(on, requestAt);
  assert.ok(onAt > 0, `${on} must run before ${request}`);
  assert.ok(source.indexOf(off, requestAt) > requestAt, `${off} must run after ${request}`);
}

test('the shared processing state shows a spinner with words and tells screen readers', () => {
  const source = read('components/ProcessingState.js');
  assert.match(source, /<ActivityIndicator/);
  assert.match(source, /<Text style=\{styles\.title\}>\{title\}<\/Text>/);
  assert.match(source, /accessibilityRole="progressbar"/);
  assert.match(source, /accessibilityLiveRegion="polite"/);
  assert.match(source, /Platform\.OS === 'ios'\) AccessibilityInfo\.announceForAccessibility\(title\)/);
});

test('AI body assessment: words replace the button while the analysis runs', () => {
  const source = read('app/assessment/index.js');
  assertFlagAroundRequest(source, 'setBusy(true);', 'const result = await analyzeBodyAssessment(', 'setBusy(false);');
  assert.match(source, /const analyzing = busy && !busyView && !privacyOpen && !consentOpen;/);
  assert.match(source, /analyzing \? \(\s*<ProcessingState title=\{analyzingText\(provider\)\} \/>/);
  assert.equal(analyzingText({ external: true }), 'Analyzing your photos…');
  // The simulated demonstration never claims that a real AI is looking at the photos.
  assert.equal(analyzingText({ external: false }), 'Running the simulated demonstration…');
});

test('food photo analysis: the photo, a spinner and words', () => {
  const source = read('app/food-photo/index.js');
  assertFlagAroundRequest(source, 'setBusy(true);', 'const result = await analyzeFoodPhoto(', 'setBusy(false);');
  assert.match(source, /\{busy \? \([\s\S]{0,400}<ActivityIndicator[\s\S]{0,120}Analyzing your meal…/);
});

test('nutrition assessment: first calculation and recalculation both show words', () => {
  const S = NUTRITION_ASSESSMENT_STATES;
  // An older result or error never hides the processing state.
  const old = { readiness: { isReady: true }, assessment: { id: 1 }, errorTitle: 'Old error' };
  assert.equal(resolveNutritionAssessmentState({ ...old, calculating: true }), S.CALCULATING);
  assert.equal(resolveNutritionAssessmentState({ ...old, recalculating: true }), S.RECALCULATING);

  const source = read('app/nutrition-assessment/index.js');
  assertFlagAroundRequest(source, 'setCalculating(true);', 'const result = await calculateNutritionAssessment(', 'setCalculating(false);');
  assertFlagAroundRequest(source, 'setRecalculating(true);', 'const result = await calculateNutritionAssessment(', 'setRecalculating(false);');
  assert.match(source, /STATES\.CALCULATING\s*\|\| state === NUTRITION_ASSESSMENT_STATES\.RECALCULATING\) \? \([\s\S]{0,120}<ActivityIndicator/);
  assert.match(source, /Recalculating from your latest profile…/);
  assert.match(source, /Calculating your nutrition assessment…/);
});

test('meal plan creation: words replace the button while the plan is made', () => {
  const source = read('app/plan.js');
  assertFlagAroundRequest(source, 'setBusy(true);', 'const result = await generateMealPlan(', 'setBusy(false);');
  assert.match(source, /\{busy \? \(\s*<ProcessingState title="Creating your meal plan…"/);
});

test('next adaptive plan: a full screen says the plan is being built', () => {
  const source = read('app/planning-review/index.js');
  assertFlagAroundRequest(source, "status: 'building' }));", 'let result = await generateNextAdaptivePlan(', 'setBusy(false);');
  assert.match(source, /state\.status === 'building'\) \{[\s\S]{0,120}<PlanBuildingView \/>/);
  // The moving bar takes the place of the spinner.
  assert.match(read('components/PlanBuildingView.js'), /accessibilityLiveRegion="polite"[\s\S]*Building your plan…<\/Text>[\s\S]*<Animated\.View style=\{\[styles\.sweep/);
});

test('AI assistant: "Thinking…" while the answer is prepared', () => {
  const source = read('app/assistant/index.js');
  assertFlagAroundRequest(source, 'setBusy(true);', 'result = await askAssistant(', 'setBusy(false);');
  assert.match(source, /busy \? \([\s\S]{0,500}<ActivityIndicator[\s\S]{0,120}Thinking…/);
});
