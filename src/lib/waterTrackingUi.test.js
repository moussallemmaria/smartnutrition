const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  pickDayWater,
  canCompleteWater,
  canUndoWater,
  waterPercent,
  waterProgressLabel,
  withDayWater,
  isWaterCompleted,
  personalizedWaterTargetLabel,
  resolveDayWaterTargetMl,
} = require('./waterTrackingUi');

test('FR-044 water progress maps completed glasses and remaining ml', () => {
  const water = pickDayWater({
    targetMl: 2000,
    consumedMl: 500,
    remainingMl: 1500,
    completedCount: 2,
    totalCount: 8,
    intakes: [
      { scheduledWaterId: 'a', sortOrder: 1, status: 'Completed', amountMl: 250 },
      { scheduledWaterId: 'b', sortOrder: 2, status: 'Completed', amountMl: 250 },
      { scheduledWaterId: 'c', sortOrder: 3, status: 'Planned', amountMl: 250 },
    ],
  });
  assert.equal(water.consumedMl, 500);
  assert.equal(water.remainingMl, 1500);
  assert.equal(waterPercent(water), 25);
  assert.match(waterProgressLabel(water), /2 of 8/);
  assert.equal(canCompleteWater(water.intakes[2], false), true);
  assert.equal(canUndoWater(water.intakes[0], false), true);
  assert.equal(isWaterCompleted(water.intakes[0]), true);
});

test('FR-044 withDayWater replaces only the matching day', () => {
  const plan = {
    days: [
      { planDayId: 'd1', water: { consumedMl: 0 } },
      { planDayId: 'd2', water: { consumedMl: 0 } },
    ],
  };
  const next = withDayWater(plan, 'd1', { consumedMl: 250, intakes: [] });
  assert.equal(next.days[0].water.consumedMl, 250);
  assert.equal(next.days[1].water.consumedMl, 0);
});

test('plan screen and API wire FR-044 water completion', () => {
  const screen = fs.readFileSync(path.join(__dirname, '../app/plan.js'), 'utf8');
  assert.match(screen, /setWaterIntakeStatus/);
  assert.match(screen, /waterProgressLabel|Mark glass/);
  const api = fs.readFileSync(path.join(__dirname, '../api/mealPlan.js'), 'utf8');
  assert.match(api, /\/water\//);
  assert.match(api, /setWaterIntakeStatus/);
  const ui = fs.readFileSync(path.join(__dirname, './mealPlanUi.js'), 'utf8');
  assert.match(ui, /pickDayWater/);
});

test('FR-045 personalized target label and day resolution use API values', () => {
  assert.equal(personalizedWaterTargetLabel(2775), 'Personalized daily target · 2775 ml');
  assert.equal(personalizedWaterTargetLabel(0), 'Personalized water target unavailable');
  assert.equal(
    resolveDayWaterTargetMl(
      { water: { targetMl: 2800 }, waterTargetMl: 2000 },
      { waterTargetMl: 1500 },
    ),
    2800,
  );
  assert.equal(
    resolveDayWaterTargetMl({ waterTargetMl: 2500 }, { waterTargetMl: 1500 }),
    2500,
  );
  assert.equal(resolveDayWaterTargetMl({}, { waterTargetMl: 2275 }), 2275);
  assert.equal(waterPercent({ targetMl: 2800, consumedMl: 700 }), 25);

  const screen = fs.readFileSync(path.join(__dirname, '../app/plan.js'), 'utf8');
  assert.match(screen, /personalizedWaterTargetLabel/);
  assert.match(screen, /resolveDayWaterTargetMl/);
  assert.doesNotMatch(screen, /targetMl:\s*2000/);
});
