// FR-029 Progress Analytics + FR-049 Progress Tracking UI helpers.

const { pickGoalProgress } = require('./goalProgressUi');

const PROGRESS_WINDOW_OPTIONS = [
  { value: 7, label: '7 days' },
  { value: 30, label: '30 days' },
  { value: 90, label: '90 days' },
];

function pickAccess(raw) {
  if (!raw) {
    return {
      planCode: 'Free',
      isPremium: false,
      accessMode: 'Basic',
      isDetailed: false,
    };
  }
  return {
    planCode: raw.planCode ?? 'Free',
    isPremium: raw.isPremium === true,
    accessMode: raw.accessMode ?? 'Basic',
    isDetailed: raw.isDetailed === true,
  };
}

function pickBasic(raw) {
  if (!raw) {
    return {
      latestWeightKg: null,
      weightSource: null,
      weightRecordedOn: null,
      baselineWeightKg: null,
      weightChangeKg: null,
      latestAssessment: null,
      trackingCounts: {
        foodLogCount: 0,
        waterLogCount: 0,
        activityLogCount: 0,
        progressRecordCount: 0,
      },
      mealAdherence: {
        completedSlots: 0,
        skippedSlots: 0,
        plannedSlots: 0,
        totalSlots: 0,
        completionRatePercent: null,
      },
      notes: [],
    };
  }
  return {
    latestWeightKg: raw.latestWeightKg == null ? null : Number(raw.latestWeightKg),
    weightSource: raw.weightSource ?? null,
    weightRecordedOn: raw.weightRecordedOn ?? null,
    baselineWeightKg: raw.baselineWeightKg == null ? null : Number(raw.baselineWeightKg),
    weightChangeKg: raw.weightChangeKg == null ? null : Number(raw.weightChangeKg),
    latestAssessment: raw.latestAssessment
      ? {
          assessedAt: raw.latestAssessment.assessedAt ?? null,
          estimatedBmi: raw.latestAssessment.estimatedBmi == null ? null : Number(raw.latestAssessment.estimatedBmi),
          calorieTarget: raw.latestAssessment.calorieTarget == null ? null : Number(raw.latestAssessment.calorieTarget),
          proteinTargetG: raw.latestAssessment.proteinTargetG == null ? null : Number(raw.latestAssessment.proteinTargetG),
          carbTargetG: raw.latestAssessment.carbTargetG == null ? null : Number(raw.latestAssessment.carbTargetG),
          fatTargetG: raw.latestAssessment.fatTargetG == null ? null : Number(raw.latestAssessment.fatTargetG),
          waterTargetMl: raw.latestAssessment.waterTargetMl == null ? null : Number(raw.latestAssessment.waterTargetMl),
          nutritionalDirection: raw.latestAssessment.nutritionalDirection ?? null,
        }
      : null,
    trackingCounts: {
      foodLogCount: Number(raw.trackingCounts?.foodLogCount ?? 0),
      waterLogCount: Number(raw.trackingCounts?.waterLogCount ?? 0),
      activityLogCount: Number(raw.trackingCounts?.activityLogCount ?? 0),
      progressRecordCount: Number(raw.trackingCounts?.progressRecordCount ?? 0),
    },
    mealAdherence: {
      completedSlots: Number(raw.mealAdherence?.completedSlots ?? 0),
      skippedSlots: Number(raw.mealAdherence?.skippedSlots ?? 0),
      plannedSlots: Number(raw.mealAdherence?.plannedSlots ?? 0),
      totalSlots: Number(raw.mealAdherence?.totalSlots ?? 0),
      completionRatePercent:
        raw.mealAdherence?.completionRatePercent == null
          ? null
          : Number(raw.mealAdherence.completionRatePercent),
    },
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
  };
}

