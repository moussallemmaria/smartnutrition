// FR-012 Daily Schedule. Each planned day carries its breakfast, lunch, dinner, snack and drink
// slots, the day's water target, and calories and macros for display (shaped by pickPlan).
const test = require('node:test');
const assert = require('node:assert/strict');
const { pickPlan, dayTotals, slotLabel } = require('./mealPlanUi');
const { macroLine } = require('./planDayUi');

const option = (mealId, calories) => ({ mealId, rank: 1, name: mealId, calories, proteinG: 20, carbsG: 30, fatG: 10 });
const types = ['Breakfast', 'Lunch', 'Snack', 'Dinner', 'Drink'];
const raw = {
  planId: 'p1',
  startDate: '2026-11-14',
  endDate: '2026-11-15',
  status: 'Active',
  targets: { calorieTarget: 1850, proteinTargetG: 120, carbTargetG: 200, fatTargetG: 60, waterTargetMl: 2400 },
  days: ['2026-11-14', '2026-11-15'].map((date, d) => ({
    planDayId: `d${d}`,
    date,
    waterTargetMl: 2400 + d * 100,
    slots: types.map((slotType, i) => ({
      slotId: `s${d}${i}`,
      slotType,
      status: 'Planned',
      selectedMealId: `m${d}${i}`,
      options: [option(`m${d}${i}`, slotType === 'Drink' ? 0 : 400)],
    })),
  })),
};

test('every planned day shows its meals, snack, drink, water target and nutrition', () => {
  const plan = pickPlan(raw);
  assert.equal(plan.days.length, 2);
  plan.days.forEach((day, d) => {
    assert.deepEqual(day.slots.map((slot) => slot.slotType), types);
    assert.equal(day.waterTargetMl, 2400 + d * 100);
    for (const slot of day.slots) {
      assert.ok(slotLabel(slot.slotType));
      assert.equal(slot.options[0].proteinG, 20);
      assert.ok(typeof macroLine(slot.options[0]) === 'string' && macroLine(slot.options[0]).length > 0);
    }
    const totals = dayTotals(day);
    assert.equal(totals.calories, 1600);
  });
  assert.equal(plan.targets.calorieTarget, 1850);
  assert.equal(plan.targets.waterTargetMl, 2400);
});
