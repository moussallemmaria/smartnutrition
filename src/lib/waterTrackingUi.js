// FR-044. Water schedule progress helpers for the meal-plan day view.

function pickWaterIntake(raw) {
  return {
    scheduledWaterId: raw?.scheduledWaterId ?? '',
    sortOrder: Number.isFinite(raw?.sortOrder) ? raw.sortOrder : 0,
    status: raw?.status === 'Completed' ? 'Completed' : 'Planned',
    completedAt: raw?.completedAt ?? null,
    amountMl: Number.isFinite(Number(raw?.amountMl)) ? Number(raw.amountMl) : 0,
    waterLogId: raw?.waterLogId ?? null,
  };
}

function pickDayWater(raw) {
  if (!raw) {
    return {
      targetMl: 0,
      consumedMl: 0,
      remainingMl: 0,
      completedCount: 0,
      totalCount: 0,
      intakes: [],
    };
  }
  const intakes = Array.isArray(raw.intakes) ? raw.intakes.map(pickWaterIntake) : [];
  const targetMl = Number.isFinite(Number(raw.targetMl)) ? Number(raw.targetMl) : 0;
  const consumedMl = Number.isFinite(Number(raw.consumedMl))
    ? Number(raw.consumedMl)
    : intakes.filter((item) => item.status === 'Completed').reduce((sum, item) => sum + item.amountMl, 0);
  const remainingMl = Number.isFinite(Number(raw.remainingMl))
    ? Math.max(0, Number(raw.remainingMl))
    : Math.max(0, targetMl - consumedMl);
  return {
    targetMl,
    consumedMl,
    remainingMl,
    completedCount: Number.isFinite(raw.completedCount)
      ? raw.completedCount
      : intakes.filter((item) => item.status === 'Completed').length,
    totalCount: Number.isFinite(raw.totalCount) ? raw.totalCount : intakes.length,
    intakes,
  };
}

function isWaterCompleted(intake) {
  return intake?.status === 'Completed';
}

function canCompleteWater(intake, busy) {
  return Boolean(intake?.scheduledWaterId) && !isWaterCompleted(intake) && !busy;
}

function canUndoWater(intake, busy) {
  return isWaterCompleted(intake) && !busy;
}

function waterProgressLabel(water) {
  if (!water || water.totalCount <= 0) return 'No water schedule for this day.';
  const litres = (water.consumedMl / 1000).toFixed(water.consumedMl % 1000 === 0 ? 0 : 1);
  const targetLitres = (water.targetMl / 1000).toFixed(water.targetMl % 1000 === 0 ? 0 : 1);
  return `${litres} / ${targetLitres} L · ${water.completedCount} of ${water.totalCount} glasses`;
}

function waterPercent(water) {
  if (!water?.targetMl || water.targetMl <= 0) return 0;
  return Math.min(100, Math.round((100 * water.consumedMl) / water.targetMl));
}

function formatGlassAmount(amountMl) {
  if (!Number.isFinite(amountMl) || amountMl <= 0) return '—';
  if (amountMl >= 1000) return `${(amountMl / 1000).toFixed(amountMl % 1000 === 0 ? 0 : 1)} L`;
  return `${amountMl} ml`;
}

// FR-045. Personalized daily target label (backend is the source of truth).
function personalizedWaterTargetLabel(targetMl) {
  if (!Number.isFinite(targetMl) || targetMl <= 0) {
    return 'Personalized water target unavailable';
  }
  return `Personalized daily target · ${targetMl} ml`;
}

function resolveDayWaterTargetMl(day, planTargets) {
  const fromProgress = Number(day?.water?.targetMl);
  if (Number.isFinite(fromProgress) && fromProgress > 0) return fromProgress;
  const fromDay = Number(day?.waterTargetMl);
  if (Number.isFinite(fromDay) && fromDay > 0) return fromDay;
  const fromPlan = Number(planTargets?.waterTargetMl);
  if (Number.isFinite(fromPlan) && fromPlan > 0) return fromPlan;
  return 0;
}

function withDayWater(plan, planDayId, water) {
  if (!plan || !planDayId || !water) return plan;
  return {
    ...plan,
    days: plan.days.map((day) => (day.planDayId === planDayId ? { ...day, water } : day)),
  };
}

module.exports = {
  pickWaterIntake,
  pickDayWater,
  isWaterCompleted,
  canCompleteWater,
  canUndoWater,
  waterProgressLabel,
  waterPercent,
  formatGlassAmount,
  personalizedWaterTargetLabel,
  resolveDayWaterTargetMl,
  withDayWater,
};
