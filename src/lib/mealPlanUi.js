// FR-010 to FR-014 meal plan helpers. Pure functions so the screen logic is testable.

const SLOT_LABELS = Object.freeze({
  Breakfast: 'Breakfast',
  Lunch: 'Lunch',
  Dinner: 'Dinner',
  Snack: 'Snack',
  Drink: 'Drink',
});

const SLOT_ICONS = Object.freeze({
  Breakfast: '🍳',
  Lunch: '🥗',
  Dinner: '🍽️',
  Snack: '🍎',
  Drink: '🥤',
});

function toNumber(value) {
  const number = Number(value);
  return value == null || !Number.isFinite(number) ? null : number;
}

function pickOption(raw) {
  return {
    mealId: raw?.mealId ?? null,
    rank: raw?.rank ?? 0,
    name: raw?.name ?? '',
    calories: toNumber(raw?.calories),
    proteinG: toNumber(raw?.proteinG),
    carbsG: toNumber(raw?.carbsG),
    fatG: toNumber(raw?.fatG),
    servingSize: raw?.servingSize ?? null,
    cuisines: raw?.cuisines ?? [],
    // FR-031. Reflects server-owned favorite state for this catalog meal.
    isFavorite: Boolean(raw?.isFavorite),
    // FR-032. True when the catalog meal has enough ingredients and passes restrictions.
    hasRecipe: Boolean(raw?.hasRecipe),
  };
}

function pickSlot(raw) {
  if (!raw) return null;
  return {
    slotId: raw.slotId ?? null,
    slotType: raw.slotType ?? '',
    status: raw.status ?? 'Planned',
    selectedMealId: raw.selectedMealId ?? null,
    options: (raw.options ?? []).map(pickOption),
    preparationMode: raw.preparationMode === 'Restaurant' ? 'Restaurant' : 'Home',
  };
}

// FR-034. Cook a meal at home, or order it from a restaurant.
const PREPARATION_MODES = Object.freeze([
  // 2026-12-08: line icons (Ionicons) instead of emojis.
  { value: 'Home', label: 'Cook at home', iconName: 'home-outline' },
  { value: 'Restaurant', label: 'Order out', iconName: 'storefront-outline' },
]);

function isRestaurantSlot(slot) {
  return slot?.preparationMode === 'Restaurant';
}

// FR-016 / BR-009 / BR-010. Today's meal-change allowance.
function pickSwapStatus(raw) {
  return {
    freeSwapAvailable: raw?.freeSwapAvailable ?? true,
    swapsToday: raw?.swapsToday ?? 0,
    hasUnlimitedSwaps: raw?.hasUnlimitedSwaps ?? false,
    // FR-022. Meals on upcoming days other than today.
    canEditOtherDays: raw?.canEditOtherDays ?? false,
    // The user's local date as the server sees it (yyyy-mm-dd).
    today: raw?.today ?? null,
    planCode: raw?.planCode ?? 'Free',
  };
}

// Where a plan day sits relative to today: 'past', 'today', or 'future'.
function dayRelation(dayIso, todayIso) {
  if (!dayIso || !todayIso || dayIso === todayIso) return 'today';
  return dayIso < todayIso ? 'past' : 'future';
}

function pickSelection(raw) {
  return {
    slot: pickSlot(raw?.slot),
    swapStatus: pickSwapStatus(raw?.swapStatus),
  };
}

function canSwap(status) {
  return Boolean(status?.freeSwapAvailable || status?.hasUnlimitedSwaps);
}

function describeSwapStatus(status) {
  if (status?.hasUnlimitedSwaps) return 'Premium: change meals on any day, as often as you like';
  if (status?.freeSwapAvailable) return '1 free meal change left today';
  return "Today's free meal change is used";
}

// FR-017 / FR-083. The server refused new options because today's free change is used (HTTP 402). The server's
// own message still says Premium can't be bought in the app, so the app words it and offers the Premium screen.
// Only wording and a link: the change itself stays refused until the server reports Premium.
const MEAL_CHANGE_PREMIUM_ROUTE = '/profile/subscription';
function describeMealChangeLimit(slotType) {
  const meal = (SLOT_LABELS[slotType] ?? slotType ?? 'this meal').toLowerCase();
  return {
    kind: 'warning',
    title: `You've used today's free meal change. New options for your ${meal} today need Premium. You can get new options for free tomorrow.`,
    subscriptionRequired: true,
    premiumAction: { title: 'Get Premium', route: MEAL_CHANGE_PREMIUM_ROUTE },
  };
}

