// FR-050. Pure presentation helpers for progress charts.
// Never invents historical points. Missing values stay absent (not fabricated zeros).

const DAY_MS = 24 * 60 * 60 * 1000;
// A 90-day window plus out-of-window records never needs more; guards against bad input.
const MAX_AXIS_DAYS = 400;

// yyyy-mm-dd is a calendar day already resolved in the profile time zone by the server.
// Arithmetic stays in UTC so the device time zone can never shift a day.
function parseIsoDay(iso) {
  if (typeof iso !== 'string') return null;
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!match) return null;
  const ms = Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
  return Number.isFinite(ms) ? ms : null;
}

function formatIsoDay(ms) {
  const date = new Date(ms);
  const pad = (value) => String(value).padStart(2, '0');
  return `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())}`;
}

// Every calendar day from the window start to its end. Recorded dates outside the
// window widen the axis instead of being dropped.
function buildDateAxis(windowStart, windowEnd, recordedDates = []) {
  let start = parseIsoDay(windowStart);
  let end = parseIsoDay(windowEnd);
  for (const iso of recordedDates) {
    const ms = parseIsoDay(iso);
    if (ms == null) continue;
    if (start == null || ms < start) start = ms;
    if (end == null || ms > end) end = ms;
  }
  if (start == null || end == null || end < start) return [];
  const days = Math.round((end - start) / DAY_MS) + 1;
  if (days > MAX_AXIS_DAYS) return [];
  return Array.from({ length: days }, (_, index) => formatIsoDay(start + index * DAY_MS));
}

// One slot per axis day. A slot without records keeps its position with point = null.
function alignToDateAxis(points, axis) {
  const byDate = new Map();
  for (const item of Array.isArray(points) ? points : []) {
    if (!item?.date) continue;
    if (!byDate.has(item.date)) byDate.set(item.date, []);
    byDate.get(item.date).push(item);
  }
  const slots = (Array.isArray(axis) ? axis : []).map((date) => {
    const recorded = byDate.get(date) || [];
    return {
      key: date,
      date,
      label: shortDateLabel(date),
      point: recorded.length ? recorded[recorded.length - 1] : null,
      points: recorded,
    };
  });
  const dense = applyLabelDensity(slots);
  // The last label is pinned to the right edge; drop the regular one less than a full step before it.
  const step = labelStepForCount(dense.length);
  const last = dense.length - 1;
  return dense.map((slot, index) => (
    slot.showLabel && index > 0 && index < last && last - index < step
      ? { ...slot, showLabel: false }
      : slot
  ));
}

function withDateAxis(state, windowStart, windowEnd) {
  if (!state || state.kind === 'empty') return state;
  const axis = buildDateAxis(windowStart, windowEnd, state.points.map((item) => item.date));
  if (!axis.length) return state;
  return {
    ...state,
    axisStart: axis[0],
    axisEnd: axis[axis.length - 1],
    slots: alignToDateAxis(state.points, axis),
  };
}

function inWindow(isoDate, windowStart, windowEnd) {
  if (!isoDate) return false;
  if (windowStart && isoDate < windowStart) return false;
  if (windowEnd && isoDate > windowEnd) return false;
  return true;
}

function shortDateLabel(isoDate) {
  if (!isoDate || typeof isoDate !== 'string') return '';
  const parts = isoDate.split('-');
  if (parts.length !== 3) return isoDate;
  return `${parts[1]}/${parts[2]}`;
}

function labelStepForCount(count) {
  if (!Number.isFinite(Number(count)) || count <= 0) return 1;
  if (count <= 7) return 1;
  if (count <= 14) return 2;
  if (count <= 30) return 5;
  if (count <= 60) return 10;
  return 15;
}

function applyLabelDensity(points) {
  const list = Array.isArray(points) ? points : [];
  if (list.length <= 1) return list;
  const step = labelStepForCount(list.length);
  return list.map((item, index) => ({
    ...item,
    showLabel: index === 0 || index === list.length - 1 || index % step === 0,
  }));
}

