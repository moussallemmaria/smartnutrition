const test = require('node:test');
const assert = require('node:assert/strict');
const {
  goalLabel,
  formatToday,
  buildTargets,
  pickNextStep,
  buildProgressSnapshot,
} = require('./homeToday');

const blockers = (...codes) => ({ canGeneratePlan: codes.length === 0, planBlockers: codes.map((code) => ({ code, message: '' })) });

test('no profile always asks to set one up', () => {
  assert.equal(pickNextStep({ hasProfile: false, readiness: null }).key, 'setupProfile');
  assert.equal(pickNextStep({ hasProfile: false, readiness: blockers() }).key, 'setupProfile');
});

test('next step follows blocker priority', () => {
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers('ProfileIncomplete', 'NoAssessment') }).key, 'completeProfile');
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers('NoAssessment', 'DietitianReviewRequired') }).key, 'getAssessment');
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers('AssessmentOutdated', 'DietitianReviewRequired') }).key, 'recalculate');
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers('DietitianReviewRequired') }).key, 'dietitianReview');
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers() }).key, 'readyForPlan');
});

test('steps without a destination have no action, and unknown readiness shows nothing', () => {
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers('DietitianReviewRequired') }).href, null);
  assert.equal(pickNextStep({ hasProfile: true, readiness: null }), null);
});

test('ready users are sent to create a plan until one exists', () => {
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers() }).href, '/plan');
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers(), hasPlan: true }), null);
  // An outdated assessment still asks for a recalculation even with a plan.
  assert.equal(pickNextStep({ hasProfile: true, readiness: blockers('AssessmentOutdated'), hasPlan: true }).key, 'recalculate');
});

test('targets come from the assessment and skip missing values', () => {
  assert.equal(buildTargets(null), null);
  const tiles = buildTargets({ calorieTarget: 1850, proteinTargetG: 120.5, carbTargetG: null, fatTargetG: 60, waterTargetMl: 2275 });
  assert.deepEqual(tiles.map((tile) => tile.key), ['calories', 'protein', 'fat', 'water']);
  assert.equal(tiles[0].value, 1850);
  assert.deepEqual([tiles[3].value, tiles[3].unit], [2.3, 'L']);
});

test('progress snapshot prefers the newest progress weight', () => {
  const fromProfile = buildProgressSnapshot({ profile: { weightKg: 65, goal: 'LoseWeight' }, latestProgress: null });
  assert.deepEqual(fromProfile, { weightKg: 65, weightSource: 'profile', recordedOn: null, goal: 'Lose weight' });

  const fromProgress = buildProgressSnapshot({
    profile: { weightKg: 65, goal: 'GainWeight' },
    latestProgress: { recordedOn: '2026-11-10', weightKg: 64.2 },
  });
  assert.equal(fromProgress.weightKg, 64.2);
  assert.equal(fromProgress.weightSource, 'progress');
  assert.equal(fromProgress.recordedOn, '2026-11-10');

  assert.equal(buildProgressSnapshot({}).weightSource, null);
});

test('labels and date formatting', () => {
  assert.equal(goalLabel('ImproveBodyComposition'), 'Improve body composition');
  assert.equal(goalLabel('Unknown'), null);
  assert.equal(formatToday(new Date('invalid')), '');
  assert.ok(formatToday(new Date(2026, 10, 14)).length > 0);
});
