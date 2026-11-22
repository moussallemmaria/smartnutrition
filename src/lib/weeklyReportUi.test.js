const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickReport,
  pickList,
  describeWeeklyReportState,
  formatKg,
  formatMl,
  formatPercent,
  isArabicText,
} = require('./weeklyReportUi');

test('pickAccess defaults to Unavailable Free', () => {
  assert.deepEqual(pickAccess(null), {
    planCode: 'Free',
    isPremium: false,
    accessMode: 'Unavailable',
    isAvailable: false,
  });
  assert.equal(pickAccess({ planCode: 'Premium', isPremium: true, accessMode: 'Included', isAvailable: true }).isAvailable, true);
});

test('pickReport maps weekly payload without inventing nutrition', () => {
  const report = pickReport({
    access: { planCode: 'Premium', isPremium: true, accessMode: 'Included', isAvailable: true },
    reportId: 'r1',
    weekStartDate: '2026-11-09',
    weekEndDate: '2026-11-15',
    isCompletedWeek: true,
    timeZone: 'Asia/Beirut',
    goalLabel: 'Lose weight',
    nutrition: {
      daysWithFoodLogs: 1,
      foodLogCount: 1,
      totalCalories: 500,
      averageCaloriesOnLoggedDays: 500,
      hasIncompleteNutritionData: false,
    },
    mealAdherence: { completedSlots: 1, skippedSlots: 0, plannedSlots: 1, totalSlots: 2, completionRatePercent: 50 },
    water: { totalMl: 800, daysWithLogs: 1, averageMlOnLoggedDays: 800 },
    activity: { activityDayCount: 1, totalSteps: 2000, workoutCount: 1, activities: [] },
    progress: { startWeightKg: 74, endWeightKg: 73, weightChangeKg: -1, progressRecordCount: 2, interpretation: 'down' },
    days: [{ date: '2026-11-10', hasFoodLogs: true, calories: 500, completedSlots: 1, skippedSlots: 0, plannedSlots: 0 }],
    summary: 'Week summary',
    notes: ['Missing days are not treated as zero intake.'],
  });

  assert.equal(report.weekStartDate, '2026-11-09');
  assert.equal(report.nutrition.totalCalories, 500);
  assert.equal(report.mealAdherence.completionRatePercent, 50);
  assert.equal(report.days.length, 1);
  assert.equal(pickReport(null), null);
});

test('describeWeeklyReportState covers loading error premium empty ready', () => {
  assert.equal(describeWeeklyReportState({ loading: true }), 'loading');
  assert.equal(describeWeeklyReportState({ error: { title: 'x' } }), 'error');
  assert.equal(describeWeeklyReportState({ accessDenied: true }), 'premium');
  assert.equal(describeWeeklyReportState({ report: null }), 'empty');
  assert.equal(
    describeWeeklyReportState({
      report: pickReport({
        nutrition: { foodLogCount: 0, daysWithFoodLogs: 0, hasIncompleteNutritionData: true },
        mealAdherence: { totalSlots: 0 },
        water: { daysWithLogs: 0, totalMl: 0 },
        activity: { activityDayCount: 0, totalSteps: 0, workoutCount: 0, activities: [] },
        progress: { progressRecordCount: 0 },
        days: [],
        notes: [],
      }),
    }),
    'empty',
  );
  assert.equal(
    describeWeeklyReportState({
      report: pickReport({
        nutrition: { foodLogCount: 2, daysWithFoodLogs: 1, totalCalories: 400, hasIncompleteNutritionData: false },
        mealAdherence: { totalSlots: 1, completedSlots: 1, skippedSlots: 0, plannedSlots: 0 },
        water: { daysWithLogs: 0, totalMl: 0 },
        activity: { activityDayCount: 0, totalSteps: 0, workoutCount: 0, activities: [] },
        progress: { progressRecordCount: 0 },
        days: [],
        notes: [],
      }),
    }),
    'ready',
  );
});

test('formatters and Arabic detection', () => {
  assert.equal(formatKg(72.5), '72.5 kg');
  assert.equal(formatMl(500), '500 ml');
  assert.equal(formatPercent(33.3), '33.3%');
  assert.equal(isArabicText('تقرير أسبوعي'), true);
  assert.equal(isArabicText('Weekly report'), false);
});

test('pickList maps history items', () => {
  const list = pickList({
    access: { planCode: 'Premium', isPremium: true, accessMode: 'Included', isAvailable: true },
    items: [{ reportId: 'a', weekStartDate: '2026-11-09', weekEndDate: '2026-11-15', summary: 's', createdAt: '2026-11-16' }],
  });
  assert.equal(list.items.length, 1);
  assert.equal(list.items[0].weekStartDate, '2026-11-09');
});
