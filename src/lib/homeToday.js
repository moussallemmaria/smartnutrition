// Home "Today" overview helpers. Pure functions so the screen logic is testable.
// Home summarizes; the tab bar is where the user goes to act. The only action on
// Home is the single next step below.

const GOAL_LABELS = Object.freeze({
  LoseWeight: 'Lose weight',
  MaintainWeight: 'Maintain weight',
  GainWeight: 'Gain weight',
  ImproveBodyComposition: 'Improve body composition',
});

function goalLabel(goal) {
  return GOAL_LABELS[goal] ?? null;
}

function formatToday(date = new Date()) {
  if (!(date instanceof Date) || Number.isNaN(date.getTime())) return '';
  return date.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'short' });
}

function toNumber(value) {
  const number = Number(value);
  return value == null || !Number.isFinite(number) ? null : number;
}

// Litres read better than four-digit millilitres on a small tile.
function toLitres(ml) {
  const value = toNumber(ml);
  return value === null ? null : Math.round(value / 100) / 10;
}

// Daily targets from the latest nutrition assessment. Null until one exists.
function buildTargets(assessment) {
  if (!assessment) return null;
  const tiles = [
    { key: 'calories', label: 'Calories', value: toNumber(assessment.calorieTarget), unit: 'kcal', digits: 0, tint: 'peach' },
    { key: 'protein', label: 'Protein', value: toNumber(assessment.proteinTargetG), unit: 'g', digits: 0, tint: 'lavender' },
    { key: 'carbs', label: 'Carbs', value: toNumber(assessment.carbTargetG), unit: 'g', digits: 0, tint: 'yellow' },
    { key: 'fat', label: 'Fat', value: toNumber(assessment.fatTargetG), unit: 'g', digits: 0, tint: 'green' },
    { key: 'water', label: 'Water', value: toLitres(assessment.waterTargetMl), unit: 'L', digits: 1, tint: 'blue' },
  ];
  return tiles.filter((tile) => tile.value !== null);
}

// One next action, chosen from the profile state and the FR-009 plan blockers.
// readiness is the shaped response of GET /api/account/nutrition-assessments/readiness,
// or null when it could not be loaded.
function pickNextStep({ hasProfile, readiness, hasPlan = false }) {
  if (!hasProfile) {
    return {
      key: 'setupProfile',
      icon: '👋',
      tint: 'yellow',
      title: 'Set up your profile',
      body: 'Your nutrition targets and meal plans are built from your profile.',
      actionLabel: 'Set up profile',
      href: '/profile/edit',
    };
  }

  if (!readiness) return null;

  const codes = new Set((readiness.planBlockers ?? []).map((blocker) => blocker.code));

  if (codes.has('ProfileIncomplete')) {
    return {
      key: 'completeProfile',
      icon: '📝',
      tint: 'yellow',
      title: 'Finish your profile',
      body: 'A few details are missing before your targets can be calculated.',
      actionLabel: 'Complete profile',
      href: '/profile/edit',
    };
  }

  if (codes.has('NoAssessment')) {
    return {
      key: 'getAssessment',
      icon: '🥗',
      tint: 'green',
      title: 'Get your nutrition assessment',
      body: 'See your daily calories, macros, and water target.',
      actionLabel: 'Calculate my targets',
      href: '/nutrition-assessment',
    };
  }

  if (codes.has('AssessmentOutdated')) {
    return {
      key: 'recalculate',
      icon: '🔄',
      tint: 'peach',
      title: 'Your profile changed',
      body: 'Recalculate so your targets match your current profile.',
      actionLabel: 'Review and recalculate',
      href: '/nutrition-assessment',
    };
  }

  if (codes.has('DietitianReviewRequired')) {
    return {
      key: 'dietitianReview',
      icon: '🩺',
      tint: 'pink',
      title: 'Waiting for a dietitian review',
      body: 'A dietitian needs to review your medical conditions before automatic meal plans are created.',
      actionLabel: null,
      href: null,
    };
  }

  // FR-082. The previous plan expired because the targets changed: say so, then offer the replacement.
  if (readiness.canGeneratePlan && !hasPlan && readiness.expiredPlan) {
    return {
      key: 'planExpired',
      icon: '📅',
      tint: 'lavender',
      title: 'Your previous meal plan has expired',
      body: readiness.expiredPlan.message,
      actionLabel: 'Generate new plan',
      href: '/plan',
    };
  }

  // With a plan in place, Home shows today's meals instead of a next step.
  if (readiness.canGeneratePlan && !hasPlan) {
    return {
      key: 'readyForPlan',
      icon: '✨',
      tint: 'lavender',
      title: "You're ready for your personal plan",
      body: 'Your profile and targets are up to date. Create a meal plan built around them.',
      actionLabel: 'Create my plan',
      href: '/plan',
    };
  }

  return null;
}

