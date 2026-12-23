// Display helpers for the progress screen (FR-049/FR-050 UI). Pure: no I/O.

// Bars for one chart series. Weight uses a scale around its own range (a 0.5 kg change
// stays visible); the others start at zero. A label shows only where the series asks for one.
function chartBars(state, { relative = false } = {}) {
  const points = Array.isArray(state?.points) ? state.points : [];
  const values = points.map((point) => Number(point.value)).filter(Number.isFinite);
  if (!values.length) return [];
  const max = Math.max(...values);
  const min = Math.min(...values);
  const floor = relative ? min - Math.max((max - min) * 0.5, 0.5) : 0;
  const span = max - floor || 1;
  // FR-050: with a date axis, every calendar day gets a column so gaps stay visible.
  const slots = Array.isArray(state?.slots) ? state.slots : [];
  if (slots.length) {
    const lastRecorded = slots.reduce((found, slot, index) => (slot.point ? index : found), -1);
    return slots.map((slot, index) => {
      const value = slot.point ? Number(slot.point.value) : null;
      const recorded = Number.isFinite(value);
      return {
        key: slot.key ?? slot.date ?? String(index),
        label: slot.label ?? '',
        showLabel: slot.showLabel === true,
        value: recorded ? value : null,
        empty: !recorded,
        fraction: recorded ? Math.max(0.06, (value - floor) / span) : 0,
        isLast: index === lastRecorded,
      };
    });
  }
  return points.map((point, index) => {
    const value = Number(point.value);
    return {
      key: point.key ?? point.date ?? String(index),
      label: point.label ?? '',
      showLabel: points.length <= 7 || point.showLabel === true,
      value,
      fraction: Number.isFinite(value) ? Math.max(0.06, (value - floor) / span) : 0,
      isLast: index === points.length - 1,
    };
  });
}

function round1(value) {
  return Math.round(value * 10) / 10;
}

function formatThousands(value) {
  if (value == null || !Number.isFinite(Number(value))) return null;
  return Math.round(Number(value)).toLocaleString('en-US');
}

// The four number tiles. Missing values show a dash, never a made-up number.
function summaryTiles(analytics) {
  const basic = analytics?.basic ?? {};
  const tracking = analytics?.tracking ?? {};
  const meals = basic.mealAdherence ?? {};
  const assessment = basic.latestAssessment ?? null;
  const change = basic.weightChangeKg;
  const waterAvg = tracking.water?.isEmpty ? null : tracking.water?.averageMl;
  const waterTarget = tracking.water?.waterTargetMl ?? assessment?.waterTargetMl ?? null;
  return [
    {
      key: 'weight',
      label: 'Weight',
      icon: 'scale-outline',
      tone: 'sage',
      value: basic.latestWeightKg != null ? String(round1(Number(basic.latestWeightKg))) : '—',
      unit: basic.latestWeightKg != null ? 'kg' : '',
      meta: change != null ? `${change > 0 ? '+' : change < 0 ? '−' : ''}${round1(Math.abs(change))} kg` : 'not recorded yet',
    },
    {
      key: 'meals',
      label: 'Meals done',
      icon: 'restaurant-outline',
      tone: 'sand',
      value: meals.completionRatePercent != null ? String(Math.round(meals.completionRatePercent)) : '—',
      unit: meals.completionRatePercent != null ? '%' : '',
      meta: `${meals.completedSlots ?? 0} done · ${meals.skippedSlots ?? 0} skipped`,
    },
    {
      key: 'calories',
      label: 'Calories',
      icon: 'flame-outline',
      tone: 'blush',
      value: formatThousands(tracking.nutrition?.averageCalories) ?? '—',
      unit: tracking.nutrition?.averageCalories != null ? 'a day' : '',
      meta: assessment?.calorieTarget != null ? `target ${formatThousands(assessment.calorieTarget)}` : 'no target yet',
    },
    {
      key: 'water',
      label: 'Water',
      icon: 'water-outline',
      tone: 'mist',
      value: waterAvg != null ? String(round1(waterAvg / 1000)) : '—',
      unit: waterAvg != null ? 'L a day' : '',
      meta: waterTarget != null ? `target ${round1(waterTarget / 1000)} L` : 'no target yet',
    },
  ];
}

// One short line for the top card.
function heroLine(analytics) {
  const basic = analytics?.basic ?? {};
  const parts = [];
  if (basic.latestWeightKg != null) parts.push(`${round1(Number(basic.latestWeightKg))} kg`);
  const rate = basic.mealAdherence?.completionRatePercent;
  if (rate != null) parts.push(`${Math.round(rate)}% of meals done`);
  return parts.length ? parts.join(' · ') : 'Your numbers show up as you track';
}

module.exports = { chartBars, summaryTiles, heroLine, formatThousands };