// FR-015 / FR-017. What the dialog says before a meal's options are replaced.
// Choosing among the current options is always free and never asks.
function describeNewOptionsPrompt(status, slotType, relation = 'today') {
  const meal = (SLOT_LABELS[slotType] ?? slotType ?? 'this meal').toLowerCase();
  // FR-022 / BR-011. Other days of the plan are Premium.
  if (relation === 'future' && !status?.canEditOtherDays) {
    return {
      allowed: false,
      title: 'Premium feature',
      body: `Changing your ${meal} on another day of your plan needs Premium. You can still use today's free meal change for today's meals. You can get Premium in Profile → Premium.`,
    };
  }
  if (!canSwap(status)) {
    return {
      allowed: false,
      title: 'Free change already used',
      body: `You've used today's free meal change. New options for your ${meal} today need a Premium subscription. You can get new options for free tomorrow. You can get Premium in Profile → Premium.`,
    };
  }
  const replaced = `Your current ${meal} options will be replaced with new ones that still fit your restrictions, and you'll choose again.`;
  return {
    allowed: true,
    title: `Show new ${meal} options?`,
    body: status.hasUnlimitedSwaps
      ? `${replaced} Your Premium plan includes unlimited meal changes.`
      : `${replaced} This uses your one free meal change for today.`,
  };
}

function pickPlan(raw) {
  if (!raw) return null;
  const { pickDayWater } = require('./waterTrackingUi');
  const targets = raw.targets ?? {};
  return {
    swapStatus: pickSwapStatus(raw.swapStatus),
    planId: raw.planId ?? null,
    startDate: raw.startDate ?? null,
    endDate: raw.endDate ?? null,
    status: raw.status ?? '',
    adaptationLevel: raw.adaptationLevel ?? 'Basic',
    // FR-039. A medical condition awaits dietitian review: no new automatic suggestions.
    requiresDietitianConsultation: raw.requiresDietitianConsultation === true,
    targets: {
      calorieTarget: toNumber(targets.calorieTarget),
      proteinTargetG: toNumber(targets.proteinTargetG),
      carbTargetG: toNumber(targets.carbTargetG),
      fatTargetG: toNumber(targets.fatTargetG),
      waterTargetMl: toNumber(targets.waterTargetMl),
    },
    days: (raw.days ?? []).map((day) => ({
      planDayId: day.planDayId ?? null,
      date: day.date ?? null,
      waterTargetMl: toNumber(day.waterTargetMl),
      // FR-057. A free day has no meal schedule; tracking continues.
      isFlexibleDay: day.isFlexibleDay === true,
      slots: (day.slots ?? []).map(pickSlot),
      water: pickDayWater(day.water),
    })),
  };
}

// Replaces one slot after a selection, without mutating the plan.
function withSlot(plan, slot) {
  if (!plan || !slot) return plan;
  return {
    ...plan,
    days: plan.days.map((day) => ({
      ...day,
      slots: day.slots.map((item) => (item.slotId === slot.slotId ? slot : item)),
    })),
  };
}

function selectedOption(slot) {
  if (!slot?.selectedMealId) return null;
  return slot.options.find((option) => option.mealId === slot.selectedMealId) ?? null;
}

// Totals of the meals chosen so far for one day.
function dayTotals(day) {
  const totals = { calories: 0, proteinG: 0, carbsG: 0, fatG: 0, chosen: 0, slots: 0 };
  for (const slot of day?.slots ?? []) {
    totals.slots += 1;
    const option = selectedOption(slot);
    if (!option) continue;
    totals.chosen += 1;
    totals.calories += option.calories ?? 0;
    totals.proteinG += option.proteinG ?? 0;
    totals.carbsG += option.carbsG ?? 0;
    totals.fatG += option.fatG ?? 0;
  }
  return totals;
}

// ISO yyyy-mm-dd of a Date in local time.
function isoDate(date = new Date()) {
  const pad = (value) => String(value).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

function parseIsoDate(iso) {
  if (typeof iso !== 'string') return null;
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!match) return null;
  return new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
}

