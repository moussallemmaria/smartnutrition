const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  buildWeightChart,
  buildMeasurementCharts,
  buildStepChart,
  buildWorkoutChart,
  buildAdherenceChart,
  buildCalorieChart,
  buildMacroCharts,
  buildWaterChart,
  labelStepForCount,
  applyLabelDensity,
  barHeights,
  linePositions,
  buildProgressVisualizations,
  buildDateAxis,
  alignToDateAxis,
  slotBarHeights,
  slotCenterPercent,
} = require('./progressVisualization');

function isoMinusDays(iso, days) {
  const [y, m, d] = iso.split('-').map(Number);
  const date = new Date(Date.UTC(y, m - 1, d - days));
  return date.toISOString().slice(0, 10);
}

function recordedIndexes(slots) {
  return slots.map((slot, index) => (slot.point ? index : -1)).filter((index) => index >= 0);
}

const window = { start: '2026-11-28', end: '2026-12-04' };

test('FR-050 weight chart ignores profile-only data and handles empty/single/series', () => {
  assert.equal(buildWeightChart({ weightHistory: [] }, window.start, window.end).kind, 'empty');
  const single = buildWeightChart({
    weightHistory: [{ recordedOn: '2026-12-01', weightKg: 70 }],
  }, window.start, window.end);
  assert.equal(single.kind, 'single');
  assert.match(single.message, /More records are needed/i);
  const series = buildWeightChart({
    weightHistory: [
      { recordedOn: '2026-11-20', weightKg: 72 }, // outside window
      { recordedOn: '2026-11-30', weightKg: 71 },
      { recordedOn: '2026-12-02', weightKg: 70 },
    ],
  }, window.start, window.end);
  assert.equal(series.kind, 'series');
  assert.equal(series.points.length, 2);
  assert.equal(series.points[0].value, 71);
});

test('FR-050 measurements stay on separate named scales', () => {
  const charts = buildMeasurementCharts({
    measurements: [
      { recordedOn: '2026-12-01', measurementName: 'Waist', valueCm: 80 },
      { recordedOn: '2026-12-03', measurementName: 'Waist', valueCm: 78 },
      { recordedOn: '2026-12-01', measurementName: 'Hip', valueCm: 95 },
    ],
  }, window.start, window.end);
  assert.equal(charts.length, 2);
  assert.equal(charts[0].measurementName, 'Hip');
  assert.equal(charts[0].kind, 'single');
  assert.equal(charts[1].measurementName, 'Waist');
  assert.equal(charts[1].kind, 'series');
});

test('FR-050 steps and workouts stay separate and do not invent zeros', () => {
  const tracking = {
    activity: {
      recentSteps: [
        { activityDate: '2026-12-01', activityType: 'Steps', source: 'Phone', steps: 600 },
        { activityDate: '2026-12-01', activityType: 'Steps', source: 'Phone', steps: 36 },
      ],
      recentWorkouts: [
        { activityDate: '2026-12-01', activityType: 'Cardio', source: 'Manual' },
        { activityDate: '2026-12-01', activityType: 'Legs', source: 'Manual' },
        { activityDate: '2026-12-02', activityType: 'FullBody', source: 'Manual' },
      ],
    },
  };
  const steps = buildStepChart(tracking);
  assert.equal(steps.kind, 'single');
  assert.equal(steps.points[0].value, 636);
  const workouts = buildWorkoutChart(tracking);
  assert.equal(workouts.kind, 'series');
  assert.equal(workouts.points.find((item) => item.date === '2026-12-01').value, 2);
  assert.equal(buildStepChart({ activity: { recentSteps: [] } }).kind, 'empty');
});

test('FR-050 adherence calories macros and water charts', () => {
  const tracking = {
    mealAdherenceByDay: [
      { planDate: '2026-12-01', completedSlots: 2, skippedSlots: 1, plannedSlots: 1 },
      { planDate: '2026-12-02', completedSlots: 3, skippedSlots: 0, plannedSlots: 0 },
    ],
    nutritionByDay: [
      { date: '2026-12-01', foodLogCount: 1, calories: 355, proteinG: 20, carbsG: 40, fatG: 10 },
      { date: '2026-12-02', foodLogCount: 1, calories: null, proteinG: null, carbsG: null, fatG: null },
    ],
    waterByDay: [
      { date: '2026-12-01', consumedMl: 500, targetMl: 2000, remainingMl: 1500 },
      { date: '2026-12-02', consumedMl: 0, targetMl: 1750, remainingMl: 1750 },
    ],
  };
  assert.equal(buildAdherenceChart(tracking).kind, 'series');
  const calories = buildCalorieChart(tracking);
  assert.equal(calories.kind, 'single');
  assert.equal(calories.points[0].value, 355);
  const macros = buildMacroCharts(tracking);
  assert.equal(macros.find((item) => item.macroKey === 'proteinG').points[0].value, 20);
  const water = buildWaterChart(tracking);
  assert.equal(water.kind, 'single');
  assert.equal(water.points[0].value, 500);
  assert.equal(water.points[0].target, 2000);
  assert.equal(buildWaterChart({ waterByDay: [] }).kind, 'empty');
});