function pickNutrition(raw) {
  return {
    daysWithLogs: Number(raw?.daysWithLogs ?? 0),
    foodLogCount: Number(raw?.foodLogCount ?? 0),
    totalCalories: raw?.totalCalories == null ? null : Number(raw.totalCalories),
    averageCalories: raw?.averageCalories == null ? null : Number(raw.averageCalories),
    totalProteinG: raw?.totalProteinG == null ? null : Number(raw.totalProteinG),
    averageProteinG: raw?.averageProteinG == null ? null : Number(raw.averageProteinG),
    totalCarbsG: raw?.totalCarbsG == null ? null : Number(raw.totalCarbsG),
    averageCarbsG: raw?.averageCarbsG == null ? null : Number(raw.averageCarbsG),
    totalFatG: raw?.totalFatG == null ? null : Number(raw.totalFatG),
    averageFatG: raw?.averageFatG == null ? null : Number(raw.averageFatG),
    calorieTarget: raw?.calorieTarget == null ? null : Number(raw.calorieTarget),
    proteinTargetG: raw?.proteinTargetG == null ? null : Number(raw.proteinTargetG),
    carbTargetG: raw?.carbTargetG == null ? null : Number(raw.carbTargetG),
    fatTargetG: raw?.fatTargetG == null ? null : Number(raw.fatTargetG),
    hasIncompleteNutritionData: raw?.hasIncompleteNutritionData === true,
  };
}

