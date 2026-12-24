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

// ---- Modern Today dashboard -----------------------------------------------------------
const { buildTodaySummary, describeTodayMeal, MENU_SECTIONS } = require('./homeToday');

const option = (mealId, name, calories, proteinG = 0, carbsG = 0, fatG = 0) => ({ mealId, name, calories, proteinG, carbsG, fatG });
const assessment = { calorieTarget: 1850, proteinTargetG: 120, carbTargetG: 200, fatTargetG: 60 };

test('today summary counts only completed meals as eaten', () => {
  const day = {
    slots: [
      { slotId: 1, slotType: 'Breakfast', status: 'Completed', selectedMealId: 'a', options: [option('a', 'Oats', 420, 20, 60, 10)] },
      { slotId: 2, slotType: 'Lunch', status: 'Pending', selectedMealId: 'b', options: [option('b', 'Salad', 600, 30, 40, 20)] },
    ],
    water: { consumedMl: 750, targetMl: 2000, completedCount: 3, totalCount: 8 },
  };
  const summary = buildTodaySummary(day, assessment);
  assert.equal(summary.hasTargets, true);
  assert.deepEqual(summary.calories, { target: 1850, eaten: 420, remaining: 1430, percent: 23 });
  assert.deepEqual(summary.macros.map((m) => [m.key, m.eaten, m.target]), [['carbs', 60, 200], ['protein', 20, 120], ['fat', 10, 60]]);
  assert.deepEqual(summary.water, { consumedL: 0.75, targetL: 2, filled: 3, total: 8 });
});

test('remaining never goes below zero and percent caps at 100', () => {
  const day = { slots: [{ slotType: 'Dinner', status: 'Completed', selectedMealId: 'x', options: [option('x', 'Feast', 2500)] }] };
  const summary = buildTodaySummary(day, assessment);
  assert.equal(summary.calories.remaining, 0);
  assert.equal(summary.calories.percent, 100);
});

test('meal subtitles follow the slot state', () => {
  assert.equal(describeTodayMeal({ slotType: 'Lunch', status: 'Skipped' }).state, 'skipped');
  assert.equal(describeTodayMeal({ slotType: 'Lunch', status: 'Pending', preparationMode: 'Restaurant' }).subtitle, 'Ordering out');
  const chosen = describeTodayMeal({ slotType: 'Dinner', status: 'Pending', selectedMealId: 'm', options: [option('m', 'Soup', 310.4)] });
  assert.equal(chosen.state, 'chosen');
  assert.equal(chosen.subtitle, 'Soup · 310 kcal');
  assert.equal(describeTodayMeal({ slotType: 'Snack', options: [option('a', 'A', 1)] }).subtitle, '1 option to choose from');
  assert.equal(describeTodayMeal({ slotType: 'Snack', options: [] }).subtitle, 'No options yet');
  assert.equal(describeTodayMeal({ slotType: 'Breakfast', status: 'Completed' }).subtitle, 'Done');
});

test('no plan day or assessment gives a safe empty summary; free days are flagged', () => {
  const empty = buildTodaySummary(null, null);
  assert.equal(empty.hasTargets, false);
  assert.deepEqual(empty.meals, []);
  assert.equal(empty.water, null);
  assert.equal(empty.calories.percent, 0);
  assert.equal(buildTodaySummary({ isFlexibleDay: true, slots: [] }, assessment).isFreeDay, true);
});

test('side menu links are unique, point at app screens, and keep every old shortcut', () => {
  const links = MENU_SECTIONS.flatMap((section) => section.links);
  assert.equal(new Set(links.map((link) => link.key)).size, links.length);
  for (const link of links) assert.match(link.href, /^\/[a-z-]+(\/[a-z-]+)?(\?[a-z]+=[a-z-]+)?$/);
  for (const href of [
    '/assistant',
    '/food-photo',
    '/grocery',
    '/restaurants',
    '/budget',
    '/favorites',
    '/progress',
    '/weekly-report',
    '/dietitians',
    '/appointments',
  ]) {
    assert.ok(links.some((link) => link.href === href), href);
  }
  // Dietitian-only screens stay out of the Regular User menu (2026-12-23).
  for (const href of ['/clients', '/availability']) {
    assert.equal(links.some((link) => link.href === href), false, href);
  }
});

// FR-054 (changed 2026-12-08): Home reminds instead of redirecting.
const { describeRenewReminder } = require('./homeToday');