function filterWeightSeries(weightHistory, windowStart, windowEnd) {
  const rows = Array.isArray(weightHistory) ? weightHistory : [];
  return rows
    .filter((item) => item && Number.isFinite(Number(item.weightKg)) && inWindow(item.recordedOn, windowStart, windowEnd))
    .map((item) => ({
      key: item.recordedOn,
      label: shortDateLabel(item.recordedOn),
      date: item.recordedOn,
      value: Number(item.weightKg),
      unit: 'kg',
    }));
}

function describeSeriesState(points, { emptyMessage, singleMessage }) {
  const list = Array.isArray(points) ? points : [];
  if (list.length === 0) {
    return { kind: 'empty', message: emptyMessage, points: [] };
  }
  if (list.length === 1) {
    return { kind: 'single', message: singleMessage, points: list };
  }
  return { kind: 'series', message: null, points: applyLabelDensity(list) };
}

function buildWeightChart(tracking, windowStart, windowEnd) {
  const points = filterWeightSeries(tracking?.weightHistory, windowStart, windowEnd);
  return withDateAxis(describeSeriesState(points, {
    emptyMessage: 'No recorded progress weights in this window. Profile weight alone is not shown as a historical series.',
    singleMessage: 'Only one recorded progress weight in this window. More records are needed to show a trend.',
  }), windowStart, windowEnd);
}

function buildMeasurementCharts(tracking, windowStart, windowEnd) {
  const rows = Array.isArray(tracking?.measurements) ? tracking.measurements : [];
  const byName = new Map();
  for (const item of rows) {
    if (!item?.measurementName || !Number.isFinite(Number(item.valueCm))) continue;
    if (!inWindow(item.recordedOn, windowStart, windowEnd)) continue;
    const name = String(item.measurementName);
    if (!byName.has(name)) byName.set(name, []);
    byName.get(name).push({
      key: `${item.recordedOn}-${name}`,
      label: shortDateLabel(item.recordedOn),
      date: item.recordedOn,
      value: Number(item.valueCm),
      unit: 'cm',
    });
  }
  if (byName.size === 0) {
    return [{
      measurementName: null,
      ...describeSeriesState([], {
        emptyMessage: 'No body measurements recorded in this window.',
        singleMessage: '',
      }),
    }];
  }
  return [...byName.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([measurementName, points]) => ({
      measurementName,
      ...withDateAxis(describeSeriesState(points, {
        emptyMessage: `No ${measurementName} measurements in this window.`,
        singleMessage: `Only one ${measurementName} measurement in this window. More records are needed to show a trend.`,
      }), windowStart, windowEnd),
    }));
}

function buildStepChart(tracking, windowStart = null, windowEnd = null) {
  const rows = Array.isArray(tracking?.activity?.recentSteps) ? tracking.activity.recentSteps : [];
  const byDate = new Map();
  for (const item of rows) {
    if (!item?.activityDate || item.steps == null || !Number.isFinite(Number(item.steps))) continue;
    const date = item.activityDate;
    byDate.set(date, (byDate.get(date) || 0) + Number(item.steps));
  }
  const points = [...byDate.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([date, value]) => ({
      key: date,
      label: shortDateLabel(date),
      date,
      value,
      unit: 'steps',
    }));
  return withDateAxis(describeSeriesState(points, {
    emptyMessage: 'No phone step days in this window.',
    singleMessage: 'Only one step day in this window.',
  }), windowStart, windowEnd);
}

function buildWorkoutChart(tracking, windowStart = null, windowEnd = null) {
  const rows = Array.isArray(tracking?.activity?.recentWorkouts) ? tracking.activity.recentWorkouts : [];
  const byDate = new Map();
  for (const item of rows) {
    if (!item?.activityDate) continue;
    const date = item.activityDate;
    byDate.set(date, (byDate.get(date) || 0) + 1);
  }
  const points = [...byDate.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([date, value]) => ({
      key: date,
      label: shortDateLabel(date),
      date,
      value,
      unit: 'workouts',
      detail: `${value} workout${value === 1 ? '' : 's'}`,
    }));
  return withDateAxis(describeSeriesState(points, {
    emptyMessage: 'No manual workouts in this window.',
    singleMessage: 'Only one workout day in this window.',
  }), windowStart, windowEnd);
}