// Weight and goal at a glance. Progress records win over the profile weight
// when they exist, because they are the newer measurement.
function buildProgressSnapshot(sync) {
  const profile = sync?.profile ?? null;
  const latest = sync?.latestProgress ?? null;
  const latestWeight = toNumber(latest?.weightKg);
  const profileWeight = toNumber(profile?.weightKg);
  const weight = latestWeight ?? profileWeight;
  return {
    weightKg: weight,
    weightSource: latestWeight !== null ? 'progress' : profileWeight !== null ? 'profile' : null,
    recordedOn: latestWeight !== null ? latest.recordedOn ?? null : null,
    goal: goalLabel(profile?.goal),
  };
}

// ---- Modern "Today" dashboard (calm tiles) -------------------------------------------

const MEAL_LOOK = Object.freeze({
  Breakfast: { iconName: 'cafe-outline', icon: '🍳', tone: 'sand' },
  Lunch: { iconName: 'leaf-outline', icon: '🥗', tone: 'sage' },
  Dinner: { iconName: 'restaurant-outline', icon: '🍽️', tone: 'lavender' },
  Snack: { iconName: 'nutrition-outline', icon: '🍎', tone: 'blush' },
  Drink: { iconName: 'water-outline', icon: '🥤', tone: 'mist' },
});

const MAX_GLASSES = 8;

function round(value) {
  return Math.round(Number(value) || 0);
}

function chosenOption(slot) {
  if (!slot?.selectedMealId) return null;
  return (slot.options ?? []).find((option) => option.mealId === slot.selectedMealId) ?? null;
}

// What Home shows about one meal of today's plan.
function describeTodayMeal(slot) {
  const look = MEAL_LOOK[slot?.slotType] ?? { iconName: 'restaurant-outline', icon: '🍴', tone: 'sand' };
  const base = {
    slotId: slot?.slotId ?? null,
    label: slot?.slotType ?? 'Meal',
    icon: look.icon,
    iconName: look.iconName,
    tone: look.tone,
  };
  const chosen = chosenOption(slot);
  // The chosen dish, for the next-meal card (name, kcal and P/C/F chips).
  base.dish = chosen
    ? {
        name: chosen.name,
        calories: round(chosen.calories),
        proteinG: round(chosen.proteinG),
        carbsG: round(chosen.carbsG),
        fatG: round(chosen.fatG),
      }
    : null;
  if (slot?.status === 'Completed') {
    return {
      ...base,
      state: 'done',
      subtitle: chosen ? `${chosen.name} · ${round(chosen.calories)} kcal` : 'Done',
    };
  }
  if (slot?.status === 'Skipped') return { ...base, state: 'skipped', subtitle: 'Skipped' };
  if (slot?.preparationMode === 'Restaurant') return { ...base, state: 'ordering', subtitle: 'Ordering out' };
  if (chosen) return { ...base, state: 'chosen', subtitle: `${chosen.name} · ${round(chosen.calories)} kcal` };
  const count = (slot?.options ?? []).length;
  return {
    ...base,
    state: 'pending',
    subtitle: count ? `${count} option${count === 1 ? '' : 's'} to choose from` : 'No options yet',
  };
}

