const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  PROGRESS_WINDOW_OPTIONS,
  pickAccess,
  pickAnalytics,
  describeProgressState,
  formatKg,
  formatPercent,
  formatMl,
  isArabicText,
  normalizeWindowDays,
  weightBarWidths,
} = require('./progressUi');

test('pickAccess defaults to Free Basic', () => {
  const access = pickAccess(null);
  assert.equal(access.accessMode, 'Basic');
  assert.equal(access.isDetailed, false);
});

test('pickAnalytics maps basic Free snapshot without inventing detailed sections', () => {
  const analytics = pickAnalytics({
    access: { planCode: 'Free', isPremium: false, accessMode: 'Basic', isDetailed: false },
    windowDays: 7,
    windowStart: '2026-11-14',
    windowEnd: '2026-11-20',
    timeZone: 'Asia/Beirut',
    goal: 'LoseWeight',
    goalLabel: 'Lose weight',
    basic: {
      latestWeightKg: 70,
      weightSource: 'progress',
      weightRecordedOn: '2026-11-18',
      trackingCounts: { foodLogCount: 2, waterLogCount: 1, activityLogCount: 0, progressRecordCount: 1 },
      mealAdherence: {
        completedSlots: 3,
        skippedSlots: 1,
        plannedSlots: 0,
        totalSlots: 4,
        completionRatePercent: 75,
      },
      notes: ['No activity logs'],
    },
    detailed: null,
    notes: ['Free Basic'],
    upgradePrompt: 'Upgrade',
  });

  assert.equal(analytics.access.isDetailed, false);
  assert.equal(analytics.detailed, null);
  assert.equal(analytics.basic.latestWeightKg, 70);
  assert.equal(formatKg(analytics.basic.latestWeightKg), '70 kg');
  assert.equal(formatPercent(analytics.basic.mealAdherence.completionRatePercent), '75%');
  assert.equal(describeProgressState({ analytics }), 'basic');
});

test('pickAnalytics maps Premium Detailed nutrition activity and Arabic notes', () => {
  const analytics = pickAnalytics({
    access: { planCode: 'Premium', isPremium: true, accessMode: 'Detailed', isDetailed: true },
    windowDays: 7,
    basic: {
      latestWeightKg: 68.5,
      trackingCounts: { foodLogCount: 4, waterLogCount: 3, activityLogCount: 2, progressRecordCount: 2 },
      mealAdherence: { completedSlots: 5, skippedSlots: 0, plannedSlots: 1, totalSlots: 6, completionRatePercent: 83.3 },
      notes: [],
    },
    detailed: {
      weightHistory: [
        { recordedOn: '2026-11-10', weightKg: 70 },
        { recordedOn: '2026-11-18', weightKg: 68.5 },
      ],
      measurements: [{ recordedOn: '2026-11-18', measurementName: 'Waist', valueCm: 80 }],
      nutrition: {
        daysWithLogs: 2,
        foodLogCount: 4,
        averageCalories: 1800,
        averageProteinG: 110,
        hasIncompleteNutritionData: false,
      },
      water: { totalMl: 3000, daysWithLogs: 3, averageMl: 1000, waterTargetMl: 2500 },
      activity: {
        activityDayCount: 2,
        totalSteps: 9000,
        workoutCount: 1,
        recentActivities: [{ activityDate: '2026-11-18', activityType: 'Cardio', durationMinutes: 30, steps: 4000 }],
      },
      mealAdherence: { completedSlots: 5, skippedSlots: 0, plannedSlots: 1, totalSlots: 6, completionRatePercent: 83.3 },
      mealAdherenceByDay: [{ planDate: '2026-11-18', completedSlots: 3, skippedSlots: 0, plannedSlots: 0 }],
      goalProgress: {
        goal: 'LoseWeight',
        goalLabel: 'Lose weight',
        weightChangeKg: -1.5,
        interpretation: 'انخفاض الوزن',
        hasEnoughData: true,
      },
      notes: [],
    },
    notes: [],
  });

  assert.equal(describeProgressState({ analytics }), 'detailed');
  assert.equal(analytics.detailed.nutrition.averageCalories, 1800);
  assert.equal(formatMl(analytics.detailed.water.totalMl), '3000 ml');
  assert.equal(isArabicText(analytics.detailed.goalProgress.interpretation), true);
  const bars = weightBarWidths(analytics.detailed.weightHistory);
  assert.equal(bars.length, 2);
  assert.ok(bars[1].widthPercent >= bars[0].widthPercent || bars[0].weightKg >= bars[1].weightKg);
});