function buildAdherenceChart(tracking, windowStart = null, windowEnd = null) {
  const rows = Array.isArray(tracking?.mealAdherenceByDay) ? tracking.mealAdherenceByDay : [];
  const points = rows
    .filter((item) => item?.planDate)
    .map((item) => {
      const completed = Number(item.completedSlots || 0);
      const skipped = Number(item.skippedSlots || 0);
      const planned = Number(item.plannedSlots || 0);
      const total = completed + skipped + planned;
      return {
        key: item.planDate,
        label: shortDateLabel(item.planDate),
        date: item.planDate,
        completed,
        skipped,
        planned,
        total,
        value: total,
      };
    })
    .filter((item) => item.total > 0)
    .sort((a, b) => a.date.localeCompare(b.date));
  return withDateAxis(describeSeriesState(points, {
    emptyMessage: 'No meal-plan slots in this window to visualize.',
    singleMessage: 'Only one adherence day in this window.',
  }), windowStart, windowEnd);
}

function buildCalorieChart(tracking, windowStart = null, windowEnd = null) {
  const rows = Array.isArray(tracking?.nutritionByDay) ? tracking.nutritionByDay : [];
  const points = rows
    .filter((item) => item?.date && item.calories != null && Number.isFinite(Number(item.calories)))
    .map((item) => ({
      key: item.date,
      label: shortDateLabel(item.date),
      date: item.date,
      value: Number(item.calories),
      unit: 'kcal',
    }))
    .sort((a, b) => a.date.localeCompare(b.date));
  return withDateAxis(describeSeriesState(points, {
    emptyMessage: 'No countable calorie totals in this window.',
    singleMessage: 'Only one calorie day in this window.',
  }), windowStart, windowEnd);
}

function buildMacroCharts(tracking, windowStart = null, windowEnd = null) {
  const rows = Array.isArray(tracking?.nutritionByDay) ? tracking.nutritionByDay : [];
  const macros = [
    { key: 'proteinG', title: 'Protein', unit: 'g' },
    { key: 'carbsG', title: 'Carbohydrates', unit: 'g' },
    { key: 'fatG', title: 'Fat', unit: 'g' },
  ];
  return macros.map((macro) => {
    const points = rows
      .filter((item) => item?.date && item[macro.key] != null && Number.isFinite(Number(item[macro.key])))
      .map((item) => ({
        key: `${item.date}-${macro.key}`,
        label: shortDateLabel(item.date),
        date: item.date,
        value: Number(item[macro.key]),
        unit: macro.unit,
      }))
      .sort((a, b) => a.date.localeCompare(b.date));
    return {
      macroKey: macro.key,
      title: macro.title,
      unit: macro.unit,
      ...withDateAxis(describeSeriesState(points, {
        emptyMessage: `No recorded ${macro.title.toLowerCase()} totals in this window.`,
        singleMessage: `Only one ${macro.title.toLowerCase()} day in this window.`,
      }), windowStart, windowEnd),
    };
  });
}

function buildWaterChart(tracking, windowStart = null, windowEnd = null) {
  const rows = Array.isArray(tracking?.waterByDay) ? tracking.waterByDay : [];
  const points = rows
    .filter((item) => item?.date && (Number(item.consumedMl || 0) > 0 || item.targetMl != null))
    .map((item) => ({
      key: item.date,
      label: shortDateLabel(item.date),
      date: item.date,
      value: Number(item.consumedMl || 0),
      target: item.targetMl == null ? null : Number(item.targetMl),
      unit: 'ml',
      hasRecordedIntake: Number(item.consumedMl || 0) > 0,
    }))
    .sort((a, b) => a.date.localeCompare(b.date));
  const hasIntake = points.some((item) => item.hasRecordedIntake);
  if (!hasIntake && points.length === 0) {
    return describeSeriesState([], {
      emptyMessage: 'No completed water intake in this window.',
      singleMessage: '',
    });
  }
  if (!hasIntake) {
    return {
      kind: 'empty',
      message: 'No completed water intake in this window. Day targets alone are not plotted as consumption.',
      points: [],
    };
  }
  return withDateAxis(describeSeriesState(points.filter((item) => item.hasRecordedIntake), {
    emptyMessage: 'No completed water intake in this window.',
    singleMessage: 'Only one water day in this window.',
  }), windowStart, windowEnd);
}

