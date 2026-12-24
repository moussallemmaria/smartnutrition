const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickPlan,
  withSlot,
  selectedOption,
  dayTotals,
  isoDate,
  todayIndex,
  formatDayChip,
  slotLabel,
  slotIcon,
  describePlanProblem,
} = require('./mealPlanUi');

const raw = {
  planId: 'p1',
  startDate: '2026-11-14',
  endDate: '2026-11-16',
  status: 'Active',
  targets: { calorieTarget: 1639, proteinTargetG: 122.9, carbTargetG: 163.9, fatTargetG: 54.6, waterTargetMl: 2275 },
  days: ['2026-11-14', '2026-11-15', '2026-11-16'].map((date, index) => ({
    planDayId: `d${index}`,
    date,
    waterTargetMl: 2275,
    slots: [
      {
        slotId: `s${index}a`,
        slotType: 'Breakfast',
        status: 'Planned',
        selectedMealId: index === 0 ? 'm1' : null,
        options: [
          { mealId: 'm1', rank: 1, name: 'Foul', calories: 400, proteinG: 20, carbsG: 50, fatG: 10, cuisines: ['Lebanese'] },
          { mealId: 'm2', rank: 2, name: 'Oats', calories: '350', proteinG: 15, carbsG: 55, fatG: 8 },
        ],
      },
      { slotId: `s${index}b`, slotType: 'Drink', selectedMealId: null, options: [] },
    ],
  })),
};

test('plan is shaped with numeric values and defaults', () => {
  const plan = pickPlan(raw);
  assert.equal(plan.days.length, 3);
  assert.equal(plan.targets.calorieTarget, 1639);
  assert.equal(plan.days[0].slots[0].options[1].calories, 350);
  assert.deepEqual(plan.days[0].slots[0].options[1].cuisines, []);
  assert.equal(plan.days[0].slots[0].options[0].isFavorite, false);
  assert.equal(pickPlan(null), null);
});

test('FR-031 pickOption reflects isFavorite from the server', () => {
  const plan = pickPlan({
    ...raw,
    days: [
      {
        ...raw.days[0],
        slots: [
          {
            ...raw.days[0].slots[0],
            options: [{ mealId: 'm1', rank: 1, name: 'Foul', calories: 400, isFavorite: true, cuisines: [] }],
          },
        ],
      },
    ],
  });
  assert.equal(plan.days[0].slots[0].options[0].isFavorite, true);
});

test('FR-032 pickOption reflects hasRecipe from the server', () => {
  const plan = pickPlan({
    ...raw,
    days: [
      {
        ...raw.days[0],
        slots: [
          {
            ...raw.days[0].slots[0],
            options: [
              {
                mealId: 'm1',
                rank: 1,
                name: 'Labneh pita',
                calories: 320,
                hasRecipe: true,
                cuisines: [],
              },
            ],
          },
        ],
      },
    ],
  });
  assert.equal(plan.days[0].slots[0].options[0].hasRecipe, true);
});

test('totals count only chosen meals', () => {
  const plan = pickPlan(raw);
  assert.deepEqual(dayTotals(plan.days[0]), { calories: 400, proteinG: 20, carbsG: 50, fatG: 10, chosen: 1, slots: 2 });
  assert.equal(dayTotals(plan.days[1]).chosen, 0);
  assert.equal(selectedOption(plan.days[1].slots[0]), null);
});

test('a selection replaces only its own slot', () => {
  const plan = pickPlan(raw);
  const updated = withSlot(plan, { ...plan.days[1].slots[0], selectedMealId: 'm2' });
  assert.equal(updated.days[1].slots[0].selectedMealId, 'm2');
  assert.equal(updated.days[2].slots[0].selectedMealId, null);
  assert.equal(plan.days[1].slots[0].selectedMealId, null);
});

test('today selects its own day, otherwise the first day', () => {
  const plan = pickPlan(raw);
  assert.equal(todayIndex(plan, '2026-11-15'), 1);
  assert.equal(todayIndex(plan, '2026-12-01'), 0);
  assert.equal(todayIndex(null), -1);
  assert.equal(isoDate(new Date(2026, 0, 5)), '2026-01-05');
});

