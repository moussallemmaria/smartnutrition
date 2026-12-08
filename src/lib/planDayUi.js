// Compact Meal plan (2026-12-08): what each meal row says, which rows start open,
// and the marks on the day picker. Pure helpers so they can be unit tested.

function round(value) {
  return Math.round(Number(value) || 0);
}

function chosenOption(slot) {
  if (!slot?.selectedMealId) return null;
  return (slot.options ?? []).find((option) => option.mealId === slot.selectedMealId) ?? null;
}

// state: eaten | skipped | ordered | chooseDish | chosen | choose
function describeMealRow(slot, pick = null) {
  const status = slot?.status;
  const chosen = chosenOption(slot);
  const optionCount = (slot?.options ?? []).length;
  if (status === 'Completed') {
    return { state: 'eaten', subtitle: chosen ? `${chosen.name} · ${round(chosen.calories)} kcal` : 'Eaten' };
  }
  if (status === 'Skipped') return { state: 'skipped', subtitle: 'Skipped' };
  if (slot?.preparationMode === 'Restaurant') {
    if (pick) {
      const kcal = pick.calories != null ? ` · ≈ ${round(pick.calories)} kcal` : '';
      return { state: 'ordered', subtitle: `${[pick.restaurantName, pick.name].filter(Boolean).join(' · ')}${kcal}` };
    }
    return { state: 'chooseDish', subtitle: 'Ordering out · choose a dish' };
  }
  if (chosen) return { state: 'chosen', subtitle: `${chosen.name} · ${round(chosen.calories)} kcal` };
  return {
    state: 'choose',
    subtitle: optionCount ? `Choose 1 of ${optionCount} option${optionCount === 1 ? '' : 's'}` : 'No options yet',
  };
}

// Rows that still need the user's choice start open; everything else starts folded.
function needsChoice(row) {
  return row?.state === 'choose' || row?.state === 'chooseDish';
}

// "P 38 · C 22 · F 30" for an option row.
function macroLine(option) {
  return `P ${round(option?.proteinG)} · C ${round(option?.carbsG)} · F ${round(option?.fatG)}`;
}

// Day picker mark: every meal eaten (done), a free day (free), or nothing.
function dayMark(day) {
  if (day?.isFlexibleDay) return 'free';
  const slots = day?.slots ?? [];
  if (slots.length > 0 && slots.every((slot) => slot.status === 'Completed')) return 'done';
  return null;
}

// Water glasses in order, for the one-row glass picker.
function orderedGlasses(water) {
  return [...(water?.intakes ?? [])]
    .filter((intake) => intake?.scheduledWaterId)
    .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0));
}

// Meal tabs (2026-12-08): the small mark under each tab.
// done = eaten/skipped, ready = chosen or ordered, needs = still to choose.
function tabMark(row) {
  if (!row) return 'ready';
  if (row.state === 'eaten' || row.state === 'skipped') return 'done';
  if (needsChoice(row)) return 'needs';
  return 'ready';
}

// The meal tab to show first: the first meal that still needs a choice, otherwise the
// first meal not eaten yet, otherwise the first meal.
function defaultActiveSlot(slots, rowFor) {
  const list = slots ?? [];
  if (!list.length) return null;
  const rows = list.map((slot) => ({ slot, row: rowFor(slot) }));
  const needing = rows.find((item) => needsChoice(item.row));
  if (needing) return needing.slot.slotId;
  const open = rows.find((item) => tabMark(item.row) !== 'done');
  return (open ?? rows[0]).slot.slotId;
}

module.exports = {
  describeMealRow,
  needsChoice,
  macroLine,
  dayMark,
  orderedGlasses,
  chosenOption,
  tabMark,
  defaultActiveSlot,
};