test('no renew reminder while the plan is current', () => {
  assert.equal(describeRenewReminder(null), null);
  assert.equal(describeRenewReminder({ mainAppLocked: false, reviewRequired: false }), null);
});

test('renew reminder after the planning period ends', () => {
  const reminder = describeRenewReminder({ mainAppLocked: true, reviewRequired: true, previousPlanEndDate: '2026-12-07' });
  assert.equal(reminder.title, 'Time to renew your meal plan');
  assert.equal(reminder.actionLabel, 'Renew');
  assert.equal(reminder.href, '/planning-review');
  assert.match(reminder.body, /^Your plan ended on Dec 7\. /);
  assert.match(describeRenewReminder({ reviewRequired: true }).body, /^Your planning period has ended\. /);
});

test('renew reminder asks to create the plan once the questionnaire is done', () => {
  const reminder = describeRenewReminder({ mainAppLocked: true, reviewRequired: true, questionnaireCompleted: true, canGenerate: true });
  assert.equal(reminder.actionLabel, 'Create');
  assert.equal(reminder.href, '/planning-review');
});

const { countMealsDone, describeWaterReminder, displayFirstName, nextWaterGlass, pickNextMeal } = require('./homeToday');

test('greeting capitalizes the first name only', () => {
  assert.equal(displayFirstName('maria moussallem'), 'Maria');
  assert.equal(displayFirstName('  maria  '), 'Maria');
  assert.equal(displayFirstName(''), null);
  assert.equal(displayFirstName(null), null);
});

test('water reminder: next planned glass, progress text, and goal reached', () => {
  const intakes = [
    { scheduledWaterId: 'w2', sortOrder: 2, status: 'Planned' },
    { scheduledWaterId: 'w1', sortOrder: 1, status: 'Completed' },
    { scheduledWaterId: 'w3', sortOrder: 3, status: 'Planned' },
  ];
  assert.equal(nextWaterGlass({ intakes }).scheduledWaterId, 'w2');
  const reminder = describeWaterReminder({ totalCount: 3, completedCount: 1, remainingMl: 1300, intakes });
  assert.equal(reminder.done, false);
  assert.equal(reminder.subtitle, '1 of 3 glasses · 1.3 L to go');
  assert.equal(reminder.next.scheduledWaterId, 'w2');
  const done = describeWaterReminder({ totalCount: 2, completedCount: 2, intakes: [] });
  assert.equal(done.done, true);
  assert.equal(done.title, 'Water goal reached');
  assert.equal(describeWaterReminder({ totalCount: 0 }), null);
  assert.equal(describeWaterReminder(null), null);
});

test('next meal skips done and skipped meals; done count', () => {
  const meals = [{ label: 'Breakfast', state: 'done' }, { label: 'Lunch', state: 'skipped' }, { label: 'Dinner', state: 'pending' }];
  assert.equal(pickNextMeal(meals).label, 'Dinner');
  assert.equal(pickNextMeal([{ state: 'done' }]), null);
  assert.equal(countMealsDone(meals), 1);
});

test('Home greeting follows the time of day', () => {
  const { greetingFor } = require('./homeToday');
  assert.equal(greetingFor(new Date(2026, 11, 9, 8, 0)), 'Good morning');
  assert.equal(greetingFor(new Date(2026, 11, 9, 13, 30)), 'Good afternoon');
  assert.equal(greetingFor(new Date(2026, 11, 9, 20, 15)), 'Good evening');
  assert.equal(greetingFor(new Date('not a date')), 'Good afternoon');
});

test('Home next meal carries the chosen dish with rounded macros', () => {
  const { buildTodaySummary, pickNextMeal } = require('./homeToday');
  const day = {
    slots: [
      {
        slotId: 'l',
        slotType: 'Lunch',
        status: 'Planned',
        selectedMealId: 'm',
        options: [{ mealId: 'm', name: 'Chicken fattoush', calories: 519.6, proteinG: 41.6, carbsG: 47.9, fatG: 13.7 }],
      },
      { slotId: 'd', slotType: 'Dinner', status: 'Planned', selectedMealId: null, options: [{ mealId: 'x', name: 'Soup' }] },
    ],
  };
  const meals = buildTodaySummary(day, null).meals;
  assert.deepEqual(pickNextMeal(meals).dish, { name: 'Chicken fattoush', calories: 520, proteinG: 42, carbsG: 48, fatG: 14 });
  assert.equal(meals[1].dish, null);
});
