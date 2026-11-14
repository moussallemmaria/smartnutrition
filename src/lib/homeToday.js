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

module.exports = {
  goalLabel,
  formatToday,
  buildTargets,
  pickNextStep,
  buildProgressSnapshot,
};
