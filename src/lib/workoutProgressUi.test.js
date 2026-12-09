const test = require('node:test');
const assert = require('node:assert/strict');
const { addDays, friendlyDate, weekDots } = require('./workoutUi');
const { chartBars, heroLine, summaryTiles } = require('./progressPageUi');

test('workouts UI: the week runs Monday to Sunday and counts this week only', () => {
  // 2026-12-09 is a Wednesday.
  const week = weekDots('2026-12-09', [
    { workoutDate: '2026-12-09' },
    { workoutDate: '2026-12-07' },
    { workoutDate: '2026-12-07' },
    { workoutDate: '2026-12-05' },
  ]);
  assert.deepEqual(week.days.map((d) => d.letter), ['M', 'T', 'W', 'T', 'F', 'S', 'S']);
  assert.deepEqual(week.days.map((d) => d.done), [true, false, true, false, false, false, false]);
  assert.equal(week.days[2].isToday, true);
  assert.equal(week.days[3].future, true);
  assert.equal(week.count, 3);
});

test('workouts UI: friendly dates', () => {
  assert.equal(addDays('2026-12-01', -1), '2026-11-30');
  assert.equal(friendlyDate('2026-12-09', '2026-12-09'), 'Today');
  assert.equal(friendlyDate('2026-12-08', '2026-12-09'), 'Yesterday');
  assert.equal(friendlyDate('2026-12-07', '2026-12-09'), 'Mon 7 Dec');
});

test('progress UI: weight bars use their own range, others start at zero', () => {
  const weight = chartBars({ points: [{ value: 53 }, { value: 52.5 }] }, { relative: true });
  assert.ok(weight[0].fraction > weight[1].fraction);
  assert.ok(weight[1].fraction > 0.3);
  const kcal = chartBars({ points: [{ value: 1000 }, { value: 2000 }] });
  assert.equal(kcal[0].fraction, 0.5);
  assert.equal(kcal[1].isLast, true);
  assert.deepEqual(chartBars({ points: [] }), []);
});

test('progress UI: tiles show dashes for missing values and real numbers otherwise', () => {
  const tiles = summaryTiles({
    basic: { latestWeightKg: 52.43, weightChangeKg: -0.6, mealAdherence: { completionRatePercent: 78.1, completedSlots: 25, skippedSlots: 2 }, latestAssessment: { calorieTarget: 1504 } },
    tracking: { nutrition: { averageCalories: 1420.4 }, water: { isEmpty: false, averageMl: 1600, waterTargetMl: 1820 } },
  });
  assert.deepEqual(tiles.map((t) => t.value), ['52.4', '78', '1,420', '1.6']);
  assert.equal(tiles[0].meta, '−0.6 kg');
  assert.equal(tiles[3].meta, 'target 1.8 L');
  const empty = summaryTiles({ basic: {}, tracking: { water: { isEmpty: true } } });
  assert.deepEqual(empty.map((t) => t.value), ['—', '—', '—', '—']);
  assert.equal(heroLine({ basic: {} }), 'Your numbers show up as you track');
  assert.equal(heroLine({ basic: { latestWeightKg: 52.4, mealAdherence: { completionRatePercent: 78 } } }), '52.4 kg · 78% of meals done');
});
