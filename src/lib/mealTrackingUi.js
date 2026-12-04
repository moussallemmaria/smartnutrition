// FR-043. Meal completion helpers — separate from FR-014 selection/confirm.

const SLOT_STATUSES = Object.freeze(['Planned', 'Completed', 'Skipped']);

function normalizeSlotStatus(status) {
  const value = String(status ?? 'Planned').trim();
  return SLOT_STATUSES.includes(value) ? value : 'Planned';
}

function isSlotCompleted(slot) {
  return normalizeSlotStatus(slot?.status) === 'Completed';
}

function isSlotSkipped(slot) {
  return normalizeSlotStatus(slot?.status) === 'Skipped';
}

function canMarkCompleted(slot) {
  if (!slot || slot.preparationMode === 'Restaurant') return false;
  if (!slot.selectedMealId) return false;
  return normalizeSlotStatus(slot.status) !== 'Completed';
}

function canUndoCompletion(slot) {
  return isSlotCompleted(slot) || isSlotSkipped(slot);
}

function completionLabel(slot, busy) {
  if (busy) return 'Updating…';
  if (isSlotCompleted(slot)) return 'Completed';
  if (isSlotSkipped(slot)) return 'Skipped';
  return 'Mark as completed';
}

function completionTag(slot) {
  if (isSlotCompleted(slot)) return 'Completed';
  if (isSlotSkipped(slot)) return 'Skipped';
  return null;
}

// Consumed nutrition for a day: only Completed home slots with a selected option.
function dayCompletedTotals(day) {
  const totals = { calories: 0, proteinG: 0, carbsG: 0, fatG: 0, completed: 0, slots: 0 };
  for (const slot of day?.slots ?? []) {
    totals.slots += 1;
    if (!isSlotCompleted(slot) || slot.preparationMode === 'Restaurant') continue;
    const option = (slot.options ?? []).find((item) => item.mealId === slot.selectedMealId);
    if (!option) continue;
    totals.completed += 1;
    totals.calories += option.calories ?? 0;
    totals.proteinG += option.proteinG ?? 0;
    totals.carbsG += option.carbsG ?? 0;
    totals.fatG += option.fatG ?? 0;
  }
  return totals;
}

module.exports = {
  SLOT_STATUSES,
  normalizeSlotStatus,
  isSlotCompleted,
  isSlotSkipped,
  canMarkCompleted,
  canUndoCompletion,
  completionLabel,
  completionTag,
  dayCompletedTotals,
};
