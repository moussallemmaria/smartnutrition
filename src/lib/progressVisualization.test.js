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
} = require('./progressVisualization');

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
});
