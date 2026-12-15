const test = require('node:test');
const assert = require('node:assert/strict');
const { periodLabel, periods, weekComparison } = require('./weekCompareUi');

test('compare: two back-to-back periods ending today', () => {
  const range = periods('2026-12-15', 7);
  assert.deepEqual(range, {
    previous: { start: '2026-12-02', end: '2026-12-08' },
    current: { start: '2026-12-09', end: '2026-12-15' },
  });
  assert.equal(periodLabel(range.current), 'Dec 9 – 15');
  assert.equal(periodLabel({ start: '2026-11-29', end: '2026-12-05' }), 'Nov 29 – Dec 5');
});

const analytics = {
  windowEnd: '2026-12-15',
  goalLabel: 'Lose weight',
  tracking: {
    weightHistory: [
      { recordedOn: '2026-12-03', weightKg: 53.1 },
      { recordedOn: '2026-12-07', weightKg: 52.8 },
      { recordedOn: '2026-12-14', weightKg: 52.4 },
    ],
    waterByDay: [
      { date: '2026-12-03', consumedMl: 1400 },
      { date: '2026-12-04', consumedMl: 0 },
      { date: '2026-12-10', consumedMl: 1600 },
    ],
    nutritionByDay: [
      { date: '2026-12-05', calories: 1600 },
      { date: '2026-12-12', calories: 1400 },
    ],
    mealAdherenceByDay: [
      { planDate: '2026-12-05', completedSlots: 2, skippedSlots: 1, plannedSlots: 1 },
      { planDate: '2026-12-12', completedSlots: 3, skippedSlots: 0, plannedSlots: 1 },
    ],
  },
};

test('compare: each row uses recorded values from its own period', () => {
  const { title, rows } = weekComparison(analytics, 7);
  assert.equal(title, 'Dec 9 – 15 vs Dec 2 – 8');
  const byKey = Object.fromEntries(rows.map((row) => [row.key, row]));
  assert.equal(byKey.weight.before, '52.8');
  assert.equal(byKey.weight.after, '52.4');
  assert.equal(byKey.weight.change, '−0.4 kg');
  assert.equal(byKey.weight.good, true); // losing weight is the goal
  assert.equal(byKey.water.before, '1.4'); // the 0 ml day is not counted
  assert.equal(byKey.water.change, '+0.2 L');
  assert.equal(byKey.calories.change, '−200 kcal');
  assert.equal(byKey.calories.good, null); // neutral
  assert.equal(byKey.meals.before, '50');
  assert.equal(byKey.meals.after, '75');
  assert.equal(byKey.meals.change, '+25%');
  assert.equal(byKey.meals.good, true);
});

test('compare: missing data shows a dash and no change', () => {
  const { rows } = weekComparison({ windowEnd: '2026-12-15', tracking: {} }, 7);
  for (const row of rows) {
    assert.equal(row.before, '—');
    assert.equal(row.after, '—');
    assert.equal(row.change, null);
  }
});