test('labels, icons, and day chips', () => {
  assert.equal(slotLabel('Snack'), 'Snack');
  assert.equal(slotIcon('Drink'), '🥤');
  assert.equal(slotIcon('Unknown'), '🍴');
  assert.equal(formatDayChip('2026-11-14').day, '14');
  assert.deepEqual(formatDayChip('bad'), { weekday: '', day: '' });
});

test('swap status and prompts follow the daily allowance', () => {
  const { pickSwapStatus, pickSelection, canSwap, describeSwapStatus, describeNewOptionsPrompt } = require('./mealPlanUi');
  const free = pickSwapStatus({ freeSwapAvailable: true, swapsToday: 0, hasUnlimitedSwaps: false });
  const used = pickSwapStatus({ freeSwapAvailable: false, swapsToday: 1, hasUnlimitedSwaps: false });
  const premium = pickSwapStatus({ freeSwapAvailable: false, swapsToday: 3, hasUnlimitedSwaps: true });

  assert.equal(canSwap(free), true);
  assert.equal(canSwap(used), false);
  assert.equal(canSwap(premium), true);
  assert.match(describeSwapStatus(free), /1 free/);
  assert.match(describeSwapStatus(used), /used/);
  assert.match(describeSwapStatus(premium), /Premium/);

  const prompt = describeNewOptionsPrompt(free, 'Breakfast');
  assert.equal(prompt.allowed, true);
  assert.match(prompt.title, /new breakfast options/);
  assert.match(prompt.body, /free meal change/);
  assert.match(describeNewOptionsPrompt(premium, 'Lunch').body, /unlimited/);
  const blocked = describeNewOptionsPrompt(used, 'Lunch');
  assert.equal(blocked.allowed, false);
  assert.match(blocked.body, /Premium/);
  assert.match(blocked.body, /Profile → Premium/);
  assert.doesNotMatch(blocked.body, /can't be bought/i);
  assert.match(blocked.body, /lunch/);

  const selection = pickSelection({ slot: { slotId: 's1', options: [] }, swapStatus: { freeSwapAvailable: false } });
  assert.equal(selection.slot.slotId, 's1');
  assert.equal(selection.swapStatus.freeSwapAvailable, false);
  assert.equal(pickPlan(raw).swapStatus.freeSwapAvailable, true);
});

test('other plan days need Premium and past days are recognised', () => {
  const { pickSwapStatus, dayRelation, describeNewOptionsPrompt } = require('./mealPlanUi');
  assert.equal(dayRelation('2026-11-13', '2026-11-14'), 'past');
  assert.equal(dayRelation('2026-11-14', '2026-11-14'), 'today');
  assert.equal(dayRelation('2026-11-15', '2026-11-14'), 'future');
  assert.equal(dayRelation('2026-11-15', null), 'today');

  const free = pickSwapStatus({ freeSwapAvailable: true, canEditOtherDays: false, today: '2026-11-14', planCode: 'Free' });
  const premium = pickSwapStatus({ freeSwapAvailable: false, hasUnlimitedSwaps: true, canEditOtherDays: true });
  assert.equal(free.today, '2026-11-14');
  assert.equal(pickSwapStatus(undefined).planCode, 'Free');

  const blocked = describeNewOptionsPrompt(free, 'Dinner', 'future');
  assert.equal(blocked.allowed, false);
  assert.match(blocked.body, /Premium/);
  assert.match(blocked.body, /dinner/);
  assert.match(blocked.body, /Profile → Premium/);
  assert.doesNotMatch(blocked.body, /can't be bought/i);
  assert.equal(describeNewOptionsPrompt(free, 'Dinner', 'today').allowed, true);
  assert.equal(describeNewOptionsPrompt(premium, 'Dinner', 'future').allowed, true);
});

test('422 problems separate blockers from unfilled meal types', () => {
  const blocked = describePlanProblem({ title: 'Not yet', planBlockers: [{ code: 'NoAssessment', message: 'Generate it.' }] });
  assert.equal(blocked.blocked, true);
  assert.deepEqual(blocked.errors, ['Generate it.']);

  const unfilled = describePlanProblem({ title: 'No meals', unfilledSlotTypes: ['Breakfast'] });
  assert.equal(unfilled.blocked, false);
  assert.deepEqual(unfilled.unfilledSlotTypes, ['Breakfast']);
});

// FR-034: cook at home or order out.
const fr034 = require('./mealPlanUi');

test('slot preparation mode defaults to Home and recognises Restaurant', () => {
  assert.equal(fr034.pickSlot({ slotId: 's' }).preparationMode, 'Home');
  assert.equal(fr034.pickSlot({ slotId: 's', preparationMode: 'Restaurant' }).preparationMode, 'Restaurant');
  assert.equal(fr034.pickSlot({ slotId: 's', preparationMode: 'Delivery' }).preparationMode, 'Home');
  assert.equal(fr034.isRestaurantSlot({ preparationMode: 'Restaurant' }), true);
  assert.equal(fr034.isRestaurantSlot({ preparationMode: 'Home' }), false);
  assert.deepEqual(fr034.PREPARATION_MODES.map((mode) => mode.value), ['Home', 'Restaurant']);
});

// FR-039: dietitian review pending.
test('dietitian banner appears only while a review is pending', () => {
  const pending = fr034.pickPlan({ planId: 'p', requiresDietitianConsultation: true, days: [] });
  assert.equal(pending.requiresDietitianConsultation, true);
  const notice = fr034.dietitianNotice(pending);
  assert.equal(notice.kind, 'warning');
  assert.match(notice.errors[0], /won't suggest new meals/);
  assert.equal(fr034.dietitianNotice(fr034.pickPlan({ planId: 'p', days: [] })), null);
  assert.equal(fr034.dietitianNotice(null), null);
});

// FR-056 review/modify and FR-057 free day.
test('free day flag is mapped from the plan', () => {
  const plan = fr034.pickPlan({ planId: 'p', days: [{ planDayId: 'd', date: '2026-12-06', isFlexibleDay: true, slots: [] }] });
  assert.equal(plan.days[0].isFlexibleDay, true);
  assert.equal(fr034.pickPlan({ planId: 'p', days: [{ planDayId: 'd' }] }).days[0].isFlexibleDay, false);
});

test('review card explains the modification rules for each kind of day', () => {
  const free = { freeSwapAvailable: true, hasUnlimitedSwaps: false, canEditOtherDays: false };
  const premium = { freeSwapAvailable: true, hasUnlimitedSwaps: true, canEditOtherDays: true };

  const past = fr034.describeDayModification({}, free, 'past');
  assert.match(past.title, /view only/);
  assert.equal(past.canToggleFreeDay, false);

  const today = fr034.describeDayModification({ isFlexibleDay: false }, free, 'today');
  assert.match(today.title, /today/);
  assert.ok(today.lines.some((line) => /1 free change left today/.test(line)));
  assert.equal(today.canToggleFreeDay, true);

  const otherDayFree = fr034.describeDayModification({ isFlexibleDay: false }, free, 'future');
  assert.ok(otherDayFree.lines.some((line) => /need Premium/.test(line)));
  assert.equal(otherDayFree.canToggleFreeDay, false);
  assert.equal(otherDayFree.freeDayLocked, true);

  const otherDayPremium = fr034.describeDayModification({ isFlexibleDay: false }, premium, 'future');
  assert.ok(otherDayPremium.lines.some((line) => /unlimited/.test(line)));
  assert.equal(otherDayPremium.canToggleFreeDay, true);

  const used = fr034.describeDayModification({}, { freeSwapAvailable: false }, 'today');
  assert.ok(used.lines.some((line) => /free change is used/.test(line)));

  const flexible = fr034.describeDayModification({ isFlexibleDay: true }, free, 'today');
  assert.ok(flexible.lines[0].includes('free day'));
});

// Empty plan shell (an Active plan row with no days): Home and Plan both show "no plan yet".
test('usablePlan treats a plan with no days as no plan', () => {
  const { usablePlan } = require('./mealPlanUi');
  const empty = { planId: 'p0', startDate: '2026-12-08', endDate: '2026-12-14', status: 'Active', days: [] };
  assert.equal(usablePlan(empty), null);
  assert.equal(usablePlan({ planId: 'p0' }), null);
  assert.equal(usablePlan(null), null);
  assert.equal(usablePlan(undefined), null);
  const real = pickPlan(raw);
  assert.equal(usablePlan(real), real);
});

test('Home and Plan use the same empty-plan rule, so Home never shows "Day 0 of 0"', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const root = path.join(__dirname, '..', '..');
  const home = fs.readFileSync(path.join(root, 'src/app/home.js'), 'utf8');
  const plan = fs.readFileSync(path.join(root, 'src/app/plan.js'), 'utf8');
  assert.match(home, /const currentPlan = planResult\.ok \? usablePlan\(planResult\.plan\) : null;/);
  assert.match(home, /plan: currentPlan,/);
  assert.match(home, /if \(currentPlan\) schedulePlanPeriodReminder\(currentPlan\);/);
  assert.doesNotMatch(home, /plan: planResult\.ok \? planResult\.plan : null/);
  assert.match(plan, /const plan = usablePlan\(planResult\.plan\);/);
  // With no usable plan, Home's next step offers plan creation instead of the plan card.
  assert.match(home, /hasPlan: Boolean\(plan\)/);
});

test('Home with an empty plan shell offers "Create my plan" instead of the plan card', () => {
  const { usablePlan } = require('./mealPlanUi');
  const { pickNextStep } = require('./homeToday');
  const plan = usablePlan({ planId: 'p0', status: 'Active', days: [] });
  const step = pickNextStep({ hasProfile: true, readiness: { canGeneratePlan: true, planBlockers: [] }, hasPlan: Boolean(plan) });
  assert.equal(plan, null);
  assert.equal(step.key, 'readyForPlan');
  assert.equal(step.actionLabel, 'Create my plan');
  assert.equal(step.href, '/plan');
});

// FR-083 (iPhone 2026-12-24): the second meal change of the day showed the server's outdated
// "Premium can't be bought in the app yet." The app now words the notice and offers the Premium screen.
test('FR-083: the used-free-change notice offers Premium without the outdated sentence', () => {
  const ui = require('./mealPlanUi');
  const notice = ui.describeMealChangeLimit('Drink');
  assert.equal(notice.kind, 'warning');
  assert.equal(notice.subscriptionRequired, true);
  assert.match(notice.title, /^You've used today's free meal change\. New options for your drink today need Premium\./);
  assert.match(notice.title, /You can get new options for free tomorrow\./);
  assert.doesNotMatch(notice.title, /can't be bought|cannot be bought/);
  assert.deepEqual(notice.premiumAction, { title: 'Get Premium', route: '/profile/subscription' });
  assert.equal(ui.MEAL_CHANGE_PREMIUM_ROUTE, '/profile/subscription');
  assert.match(ui.describeMealChangeLimit(undefined).title, /New options for your this meal today/);
});

test('FR-083: the plan screen keeps the change refused and links to the existing Premium screen', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const plan = fs.readFileSync(path.join(__dirname, '../app/plan.js'), 'utf8');
  const confirm = plan.slice(plan.indexOf('const confirmNewOptions'), plan.indexOf('const loadDishes'));
  // On 402 the notice is replaced, the free change is marked used, and nothing is applied.
  assert.match(confirm, /if \(!result\.ok\) \{\s*\/\/[^\n]*\n\s*setNotice\(result\.subscriptionRequired \? describeMealChangeLimit\(slot\.slotType\) : result\);/);
  assert.match(confirm, /freeSwapAvailable: false/);
  const failure = confirm.slice(confirm.indexOf('if (!result.ok)'), confirm.indexOf('setPendingBySlotId'));
  assert.match(failure, /return;\s*\}\s*$/);
  assert.doesNotMatch(failure, /applySlot/);
  // The link uses the existing route only; no checkout or subscription calls on this screen.
  assert.equal((plan.match(/router\.push\(notice\.premiumAction\.route\)/g) || []).length, 2);
  assert.match(plan, /router\.push\(MEAL_CHANGE_PREMIUM_ROUTE\)/);
  assert.doesNotMatch(plan, /startPremiumCheckout|confirmPremiumCheckout|api\/premiumSubscription/);
  // The blocked dialog offers Get Premium only when the change is not allowed.
  assert.match(plan, /\{prompt && !prompt\.allowed \? \(\s*<PillButton\s*title="Get Premium"/);
});

test('FR-083: Free daily meal-change rule is unchanged', () => {
  const ui = require('./mealPlanUi');
  const blocked = ui.describeNewOptionsPrompt({ freeSwapAvailable: false, hasUnlimitedSwaps: false }, 'Lunch');
  assert.equal(blocked.allowed, false);
  assert.equal(blocked.title, 'Free change already used');
  const allowed = ui.describeNewOptionsPrompt({ freeSwapAvailable: true, hasUnlimitedSwaps: false }, 'Lunch');
  assert.equal(allowed.allowed, true);
});