function barHeights(points, { minPercent = 8 } = {}) {
  const list = Array.isArray(points) ? points : [];
  const values = list.map((item) => Number(item.value)).filter((value) => Number.isFinite(value) && value >= 0);
  if (!values.length) return [];
  const max = Math.max(...values, 0);
  if (max <= 0) {
    return list.map((item) => ({ ...item, heightPercent: minPercent }));
  }
  return list.map((item) => {
    const value = Number(item.value);
    const ratio = Number.isFinite(value) ? value / max : 0;
    return {
      ...item,
      heightPercent: Math.max(minPercent, Math.round(ratio * 100)),
    };
  });
}

// Bar heights over date-axis slots. Empty days keep heightPercent null (drawn as gaps).
function slotBarHeights(slots, { minPercent = 8 } = {}) {
  const list = Array.isArray(slots) ? slots : [];
  const values = list
    .map((slot) => (slot.point ? Number(slot.point.value) : NaN))
    .filter((value) => Number.isFinite(value) && value >= 0);
  if (!values.length) return list.map((slot) => ({ ...slot, heightPercent: null }));
  const max = Math.max(...values, 0);
  return list.map((slot) => {
    if (!slot.point) return { ...slot, heightPercent: null };
    const value = Number(slot.point.value);
    const ratio = max > 0 && Number.isFinite(value) ? value / max : 0;
    return { ...slot, heightPercent: Math.max(minPercent, Math.round(ratio * 100)) };
  });
}

// Center of day `index` among `count` equal-width day slots, matching bar columns and ticks.
function slotCenterPercent(index, count) {
  if (!count) return 50;
  return ((index + 0.5) / count) * 100;
}

// With `axis` (the chart's date slots), X follows the calendar date; otherwise points are evenly spaced.
function linePositions(points, { axis } = {}) {
  const list = Array.isArray(points) ? points : [];
  if (list.length < 2) return [];
  const values = list.map((item) => Number(item.value)).filter((value) => Number.isFinite(value));
  if (!values.length) return [];
  const min = Math.min(...values);
  const max = Math.max(...values);
  const span = max - min || 1;
  const dense = applyLabelDensity(list);
  const axisIndex = Array.isArray(axis) && axis.length
    ? new Map(axis.map((date, index) => [date, index]))
    : null;
  return dense.map((item, index) => {
    const value = Number(item.value);
    const yPercent = Number.isFinite(value) ? ((value - min) / span) * 100 : 0;
    let xPercent;
    if (axisIndex && axisIndex.has(item.date)) {
      xPercent = slotCenterPercent(axisIndex.get(item.date), axis.length);
    } else {
      xPercent = dense.length === 1 ? 50 : (index / (dense.length - 1)) * 100;
    }
    return {
      ...item,
      xPercent,
      yPercent,
    };
  });
}

function buildProgressVisualizations(analytics) {
  const tracking = analytics?.tracking;
  const windowStart = analytics?.windowStart || null;
  const windowEnd = analytics?.windowEnd || null;
  return {
    windowStart,
    windowEnd,
    windowDays: Number(analytics?.windowDays || 0),
    weight: buildWeightChart(tracking, windowStart, windowEnd),
    measurements: buildMeasurementCharts(tracking, windowStart, windowEnd),
    steps: buildStepChart(tracking, windowStart, windowEnd),
    workouts: buildWorkoutChart(tracking, windowStart, windowEnd),
    adherence: buildAdherenceChart(tracking, windowStart, windowEnd),
    calories: buildCalorieChart(tracking, windowStart, windowEnd),
    macros: buildMacroCharts(tracking, windowStart, windowEnd),
    water: buildWaterChart(tracking, windowStart, windowEnd),
  };
}

module.exports = {
  parseIsoDay,
  buildDateAxis,
  alignToDateAxis,
  withDateAxis,
  slotBarHeights,
  slotCenterPercent,
  shortDateLabel,
  labelStepForCount,
  applyLabelDensity,
  filterWeightSeries,
  describeSeriesState,
  buildWeightChart,
  buildMeasurementCharts,
  buildStepChart,
  buildWorkoutChart,
  buildAdherenceChart,
  buildCalorieChart,
  buildMacroCharts,
  buildWaterChart,
  barHeights,
  linePositions,
  buildProgressVisualizations,
};