test('empty loading and error states', () => {
  assert.equal(describeProgressState({ loading: true }), 'loading');
  assert.equal(describeProgressState({ error: { title: 'x' } }), 'error');
  assert.equal(
    describeProgressState({
      analytics: pickAnalytics({
        access: { isDetailed: false },
        basic: {
          trackingCounts: { foodLogCount: 0, waterLogCount: 0, activityLogCount: 0, progressRecordCount: 0 },
          mealAdherence: { completedSlots: 0, skippedSlots: 0, plannedSlots: 0, totalSlots: 0 },
          notes: [],
        },
        notes: [],
      }),
    }),
    'empty',
  );
  assert.equal(formatKg(null), null);
  assert.equal(weightBarWidths([]).length, 0);
});

test('FR-049 tracking maps steps workouts water and window options', () => {
  const analytics = pickAnalytics({
    access: { planCode: 'Free', isPremium: false, accessMode: 'Basic', isDetailed: false },
    windowDays: 30,
    supportedWindowDays: [7, 30, 90],
    basic: {
      latestWeightKg: 70,
      trackingCounts: { foodLogCount: 1, waterLogCount: 1, activityLogCount: 2, progressRecordCount: 1 },
      mealAdherence: { completedSlots: 1, skippedSlots: 0, plannedSlots: 0, totalSlots: 1, completionRatePercent: 100 },
      notes: [],
    },
    tracking: {
      weightHistory: [{ recordedOn: '2026-12-01', weightKg: 70 }],
      measurements: [{ recordedOn: '2026-12-01', measurementName: 'Waist', valueCm: 78 }],
      nutritionAssessments: [{ assessmentId: 'a1', assessedAt: '2026-12-01T10:00:00Z', calorieTarget: 1800 }],
      bodyAssessments: [{
        bodyAssessmentId: 'b1',
        createdAt: '2026-12-01T12:00:00Z',
        estimateSummary: 'SIMULATED summary',
        isSimulated: true,
        photoRetentionStatus: 'Retained',
        hasBodyPhotos: true,
        photoCount: 2,
      }],
      nutrition: { foodLogCount: 1, daysWithLogs: 1, totalCalories: 500, hasIncompleteNutritionData: false },
      nutritionByDay: [{ date: '2026-12-01', foodLogCount: 1, calories: 500, proteinG: 40, carbsG: 50, fatG: 12 }],
      water: { totalMl: 750, daysWithLogs: 1, averageMl: 750, waterTargetMl: 2500, isEmpty: false },
      waterByDay: [{ date: '2026-12-01', consumedMl: 750, targetMl: 2500, remainingMl: 1750 }],
      activity: {
        activityDayCount: 1,
        totalSteps: 5000,
        stepDayCount: 1,
        workoutCount: 1,
        recentSteps: [{ activityDate: '2026-12-01', activityType: 'Steps', source: 'Phone', steps: 5000 }],
        recentWorkouts: [{ activityDate: '2026-12-01', activityType: 'Cardio', source: 'Manual' }],
        recentActivities: [],
      },
      mealAdherence: { completedSlots: 1, skippedSlots: 0, plannedSlots: 0, totalSlots: 1, completionRatePercent: 100 },
      mealAdherenceByDay: [{ planDate: '2026-12-01', completedSlots: 1, skippedSlots: 0, plannedSlots: 0 }],
      notes: [],
    },
    detailed: null,
    notes: [],
  });

  assert.equal(analytics.windowDays, 30);
  assert.deepEqual(analytics.supportedWindowDays, [7, 30, 90]);
  assert.equal(analytics.tracking.activity.totalSteps, 5000);
  assert.equal(analytics.tracking.activity.workoutCount, 1);
  assert.equal(analytics.tracking.water.isEmpty, false);
  assert.equal(analytics.tracking.waterByDay[0].remainingMl, 1750);
  assert.equal(analytics.tracking.nutritionByDay[0].calories, 500);
  assert.equal(analytics.tracking.bodyAssessments[0].isSimulated, true);
  assert.equal(normalizeWindowDays(30), 30);
  assert.equal(normalizeWindowDays(999), 90);
  assert.deepEqual(PROGRESS_WINDOW_OPTIONS.map((item) => item.value), [7, 30, 90]);
  assert.equal(describeProgressState({ analytics }), 'basic');
});

test('FR-049 progress screen wires range chips and tracking sections', () => {
  // 2026-12-15: the progress sections and charts moved to their own page (progress/details.js).
  const screen = ['index.js', 'details.js']
    .map((file) => fs.readFileSync(path.join(__dirname, '../app/progress', file), 'utf8'))
    .join('\n');
  assert.match(screen, /PROGRESS_WINDOW_OPTIONS/);
  assert.match(screen, /tracking\.weightHistory|tracking\?\.weightHistory|Weight and body measurements/);
  assert.match(screen, /Body assessment history/);
  assert.match(screen, /Meal adherence/);
  assert.match(screen, /Nutrition intake/);
  assert.match(screen, /Water intake/);
  assert.match(screen, /activity-tracking/);
  assert.match(screen, /workout-tracking/);
  assert.match(screen, /normalizeWindowDays/);
  assert.doesNotMatch(screen, /fabricat|invent calories/i);
});