// The Today summary: calories eaten and remaining (completed meals only), macro
// progress against the assessment targets, today's meals, and water glasses.
function buildTodaySummary(day, assessment) {
  const target = {
    calories: round(assessment?.calorieTarget),
    protein: round(assessment?.proteinTargetG),
    carbs: round(assessment?.carbTargetG),
    fat: round(assessment?.fatTargetG),
  };
  const eaten = { calories: 0, protein: 0, carbs: 0, fat: 0 };
  for (const slot of day?.slots ?? []) {
    if (slot?.status !== 'Completed') continue;
    const option = chosenOption(slot);
    if (!option) continue;
    eaten.calories += Number(option.calories) || 0;
    eaten.protein += Number(option.proteinG) || 0;
    eaten.carbs += Number(option.carbsG) || 0;
    eaten.fat += Number(option.fatG) || 0;
  }

  const water = day?.water ?? null;
  const total = Math.min(MAX_GLASSES, Number(water?.totalCount) || 0);
  const filled = Math.min(total, Number(water?.completedCount) || 0);

  return {
    hasTargets: target.calories > 0,
    calories: {
      target: target.calories,
      eaten: round(eaten.calories),
      remaining: Math.max(0, target.calories - round(eaten.calories)),
      percent: target.calories > 0 ? Math.min(100, Math.round((eaten.calories / target.calories) * 100)) : 0,
    },
    macros: [
      { key: 'carbs', label: 'Carbs', eaten: round(eaten.carbs), target: target.carbs, tone: 'lavender' },
      { key: 'protein', label: 'Protein', eaten: round(eaten.protein), target: target.protein, tone: 'blush' },
      { key: 'fat', label: 'Fat', eaten: round(eaten.fat), target: target.fat, tone: 'sand' },
    ],
    isFreeDay: Boolean(day?.isFlexibleDay),
    meals: (day?.slots ?? []).map(describeTodayMeal),
    water: water && (water.targetMl > 0 || total > 0)
      ? {
          consumedL: Math.round((Number(water.consumedMl) || 0) / 10) / 100,
          targetL: Math.round((Number(water.targetMl) || 0) / 10) / 100,
          filled,
          total,
        }
      : null,
  };
}

// The rest of the app, in the side menu opened from Home (replaces the old "More" grid).
const MENU_SECTIONS = Object.freeze([
  {
    key: 'food',
    title: 'Plan & food',
    links: [
      { key: 'plan', iconName: 'restaurant-outline', label: 'Meal plan', tone: 'sage', href: '/plan' },
      { key: 'photo', iconName: 'camera-outline', label: 'Food photo', tone: 'blush', href: '/food-photo' },
      { key: 'grocery', iconName: 'cart-outline', label: 'Grocery list', tone: 'sage', href: '/grocery' },
      { key: 'restaurants', iconName: 'storefront-outline', label: 'Restaurants', tone: 'sand', href: '/restaurants' },
      { key: 'budget', iconName: 'wallet-outline', label: 'Budget', tone: 'mist', href: '/budget' },
      { key: 'favorites', iconName: 'heart-outline', label: 'Favorites', tone: 'blush', href: '/favorites' },
    ],
  },
  {
    key: 'track',
    title: 'Track',
    links: [
      { key: 'water', iconName: 'water-outline', label: 'Water reminders', tone: 'mist', href: '/water-reminders' },
      { key: 'activity', iconName: 'walk-outline', label: 'Activity', tone: 'sage', href: '/activity-tracking' },
      { key: 'workout', iconName: 'barbell-outline', label: 'Workouts', tone: 'sand', href: '/workout-tracking' },
    ],
  },
  {
    key: 'insights',
    title: 'Insights',
    links: [
      { key: 'progress', iconName: 'trending-up-outline', label: 'Progress', tone: 'sage', href: '/progress' },
      // 2026-12-15: every progress chart and section, moved off the one-screen Progress page.
      { key: 'progressDetails', iconName: 'list-outline', label: 'Progress details', tone: 'mist', href: '/progress/details' },
      { key: 'weekly', iconName: 'calendar-outline', label: 'Weekly report', tone: 'lavender', href: '/weekly-report' },
    ],
  },
  {
    key: 'care',
    title: 'Care',
    links: [
      { key: 'dietitians', iconName: 'medkit-outline', label: 'Dietitians', tone: 'mist', href: '/dietitians' },
      { key: 'appointments', iconName: 'calendar-outline', label: 'My appointments', tone: 'sage', href: '/appointments' },
      { key: 'clients', iconName: 'people-outline', label: 'My clients', tone: 'lavender', href: '/clients' },
      { key: 'availability', iconName: 'time-outline', label: 'My availability', tone: 'sand', href: '/availability' },
    ],
  },
  {
    key: 'help',
    title: 'Help',
    links: [
      { key: 'assistant', iconName: 'chatbubble-ellipses-outline', label: 'Ask AI', tone: 'lavender', href: '/assistant' },
      // Moved here from Profile (2026-12-08): replays the five introduction cards.
      { key: 'intro', iconName: 'sparkles-outline', label: 'Replay App Introduction', tone: 'sand', href: '/app-introduction?mode=replay' },
    ],
  },
]);

