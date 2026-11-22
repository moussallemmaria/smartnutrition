// FR-029 Progress Analytics UI helpers.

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
    nutrition: {
      daysWithLogs: Number(raw.nutrition?.daysWithLogs ?? 0),
      foodLogCount: Number(raw.nutrition?.foodLogCount ?? 0),
      totalCalories: raw.nutrition?.totalCalories == null ? null : Number(raw.nutrition.totalCalories),
      averageCalories: raw.nutrition?.averageCalories == null ? null : Number(raw.nutrition.averageCalories),
      totalProteinG: raw.nutrition?.totalProteinG == null ? null : Number(raw.nutrition.totalProteinG),
      averageProteinG: raw.nutrition?.averageProteinG == null ? null : Number(raw.nutrition.averageProteinG),
      totalCarbsG: raw.nutrition?.totalCarbsG == null ? null : Number(raw.nutrition.totalCarbsG),
      averageCarbsG: raw.nutrition?.averageCarbsG == null ? null : Number(raw.nutrition.averageCarbsG),
      totalFatG: raw.nutrition?.totalFatG == null ? null : Number(raw.nutrition.totalFatG),
      averageFatG: raw.nutrition?.averageFatG == null ? null : Number(raw.nutrition.averageFatG),
      calorieTarget: raw.nutrition?.calorieTarget == null ? null : Number(raw.nutrition.calorieTarget),
      proteinTargetG: raw.nutrition?.proteinTargetG == null ? null : Number(raw.nutrition.proteinTargetG),
      carbTargetG: raw.nutrition?.carbTargetG == null ? null : Number(raw.nutrition.carbTargetG),
      fatTargetG: raw.nutrition?.fatTargetG == null ? null : Number(raw.nutrition.fatTargetG),
      hasIncompleteNutritionData: raw.nutrition?.hasIncompleteNutritionData === true,
    },
    water: {
      totalMl: Number(raw.water?.totalMl ?? 0),
      daysWithLogs: Number(raw.water?.daysWithLogs ?? 0),
      averageMl: raw.water?.averageMl == null ? null : Number(raw.water.averageMl),
      waterTargetMl: raw.water?.waterTargetMl == null ? null : Number(raw.water.waterTargetMl),
    },
    activity: {
      activityDayCount: Number(raw.activity?.activityDayCount ?? 0),
      totalSteps: Number(raw.activity?.totalSteps ?? 0),
      workoutCount: Number(raw.activity?.workoutCount ?? 0),
      recentActivities: (raw.activity?.recentActivities ?? []).map((item) => ({
        activityDate: item.activityDate ?? '',
        activityType: item.activityType ?? '',
        source: item.source ?? null,
        durationMinutes: item.durationMinutes == null ? null : Number(item.durationMinutes),
        steps: item.steps == null ? null : Number(item.steps),
      })),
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
  return {
    access: pickAccess(raw.access),
    generatedAt: raw.generatedAt ?? null,
    timeZone: raw.timeZone ?? 'UTC',
    windowStart: raw.windowStart ?? null,
    windowEnd: raw.windowEnd ?? null,
    windowDays: Number(raw.windowDays ?? 7),
    goal: raw.goal ?? null,
    goalLabel: raw.goalLabel ?? null,
    basic: pickBasic(raw.basic),
    detailed: pickDetailed(raw.detailed),
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
    upgradePrompt: raw.upgradePrompt ?? null,
  };
}

function describeProgressState({ loading, error, analytics }) {
  if (loading) return 'loading';
  if (error) return 'error';
  if (!analytics) return 'empty';
  const basic = analytics.basic;
  const hasSignal =
    basic.latestWeightKg != null
    || basic.latestAssessment != null
    || basic.trackingCounts.foodLogCount > 0
    || basic.trackingCounts.waterLogCount > 0
    || basic.trackingCounts.activityLogCount > 0
    || basic.trackingCounts.progressRecordCount > 0
    || basic.mealAdherence.totalSlots > 0;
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

module.exports = {
  pickAccess,
  pickBasic,
  pickDetailed,
  pickAnalytics,
  describeProgressState,
  formatKg,
  formatPercent,
  formatMl,
  isArabicText,
  weightBarWidths,
};