test('FR-050 bar/line helpers and aggregate builder', () => {
  const bars = barHeights([{ key: 'a', value: 10 }, { key: 'b', value: 20 }]);
  assert.equal(bars[1].heightPercent, 100);
  assert.ok(bars[0].heightPercent < 100);
  const line = linePositions([
    { key: 'a', value: 70 },
    { key: 'b', value: 72 },
  ]);
  assert.equal(line[0].xPercent, 0);
  assert.equal(line[1].xPercent, 100);
  assert.equal(typeof line[0].showLabel, 'boolean');
  const viz = buildProgressVisualizations({
    windowStart: window.start,
    windowEnd: window.end,
    windowDays: 7,
    tracking: {
      weightHistory: [
        { recordedOn: '2026-11-30', weightKg: 71 },
        { recordedOn: '2026-12-02', weightKg: 70 },
      ],
      measurements: [],
      activity: { recentSteps: [], recentWorkouts: [] },
      mealAdherenceByDay: [],
      nutritionByDay: [],
      waterByDay: [],
    },
  });
  assert.equal(viz.weight.kind, 'series');
  assert.equal(viz.steps.kind, 'empty');
});

test('FR-050 label density scales for 7/30/90-day views without dropping points', () => {
  assert.equal(labelStepForCount(7), 1);
  assert.equal(labelStepForCount(30), 5);
  assert.equal(labelStepForCount(90), 15);
  const points = Array.from({ length: 30 }, (_, idx) => ({
    key: String(idx),
    label: String(idx),
    value: idx + 1,
  }));
  const dense = applyLabelDensity(points);
  assert.equal(dense.length, 30);
  const shown = dense.filter((item) => item.showLabel).length;
  assert.ok(shown < 30);
  assert.equal(dense[0].showLabel, true);
  assert.equal(dense[29].showLabel, true);
});