// The plan day for today, or the first day when today is outside the plan.
function todayIndex(plan, todayIso = isoDate()) {
  if (!plan?.days?.length) return -1;
  const index = plan.days.findIndex((day) => day.date === todayIso);
  return index >= 0 ? index : 0;
}

function formatDayChip(iso) {
  const date = parseIsoDate(iso);
  if (!date) return { weekday: '', day: '' };
  return {
    weekday: date.toLocaleDateString(undefined, { weekday: 'short' }),
    day: String(date.getDate()),
  };
}

function formatPlanRange(plan) {
  const start = parseIsoDate(plan?.startDate);
  const end = parseIsoDate(plan?.endDate);
  if (!start || !end) return '';
  const options = { day: 'numeric', month: 'short' };
  return `${start.toLocaleDateString(undefined, options)} – ${end.toLocaleDateString(undefined, options)}`;
}

function slotLabel(slotType) {
  return SLOT_LABELS[slotType] ?? slotType;
}

function slotIcon(slotType) {
  return SLOT_ICONS[slotType] ?? '🍴';
}

// 422 bodies from POST /api/account/meal-plans: either FR-009 blockers or
// meal types that no meal could fill under the user's restrictions.
function describePlanProblem(body) {
  const blockers = (body?.planBlockers ?? []).map((item) => item?.message).filter(Boolean);
  return {
    kind: 'warning',
    title: body?.title || 'Your meal plan could not be created.',
    errors: blockers,
    fieldErrors: {},
    blocked: blockers.length > 0,
    unfilledSlotTypes: body?.unfilledSlotTypes ?? [],
  };
}

// FR-039 / BR-004. Banner shown on the plan while a dietitian review is pending.
function dietitianNotice(plan) {
  if (!plan?.requiresDietitianConsultation) return null;
  return {
    kind: 'warning',
    title: 'A dietitian needs to review your medical conditions',
    errors: [
      "Until then SmartNutrition won't suggest new meals automatically. You can still choose among the options already in your plan.",
    ],
  };
}

// FR-056 Review/Modifying. What the user can change on the selected day, following the
// free and paid modification rules (FR-016 / FR-020 to FR-022) and FR-057 free days.
function describeDayModification(day, status, relation) {
  if (relation === 'past') {
    return {
      title: 'Past day · view only',
      lines: ['Past days can\'t be changed. You can still review what was planned.'],
      canToggleFreeDay: false,
      freeDayLocked: false,
    };
  }

  const premiumOtherDays = relation === 'future' && !status?.canEditOtherDays;
  const lines = [];
  if (day?.isFlexibleDay) {
    lines.push('This is a free day: no meal schedule. Water, food photos and activity are still tracked.');
  } else {
    lines.push('Choosing among the options shown is free and can be changed any time.');
    lines.push('Switch any meal between cooking at home and ordering out.');
    if (premiumOtherDays) {
      lines.push('New meal options on other days need Premium.');
    } else if (status?.hasUnlimitedSwaps) {
      lines.push('New meal options: unlimited with Premium.');
    } else if (status?.freeSwapAvailable) {
      lines.push('New meal options: 1 free change left today.');
    } else {
      lines.push("New meal options: today's free change is used.");
    }
  }

  return {
    title: relation === 'today' ? 'Review & modify today' : 'Review & modify this day',
    lines,
    canToggleFreeDay: !premiumOtherDays,
    freeDayLocked: premiumOtherDays,
  };
}

// A plan with no days cannot be shown (the day picker needs at least one day), so every
// screen treats it as "no plan yet" and offers to create one.
function usablePlan(plan) {
  return Array.isArray(plan?.days) && plan.days.length > 0 ? plan : null;
}

module.exports = {
  usablePlan,
  describeMealChangeLimit,
  MEAL_CHANGE_PREMIUM_ROUTE,
  describeDayModification,
  dietitianNotice,
  PREPARATION_MODES,
  isRestaurantSlot,
  pickPlan,
  pickSlot,
  pickSwapStatus,
  dayRelation,
  pickSelection,
  canSwap,
  describeSwapStatus,
  describeNewOptionsPrompt,
  withSlot,
  selectedOption,
  dayTotals,
  isoDate,
  todayIndex,
  formatDayChip,
  formatPlanRange,
  slotLabel,
  slotIcon,
  describePlanProblem,
};