// "maria" -> "Maria" for the greeting; the saved name itself is not changed.
function displayFirstName(name) {
  const first = String(name ?? '').trim().split(/\s+/)[0];
  if (!first) return null;
  return first.charAt(0).toLocaleUpperCase() + first.slice(1);
}

// The next glass to drink today (lowest planned glass), or null.
function nextWaterGlass(water) {
  const planned = (water?.intakes ?? [])
    .filter((intake) => intake?.scheduledWaterId && intake.status !== 'Completed')
    .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0));
  return planned[0] ?? null;
}

// Home's small water reminder. Null when today has no water schedule.
function describeWaterReminder(water) {
  const total = Number(water?.totalCount) || 0;
  if (!water || total <= 0) return null;
  const done = Math.min(total, Number(water.completedCount) || 0);
  const remainingMl = Math.max(0, Number(water.remainingMl) || 0);
  const next = nextWaterGlass(water);
  if (done >= total || !next) {
    return { done: true, title: 'Water goal reached', subtitle: `${done} of ${total} glasses today`, next: null };
  }
  const toGo = remainingMl > 0 ? ` · ${Math.round(remainingMl / 100) / 10} L to go` : '';
  return { done: false, title: 'Time for a glass of water', subtitle: `${done} of ${total} glasses${toGo}`, next };
}

// Home greeting by time of day: before noon, before 6 pm, then evening.
function greetingFor(date = new Date()) {
  const hour = date instanceof Date && !Number.isNaN(date.getTime()) ? date.getHours() : 12;
  if (hour < 12) return 'Good morning';
  if (hour < 18) return 'Good afternoon';
  return 'Good evening';
}

// The first meal of today that is not done or skipped yet.
function pickNextMeal(meals) {
  return (meals ?? []).find((meal) => meal.state !== 'done' && meal.state !== 'skipped') ?? null;
}

function countMealsDone(meals) {
  return (meals ?? []).filter((meal) => meal.state === 'done').length;
}

// FR-054 (changed 2026-12-08): an ended planning period no longer locks the app.
// Home shows this reminder instead, with a button to the planning review.
function formatEndDate(iso) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(iso ?? ''));
  if (!match) return null;
  const date = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
  return date.toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
}

function describeRenewReminder(review) {
  if (!review?.mainAppLocked && !review?.reviewRequired) return null;
  const ended = formatEndDate(review.previousPlanEndDate);
  if (review.questionnaireCompleted && review.canGenerate) {
    return {
      title: 'Your next plan is ready to create',
      body: 'Thanks for answering. Create your next meal plan to keep going.',
      actionLabel: 'Create',
      href: '/planning-review',
    };
  }
  return {
    title: 'Time to renew your meal plan',
    body: `${ended ? `Your plan ended on ${ended}. ` : 'Your planning period has ended. '}Answer a few questions for your next plan.`,
    actionLabel: 'Renew',
    href: '/planning-review',
  };
}

module.exports = {
  greetingFor,
  describeRenewReminder,
  MENU_SECTIONS,
  displayFirstName,
  nextWaterGlass,
  describeWaterReminder,
  pickNextMeal,
  countMealsDone,
  describeTodayMeal,
  buildTodaySummary,
  goalLabel,
  formatToday,
  buildTargets,
  pickNextStep,
  buildProgressSnapshot,
};
