// FR-030 Weekly Nutrition Report UI helpers.

function pickAccess(raw) {
  if (!raw) {
    return {
      planCode: 'Free',
      isPremium: false,
      accessMode: 'Unavailable',
      isAvailable: false,
    };
  }
  return {
    planCode: raw.planCode ?? 'Free',
    isPremium: raw.isPremium === true,
    accessMode: raw.accessMode ?? 'Unavailable',
    isAvailable: raw.isAvailable === true,
  };
}

function pickAdherence(raw) {
  return {
    completedSlots: Number(raw?.completedSlots ?? 0),
    skippedSlots: Number(raw?.skippedSlots ?? 0),
    plannedSlots: Number(raw?.plannedSlots ?? 0),
    totalSlots: Number(raw?.totalSlots ?? 0),
    completionRatePercent:
      raw?.completionRatePercent == null ? null : Number(raw.completionRatePercent),
  };
}

function pickNutrition(raw) {
  if (!raw) {
    return {
      daysWithFoodLogs: 0,
      foodLogCount: 0,
      totalCalories: null,
      averageCaloriesOnLoggedDays: null,
      totalProteinG: null,
      averageProteinGOnLoggedDays: null,
      totalCarbsG: null,
      averageCarbsGOnLoggedDays: null,
      totalFatG: null,
      averageFatGOnLoggedDays: null,
      calorieTarget: null,
      proteinTargetG: null,
      carbTargetG: null,
      fatTargetG: null,
      hasIncompleteNutritionData: true,
    };
  }
  return {
    daysWithFoodLogs: Number(raw.daysWithFoodLogs ?? 0),
    foodLogCount: Number(raw.foodLogCount ?? 0),
    totalCalories: raw.totalCalories == null ? null : Number(raw.totalCalories),
    averageCaloriesOnLoggedDays:
      raw.averageCaloriesOnLoggedDays == null ? null : Number(raw.averageCaloriesOnLoggedDays),
    totalProteinG: raw.totalProteinG == null ? null : Number(raw.totalProteinG),
    averageProteinGOnLoggedDays:
      raw.averageProteinGOnLoggedDays == null ? null : Number(raw.averageProteinGOnLoggedDays),
    totalCarbsG: raw.totalCarbsG == null ? null : Number(raw.totalCarbsG),
    averageCarbsGOnLoggedDays:
      raw.averageCarbsGOnLoggedDays == null ? null : Number(raw.averageCarbsGOnLoggedDays),
    totalFatG: raw.totalFatG == null ? null : Number(raw.totalFatG),
    averageFatGOnLoggedDays:
      raw.averageFatGOnLoggedDays == null ? null : Number(raw.averageFatGOnLoggedDays),
    calorieTarget: raw.calorieTarget == null ? null : Number(raw.calorieTarget),
    proteinTargetG: raw.proteinTargetG == null ? null : Number(raw.proteinTargetG),
    carbTargetG: raw.carbTargetG == null ? null : Number(raw.carbTargetG),
    fatTargetG: raw.fatTargetG == null ? null : Number(raw.fatTargetG),
    hasIncompleteNutritionData: raw.hasIncompleteNutritionData === true,
  };
}

function pickWater(raw) {
  return {
    totalMl: Number(raw?.totalMl ?? 0),
    daysWithLogs: Number(raw?.daysWithLogs ?? 0),
    averageMlOnLoggedDays: raw?.averageMlOnLoggedDays == null ? null : Number(raw.averageMlOnLoggedDays),
    waterTargetMl: raw?.waterTargetMl == null ? null : Number(raw.waterTargetMl),
  };
}

function pickActivity(raw) {
  return {
    activityDayCount: Number(raw?.activityDayCount ?? 0),
    totalSteps: Number(raw?.totalSteps ?? 0),
    workoutCount: Number(raw?.workoutCount ?? 0),
    activities: Array.isArray(raw?.activities)
      ? raw.activities.map((item) => ({
          activityDate: item.activityDate ?? '',
          activityType: item.activityType ?? '',
          source: item.source ?? null,
          durationMinutes: item.durationMinutes == null ? null : Number(item.durationMinutes),
          steps: item.steps == null ? null : Number(item.steps),
        }))
      : [],
  };
}