function pickActivity(raw) {
  const mapPoint = (item) => ({
    activityDate: item.activityDate ?? '',
    activityType: item.activityType ?? '',
    source: item.source ?? null,
    durationMinutes: item.durationMinutes == null ? null : Number(item.durationMinutes),
    steps: item.steps == null ? null : Number(item.steps),
  });
  return {
    activityDayCount: Number(raw?.activityDayCount ?? 0),
    totalSteps: Number(raw?.totalSteps ?? 0),
    stepDayCount: Number(raw?.stepDayCount ?? 0),
    workoutCount: Number(raw?.workoutCount ?? 0),
    recentSteps: (raw?.recentSteps ?? []).map(mapPoint),
    recentWorkouts: (raw?.recentWorkouts ?? []).map(mapPoint),
    recentActivities: (raw?.recentActivities ?? []).map(mapPoint),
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

function pickTracking(raw) {
  if (!raw) {
    return {
      weightHistory: [],
      measurements: [],
      nutritionAssessments: [],
      bodyAssessments: [],
      nutrition: pickNutrition(null),
      nutritionByDay: [],
      water: {
        totalMl: 0,
        daysWithLogs: 0,
        averageMl: null,
        waterTargetMl: null,
        isEmpty: true,
      },
      waterByDay: [],
      activity: pickActivity(null),
      mealAdherence: pickAdherence(null),
      mealAdherenceByDay: [],
      notes: [],
    };
  }
  return {
    weightHistory: (raw.weightHistory ?? []).map((item) => ({
      recordedOn: item.recordedOn ?? '',
      weightKg: Number(item.weightKg ?? 0),
    })),
    measurements: (raw.measurements ?? []).map((item) => ({
      recordedOn: item.recordedOn ?? '',
      measurementName: item.measurementName ?? '',
      valueCm: Number(item.valueCm ?? 0),
    })),
    nutritionAssessments: (raw.nutritionAssessments ?? []).map((item) => ({
      assessmentId: item.assessmentId ?? '',
      assessedAt: item.assessedAt ?? null,
      estimatedBmi: item.estimatedBmi == null ? null : Number(item.estimatedBmi),
      calorieTarget: item.calorieTarget == null ? null : Number(item.calorieTarget),
      nutritionalDirection: item.nutritionalDirection ?? null,
    })),
    bodyAssessments: (raw.bodyAssessments ?? []).map((item) => ({
      bodyAssessmentId: item.bodyAssessmentId ?? '',
      createdAt: item.createdAt ?? null,
      estimateSummary: item.estimateSummary ?? null,
      isSimulated: item.isSimulated === true,
      photoRetentionStatus: item.photoRetentionStatus ?? 'NotApplicable',
      hasBodyPhotos: item.hasBodyPhotos === true,
      photoCount: Number(item.photoCount ?? 0),
    })),
    nutrition: pickNutrition(raw.nutrition),
    nutritionByDay: (raw.nutritionByDay ?? []).map((item) => ({
      date: item.date ?? '',
      foodLogCount: Number(item.foodLogCount ?? 0),
      calories: item.calories == null ? null : Number(item.calories),
      proteinG: item.proteinG == null ? null : Number(item.proteinG),
      carbsG: item.carbsG == null ? null : Number(item.carbsG),
      fatG: item.fatG == null ? null : Number(item.fatG),
    })),
    water: {
      totalMl: Number(raw.water?.totalMl ?? 0),
      daysWithLogs: Number(raw.water?.daysWithLogs ?? 0),
      averageMl: raw.water?.averageMl == null ? null : Number(raw.water.averageMl),
      waterTargetMl: raw.water?.waterTargetMl == null ? null : Number(raw.water.waterTargetMl),
      isEmpty: raw.water?.isEmpty === true
        || (raw.water?.isEmpty == null
          && Number(raw.water?.daysWithLogs ?? 0) === 0
          && Number(raw.water?.totalMl ?? 0) === 0),
    },
    waterByDay: (raw.waterByDay ?? []).map((item) => ({
      date: item.date ?? '',
      consumedMl: Number(item.consumedMl ?? 0),
      targetMl: item.targetMl == null ? null : Number(item.targetMl),
      remainingMl: item.remainingMl == null ? null : Number(item.remainingMl),
    })),
    activity: pickActivity(raw.activity),
    mealAdherence: pickAdherence(raw.mealAdherence),
    mealAdherenceByDay: (raw.mealAdherenceByDay ?? []).map((item) => ({
      planDate: item.planDate ?? '',
      completedSlots: Number(item.completedSlots ?? 0),
      skippedSlots: Number(item.skippedSlots ?? 0),
      plannedSlots: Number(item.plannedSlots ?? 0),
    })),
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
  };
}

function pickDetailed(raw) {
  if (!raw) return null;
  return {
    weightHistory: (raw.weightHistory ?? []).map((item) => ({
      recordedOn: item.recordedOn ?? '',
      weightKg: Number(item.weightKg ?? 0),
    })),
    measurements: (raw.measurements ?? []).map((item) => ({
      recordedOn: item.recordedOn ?? '',
      measurementName: item.measurementName ?? '',
      valueCm: Number(item.valueCm ?? 0),
    })),
    nutrition: pickNutrition(raw.nutrition),
    water: {
      totalMl: Number(raw.water?.totalMl ?? 0),
      daysWithLogs: Number(raw.water?.daysWithLogs ?? 0),
      averageMl: raw.water?.averageMl == null ? null : Number(raw.water.averageMl),
      waterTargetMl: raw.water?.waterTargetMl == null ? null : Number(raw.water.waterTargetMl),
      isEmpty: raw.water?.isEmpty === true,
    },
    activity: pickActivity(raw.activity),
    mealAdherence: pickAdherence(raw.mealAdherence),
    mealAdherenceByDay: (raw.mealAdherenceByDay ?? []).map((item) => ({
      planDate: item.planDate ?? '',
      completedSlots: Number(item.completedSlots ?? 0),
      skippedSlots: Number(item.skippedSlots ?? 0),
      plannedSlots: Number(item.plannedSlots ?? 0),
    })),
    goalProgress: {
      goal: raw.goalProgress?.goal ?? null,
      goalLabel: raw.goalProgress?.goalLabel ?? null,
      weightChangeKg: raw.goalProgress?.weightChangeKg == null ? null : Number(raw.goalProgress.weightChangeKg),
      interpretation: raw.goalProgress?.interpretation ?? null,
      hasEnoughData: raw.goalProgress?.hasEnoughData === true,
    },
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
  };
}

function pickAnalytics(raw) {
  if (!raw) return null;
  const tracking = pickTracking(raw.tracking);
  // Older payloads without Tracking still render Detailed history for Premium.
  const detailed = pickDetailed(raw.detailed);
  const resolvedTracking = raw.tracking
    ? tracking
    : detailed
      ? {
          ...pickTracking(null),
          weightHistory: detailed.weightHistory,
          measurements: detailed.measurements,
          nutrition: detailed.nutrition,
          water: detailed.water,
          activity: detailed.activity,
          mealAdherence: detailed.mealAdherence,
          mealAdherenceByDay: detailed.mealAdherenceByDay,
          notes: detailed.notes,
        }
      : tracking;

  return {
    access: pickAccess(raw.access),
    generatedAt: raw.generatedAt ?? null,
    timeZone: raw.timeZone ?? 'UTC',
    windowStart: raw.windowStart ?? null,
    windowEnd: raw.windowEnd ?? null,
    windowDays: Number(raw.windowDays ?? 7),
    supportedWindowDays: Array.isArray(raw.supportedWindowDays) && raw.supportedWindowDays.length
      ? raw.supportedWindowDays.map((value) => Number(value)).filter((value) => Number.isFinite(value))
      : PROGRESS_WINDOW_OPTIONS.map((item) => item.value),
    goal: raw.goal ?? null,
    goalLabel: raw.goalLabel ?? null,
    basic: pickBasic(raw.basic),
    tracking: resolvedTracking,
    detailed,
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
    upgradePrompt: raw.upgradePrompt ?? null,
    // FR-081: current and historical progress toward the goal (all tiers).
    goalProgress: pickGoalProgress(raw.goalProgress),
  };
}

function describeProgressState({ loading, error, analytics }) {
  if (loading) return 'loading';
  if (error) return 'error';
  if (!analytics) return 'empty';
  const basic = analytics.basic;
  const tracking = analytics.tracking;
  const hasSignal =
    basic.latestWeightKg != null
    || basic.latestAssessment != null
    || basic.trackingCounts.foodLogCount > 0
    || basic.trackingCounts.waterLogCount > 0
    || basic.trackingCounts.activityLogCount > 0
    || basic.trackingCounts.progressRecordCount > 0
    || basic.mealAdherence.totalSlots > 0
    || (tracking?.weightHistory?.length ?? 0) > 0
    || (tracking?.measurements?.length ?? 0) > 0
    || (tracking?.bodyAssessments?.length ?? 0) > 0
    || (tracking?.nutritionAssessments?.length ?? 0) > 0;
  if (!hasSignal) return 'empty';
  return analytics.access.isDetailed ? 'detailed' : 'basic';
}

function formatKg(value) {
  if (value == null || !Number.isFinite(Number(value))) return null;
  const number = Number(value);
  return `${number % 1 ? number.toFixed(1) : String(number)} kg`;
}

function formatPercent(value) {
  if (value == null || !Number.isFinite(Number(value))) return null;
  return `${Number(value)}%`;
}

function formatMl(value) {
  if (value == null || !Number.isFinite(Number(value))) return null;
  return `${Math.round(Number(value))} ml`;
}

function formatShortDateTime(value) {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return String(value);
  try {
    return date.toLocaleString(undefined, {
      year: 'numeric',
      month: 'short',
      day: 'numeric',
    });
  } catch {
    return String(value);
  }
}

function isArabicText(value) {
  return typeof value === 'string' && /[\u0600-\u06FF]/.test(value);
}

function weightBarWidths(history) {
  const points = Array.isArray(history) ? history : [];
  if (!points.length) return [];
  const weights = points.map((item) => Number(item.weightKg)).filter((value) => Number.isFinite(value));
  if (!weights.length) return [];
  const min = Math.min(...weights);
  const max = Math.max(...weights);
  const span = max - min || 1;
  return points.map((item) => {
    const weight = Number(item.weightKg);
    const ratio = Number.isFinite(weight) ? (weight - min) / span : 0;
    return {
      recordedOn: item.recordedOn,
      weightKg: weight,
      widthPercent: Math.max(12, Math.round(ratio * 100)),
    };
  });
}

function normalizeWindowDays(days) {
  const value = Number(days);
  if (!Number.isFinite(value) || value <= 0) return 7;
  if (PROGRESS_WINDOW_OPTIONS.some((item) => item.value === value)) return value;
  return Math.min(90, Math.max(1, Math.round(value)));
}

module.exports = {
  PROGRESS_WINDOW_OPTIONS,
  pickAccess,
  pickBasic,
  pickTracking,
  pickDetailed,
  pickAnalytics,
  describeProgressState,
  formatKg,
  formatPercent,
  formatMl,
  formatShortDateTime,
  isArabicText,
  weightBarWidths,
  normalizeWindowDays,
};