test('FR-050 progress screen wires visualization components without chart native deps', () => {
  // 2026-12-15: the progress sections and charts moved to their own page (progress/details.js).
  const screen = ['index.js', 'details.js']
    .map((file) => fs.readFileSync(path.join(__dirname, '../app/progress', file), 'utf8'))
    .join('\n');
  assert.match(screen, /buildProgressVisualizations/);
  assert.match(screen, /WeightTrendChart/);
  assert.match(screen, /AdherenceStackChart/);
  assert.match(screen, /WaterHistoryChart/);
  assert.match(screen, /Visualizations/);
  assert.doesNotMatch(screen, /react-native-chart-kit|victory-native|gifted-charts/);
  const pkg = JSON.parse(fs.readFileSync(path.join(__dirname, '../../package.json'), 'utf8'));
  assert.equal(pkg.dependencies['react-native-chart-kit'], undefined);
  assert.equal(pkg.dependencies['victory-native'], undefined);
  const charts = fs.readFileSync(path.join(__dirname, '../components/ProgressCharts.js'), 'utf8');
  assert.match(charts, /TickLabels/);
  assert.match(charts, /overflow: 'hidden'/);
  // Every daily chart renders from the shared date-axis slots, not from recorded points by index.
  assert.match(charts, /function DaySlots/);
  assert.match(charts, /slotBarHeights\(state\.slots\)/);
  assert.equal((charts.match(/<DaySlots/g) || []).length, 3);
  assert.doesNotMatch(charts, /barHeights\(state\.points\)/);
  assert.match(charts, /linePositions\(state\.points, \{ axis:/);
});

test('FR-050 date axis covers every calendar day of the window', () => {
  const axis = buildDateAxis('2026-12-04', '2026-12-10');
  assert.deepEqual(axis, [
    '2026-12-04', '2026-12-05', '2026-12-06', '2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10',
  ]);
  // Month, leap-day and Beirut DST boundaries stay contiguous.
  assert.deepEqual(buildDateAxis('2026-11-29', '2026-12-02'), ['2026-11-29', '2026-11-30', '2026-12-01', '2026-12-02']);
  assert.deepEqual(buildDateAxis('2028-02-27', '2028-03-01'), ['2028-02-27', '2028-02-28', '2028-02-29', '2028-03-01']);
  assert.deepEqual(buildDateAxis('2026-10-24', '2026-10-27'), ['2026-10-24', '2026-10-25', '2026-10-26', '2026-10-27']);
  assert.deepEqual(buildDateAxis('2026-03-27', '2026-03-30'), ['2026-03-27', '2026-03-28', '2026-03-29', '2026-03-30']);
  // A record outside the window widens the axis rather than being dropped.
  assert.deepEqual(buildDateAxis('2026-12-08', '2026-12-10', ['2026-12-06']), [
    '2026-12-06', '2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10',
  ]);
  // No window: fall back to the recorded range.
  assert.equal(buildDateAxis(null, null, ['2026-12-01', '2026-12-04']).length, 4);
  assert.deepEqual(buildDateAxis(null, null, []), []);
  assert.deepEqual(buildDateAxis('2026-12-10', '2026-12-04'), []);
  assert.deepEqual(buildDateAxis('bad', 'input'), []);
});

test('FR-050 date axis does not depend on the device time zone', () => {
  const original = process.env.TZ;
  try {
    const results = ['Asia/Beirut', 'America/Los_Angeles', 'Pacific/Kiritimati', 'UTC'].map((tz) => {
      process.env.TZ = tz;
      return buildDateAxis('2026-10-23', '2026-10-27');
    });
    for (const axis of results) {
      assert.deepEqual(axis, ['2026-10-23', '2026-10-24', '2026-10-25', '2026-10-26', '2026-10-27']);
    }
  } finally {
    if (original === undefined) delete process.env.TZ;
    else process.env.TZ = original;
  }
});

test('FR-050 records separated by missing days keep their chronological positions (Dec 4 and Dec 10)', () => {
  const steps = buildStepChart({
    activity: {
      recentSteps: [
        { activityDate: '2026-12-10', steps: 25 },
        { activityDate: '2026-12-04', steps: 400 },
      ],
    },
  }, '2026-12-04', '2026-12-10');
  assert.equal(steps.kind, 'series');
  assert.equal(steps.slots.length, 7);
  assert.deepEqual(recordedIndexes(steps.slots), [0, 6]);
  for (const slot of steps.slots.slice(1, 6)) {
    assert.equal(slot.point, null, `${slot.date} must stay an empty gap`);
    assert.deepEqual(slot.points, []);
  }
  // Recorded values are unchanged; no zero records are invented.
  assert.equal(steps.points.length, 2);
  assert.equal(steps.slots[0].point.value, 400);
  assert.equal(steps.slots[6].point.value, 25);

  const bars = slotBarHeights(steps.slots);
  assert.equal(bars.length, 7);
  assert.equal(bars[0].heightPercent, 100);
  assert.ok(bars[6].heightPercent > 0 && bars[6].heightPercent < 100);
  assert.deepEqual(bars.slice(1, 6).map((slot) => slot.heightPercent), [null, null, null, null, null]);

  const workouts = buildWorkoutChart({
    activity: {
      recentWorkouts: [
        { activityDate: '2026-12-04', activityType: 'Cardio' },
        { activityDate: '2026-12-04', activityType: 'Legs' },
        { activityDate: '2026-12-10', activityType: 'FullBody' },
      ],
    },
  }, '2026-12-04', '2026-12-10');
  assert.deepEqual(recordedIndexes(workouts.slots), [0, 6]);
  assert.equal(workouts.slots[0].point.value, 2, 'multiple same-day workouts stay counted');
  assert.equal(workouts.slots[0].point.detail, '2 workouts');
});

for (const days of [7, 30, 90]) {
  test(`FR-050 ${days}-day window keeps one slot per day and places records by date`, () => {
    const end = '2026-12-10';
    const start = isoMinusDays(end, days - 1);
    const middle = isoMinusDays(end, Math.floor(days / 2));
    const tracking = {
      activity: {
        recentSteps: [
          { activityDate: start, steps: 100 },
          { activityDate: middle, steps: 200 },
          { activityDate: end, steps: 300 },
        ],
        recentWorkouts: [],
      },
    };
    const steps = buildStepChart(tracking, start, end);
    assert.equal(steps.slots.length, days);
    assert.equal(steps.axisStart, start);
    assert.equal(steps.axisEnd, end);
    assert.deepEqual(recordedIndexes(steps.slots), [0, days - 1 - Math.floor(days / 2), days - 1]);
    assert.equal(steps.slots.filter((slot) => slot.point).length, 3);
    // Labels: first and last always shown, thinned in between, no day dropped.
    assert.equal(steps.slots[0].showLabel, true);
    assert.equal(steps.slots[days - 1].showLabel, true);
    const shown = steps.slots.filter((slot) => slot.showLabel).length;
    if (days > 7) assert.ok(shown < days);
    else assert.equal(shown, days);
  });
}

test('FR-050 a label crowding the right-pinned last label is hidden', () => {
  const axis = buildDateAxis(isoMinusDays('2026-12-10', 29), '2026-12-10');
  const slots = alignToDateAxis([], axis);
  assert.equal(slots.length, 30);
  assert.equal(slots[25].showLabel, false);
  assert.equal(slots[20].showLabel, true);
  assert.equal(slots[29].showLabel, true);
});

test('FR-050 multi-series charts share one chronological date axis', () => {
  const viz = buildProgressVisualizations({
    windowStart: '2026-12-04',
    windowEnd: '2026-12-10',
    windowDays: 7,
    tracking: {
      weightHistory: [],
      measurements: [],
      activity: { recentSteps: [{ activityDate: '2026-12-10', steps: 25 }], recentWorkouts: [] },
      mealAdherenceByDay: [
        { planDate: '2026-12-04', completedSlots: 2, skippedSlots: 1, plannedSlots: 0 },
        { planDate: '2026-12-05', completedSlots: 0, skippedSlots: 0, plannedSlots: 0 },
        { planDate: '2026-12-08', completedSlots: 1, skippedSlots: 0, plannedSlots: 2 },
      ],
      nutritionByDay: [
        { date: '2026-12-04', calories: 500, proteinG: 30, carbsG: null, fatG: 12 },
        { date: '2026-12-09', calories: 700, proteinG: 40, carbsG: 80, fatG: 20 },
      ],
      waterByDay: [
        { date: '2026-12-04', consumedMl: 750, targetMl: 2000 },
        { date: '2026-12-06', consumedMl: 0, targetMl: 1750 },
        { date: '2026-12-10', consumedMl: 1500, targetMl: 2100 },
      ],
    },
  });
  const axisOf = (state) => state.slots.map((slot) => slot.date);
  const expected = buildDateAxis('2026-12-04', '2026-12-10');
  for (const state of [viz.steps, viz.adherence, viz.calories, viz.water, ...viz.macros]) {
    assert.deepEqual(axisOf(state), expected);
  }

  // Adherence: completed/skipped/planned stay together in the right day; zero-slot days are gaps.
  assert.deepEqual(recordedIndexes(viz.adherence.slots), [0, 4]);
  assert.deepEqual(
    [viz.adherence.slots[4].point.completed, viz.adherence.slots[4].point.skipped, viz.adherence.slots[4].point.planned],
    [1, 0, 2],
  );

  // Macros: each series keeps its own recorded days on the shared axis; null carbs is a gap.
  const carbs = viz.macros.find((item) => item.macroKey === 'carbsG');
  const protein = viz.macros.find((item) => item.macroKey === 'proteinG');
  assert.deepEqual(recordedIndexes(protein.slots), [0, 5]);
  assert.equal(carbs.kind, 'single');
  assert.deepEqual(recordedIndexes(carbs.slots), [5]);
  assert.deepEqual(recordedIndexes(viz.calories.slots), [0, 5]);

  // Water: a target-only day is not plotted as consumption, and each day keeps its own target.
  assert.deepEqual(recordedIndexes(viz.water.slots), [0, 6]);
  assert.equal(viz.water.slots[2].point, null);
  assert.equal(viz.water.slots[0].point.target, 2000);
  assert.equal(viz.water.slots[6].point.target, 2100);
});

test('FR-050 selecting a slot returns the recorded date and value; weight X follows the date', () => {
  const steps = buildStepChart({
    activity: { recentSteps: [{ activityDate: '2026-12-04', steps: 400 }, { activityDate: '2026-12-10', steps: 25 }] },
  }, '2026-12-04', '2026-12-10');
  const bars = slotBarHeights(steps.slots);
  const tap = (key) => bars.find((slot) => slot.key === key && slot.point)?.point ?? null;
  assert.deepEqual([tap('2026-12-10').date, tap('2026-12-10').value], ['2026-12-10', 25]);
  assert.deepEqual([tap('2026-12-04').date, tap('2026-12-04').value], ['2026-12-04', 400]);
  assert.equal(tap('2026-12-07'), null, 'empty days are not selectable');

  const weight = buildWeightChart({
    weightHistory: [
      { recordedOn: '2026-11-30', weightKg: 71 },
      { recordedOn: '2026-12-02', weightKg: 70 },
    ],
  }, window.start, window.end);
  const axis = weight.slots.map((slot) => slot.date);
  assert.equal(axis.length, 7);
  const dots = linePositions(weight.points, { axis });
  assert.equal(dots[0].xPercent, slotCenterPercent(2, 7));
  assert.equal(dots[1].xPercent, slotCenterPercent(4, 7));
  assert.deepEqual([dots[1].date, dots[1].value], ['2026-12-02', 70]);
  // Bars and line points use the same centers.
  assert.equal(slotCenterPercent(0, 7), (0.5 / 7) * 100);
  assert.equal(slotCenterPercent(6, 7), (6.5 / 7) * 100);
});

test('FR-050 empty and single states stay honest on the date axis', () => {
  const empty = buildStepChart({ activity: { recentSteps: [] } }, '2026-12-04', '2026-12-10');
  assert.equal(empty.kind, 'empty');
  assert.equal(empty.slots, undefined);
  const water = buildWaterChart({ waterByDay: [{ date: '2026-12-05', consumedMl: 0, targetMl: 2000 }] }, '2026-12-04', '2026-12-10');
  assert.equal(water.kind, 'empty');
  const single = buildWaterChart({ waterByDay: [{ date: '2026-12-08', consumedMl: 300, targetMl: 2000 }] }, '2026-12-04', '2026-12-10');
  assert.equal(single.kind, 'single');
  assert.deepEqual(recordedIndexes(single.slots), [4]);
  assert.equal(single.slots.length, 7);
});

test('FR-050 Progress page bars (chartBars) follow the date axis, not recorded order', () => {
  const { chartBars } = require('./progressPageUi');
  const steps = buildStepChart({
    activity: {
      recentSteps: [
        { activityDate: '2026-12-04', activityType: 'Steps', source: 'Phone', steps: 4000 },
        { activityDate: '2026-12-10', activityType: 'Steps', source: 'Phone', steps: 8000 },
      ],
    },
  }, '2026-12-04', '2026-12-10');
  const bars = chartBars(steps);
  assert.equal(bars.length, 7);
  assert.deepEqual(bars.map((bar) => bar.empty), [false, true, true, true, true, true, false]);
  assert.equal(bars[0].value, 4000);
  assert.equal(bars[1].value, null);
  assert.equal(bars[1].fraction, 0);
  assert.equal(bars[6].isLast, true);
  assert.equal(bars.filter((bar) => bar.isLast).length, 1);
  // The latest recorded day is highlighted even when the window ends on an empty day.
  const early = chartBars(buildStepChart({
    activity: { recentSteps: [
      { activityDate: '2026-12-04', activityType: 'Steps', source: 'Phone', steps: 4000 },
      { activityDate: '2026-12-06', activityType: 'Steps', source: 'Phone', steps: 5000 },
    ] },
  }, '2026-12-04', '2026-12-10'));
  assert.equal(early.findIndex((bar) => bar.isLast), 2);
  // 90-day window: one column per day, labels thinned by the shared axis.
  const long = chartBars(buildStepChart({
    activity: { recentSteps: [{ activityDate: '2026-12-10', activityType: 'Steps', source: 'Phone', steps: 100 }] },
  }, isoMinusDays('2026-12-10', 89), '2026-12-10'));
  assert.equal(long.length, 90);
  assert.ok(long.filter((bar) => bar.showLabel).length <= 12);
  const page = fs.readFileSync(path.join(__dirname, '..', 'app', 'progress', 'index.js'), 'utf8');
  assert.match(page, /chartBars\(series/);
  assert.match(page, /buildProgressVisualizations\(state\.analytics\)/);
});