function pickProgress(raw) {
  return {
    startWeightKg: raw?.startWeightKg == null ? null : Number(raw.startWeightKg),
    endWeightKg: raw?.endWeightKg == null ? null : Number(raw.endWeightKg),
    weightChangeKg: raw?.weightChangeKg == null ? null : Number(raw.weightChangeKg),
    progressRecordCount: Number(raw?.progressRecordCount ?? 0),
    interpretation: raw?.interpretation ?? null,
  };
}

function pickDay(raw) {
  return {
    date: raw?.date ?? '',
    hasFoodLogs: raw?.hasFoodLogs === true,
    calories: raw?.calories == null ? null : Number(raw.calories),
    proteinG: raw?.proteinG == null ? null : Number(raw.proteinG),
    carbsG: raw?.carbsG == null ? null : Number(raw.carbsG),
    fatG: raw?.fatG == null ? null : Number(raw.fatG),
    hasWaterLogs: raw?.hasWaterLogs === true,
    waterMl: raw?.waterMl == null ? null : Number(raw.waterMl),
    hasActivity: raw?.hasActivity === true,
    steps: raw?.steps == null ? null : Number(raw.steps),
    completedSlots: Number(raw?.completedSlots ?? 0),
    skippedSlots: Number(raw?.skippedSlots ?? 0),
    plannedSlots: Number(raw?.plannedSlots ?? 0),
  };
}

function pickReport(raw) {
  if (!raw) return null;
  return {
    access: pickAccess(raw.access),
    reportId: raw.reportId ?? null,
    weekStartDate: raw.weekStartDate ?? '',
    weekEndDate: raw.weekEndDate ?? '',
    isCompletedWeek: raw.isCompletedWeek === true,
    timeZone: raw.timeZone ?? 'UTC',
    generatedAt: raw.generatedAt ?? null,
    goal: raw.goal ?? null,
    goalLabel: raw.goalLabel ?? null,
    nutrition: pickNutrition(raw.nutrition),
    mealAdherence: pickAdherence(raw.mealAdherence),
    water: pickWater(raw.water),
    activity: pickActivity(raw.activity),
    progress: pickProgress(raw.progress),
    days: Array.isArray(raw.days) ? raw.days.map(pickDay) : [],
    summary: raw.summary ?? null,
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
  };
}

function pickList(raw) {
  if (!raw) {
    return { access: pickAccess(null), items: [] };
  }
  return {
    access: pickAccess(raw.access),
    items: Array.isArray(raw.items)
      ? raw.items.map((item) => ({
          reportId: item.reportId ?? '',
          weekStartDate: item.weekStartDate ?? '',
          weekEndDate: item.weekEndDate ?? '',
          summary: item.summary ?? null,
          createdAt: item.createdAt ?? null,
        }))
      : [],
  };
}

function describeWeeklyReportState({ loading, error, accessDenied, report }) {
  if (loading) return 'loading';
  if (error) return 'error';
  if (accessDenied) return 'premium';
  if (!report) return 'empty';
  const hasAny =
    report.nutrition.foodLogCount > 0 ||
    report.water.daysWithLogs > 0 ||
    report.activity.activityDayCount > 0 ||
    report.mealAdherence.totalSlots > 0 ||
    report.progress.progressRecordCount > 0;
  return hasAny ? 'ready' : 'empty';
}

function formatKg(value) {
  if (value == null || Number.isNaN(Number(value))) return null;
  const n = Number(value);
  return `${n % 1 ? n.toFixed(1) : n} kg`;
}

function formatMl(value) {
  if (value == null || Number.isNaN(Number(value))) return null;
  return `${Number(value)} ml`;
}

function formatPercent(value) {
  if (value == null || Number.isNaN(Number(value))) return null;
  return `${Number(value)}%`;
}

function isArabicText(text) {
  if (!text || typeof text !== 'string') return false;
  return /[\u0600-\u06FF]/.test(text);
}

module.exports = {
  pickAccess,
  pickReport,
  pickList,
  describeWeeklyReportState,
  formatKg,
  formatMl,
  formatPercent,
  isArabicText,
};
