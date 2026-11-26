// FR-014 selection UX helpers. Pending picks are local until Confirm persists them.
// Confirm still uses PUT selection; it does not create MealChanges (not a swap).

function selectionPresentation(slot, pendingMealId) {
  const savedId = slot?.selectedMealId ?? null;
  const hasPending = pendingMealId !== undefined;
  const displaySelectedId = hasPending ? pendingMealId : savedId;
  const isPending = hasPending && pendingMealId !== savedId;
  const isConfirmed = savedId != null && (!hasPending || pendingMealId === savedId);
  const canConfirm = displaySelectedId != null && displaySelectedId !== savedId;
  return {
    savedId,
    displaySelectedId,
    isPending,
    isConfirmed,
    canConfirm,
  };
}

// Tap an option: update pending map immediately. Same as saved clears pending.
function withPendingSelection(pendingBySlotId, slotId, mealId, savedMealId) {
  const next = { ...(pendingBySlotId || {}) };
  if (mealId == null) {
    delete next[slotId];
    return next;
  }
  if (mealId === savedMealId) {
    delete next[slotId];
    return next;
  }
  next[slotId] = mealId;
  return next;
}

function clearPendingSlot(pendingBySlotId, slotId) {
  if (!pendingBySlotId || !(slotId in pendingBySlotId)) return pendingBySlotId || {};
  const next = { ...pendingBySlotId };
  delete next[slotId];
  return next;
}

function confirmLabel(slotType, presentation, confirming) {
  const meal = slotType || 'meal';
  if (confirming) return `Saving ${meal}…`;
  if (presentation?.isConfirmed && !presentation?.canConfirm) return `${meal} confirmed`;
  return `Confirm ${meal}`;
}

function statusTag(presentation) {
  if (!presentation?.displaySelectedId) return null;
  if (presentation.isPending) return 'Selected';
  if (presentation.isConfirmed) return 'Confirmed';
  return 'Selected';
}

// Day totals use pending picks when present so the summary updates immediately.
function dayTotalsWithPending(day, pendingBySlotId, restaurantPicksBySlotId = {}) {
  const totals = { calories: 0, proteinG: 0, carbsG: 0, fatG: 0, chosen: 0, slots: 0, ordering: 0 };
  for (const slot of day?.slots ?? []) {
    totals.slots += 1;
    // FR-034. An ordered meal counts once its restaurant dish is chosen on this device.
    if (slot?.preparationMode === 'Restaurant') {
      totals.ordering += 1;
      const pick = restaurantPicksBySlotId?.[slot.slotId];
      if (!pick) continue;
      totals.chosen += 1;
      totals.calories += pick.calories ?? 0;
      totals.proteinG += pick.proteinG ?? 0;
      totals.carbsG += pick.carbsG ?? 0;
      totals.fatG += pick.fatG ?? 0;
      continue;
    }
    const pending = pendingBySlotId?.[slot.slotId];
    const mealId =
      pending !== undefined ? pending : slot.selectedMealId ?? null;
    if (!mealId) continue;
    const option = (slot.options ?? []).find((item) => item.mealId === mealId);
    if (!option) continue;
    totals.chosen += 1;
    totals.calories += option.calories ?? 0;
    totals.proteinG += option.proteinG ?? 0;
    totals.carbsG += option.carbsG ?? 0;
    totals.fatG += option.fatG ?? 0;
  }
  return totals;
}

module.exports = {
  selectionPresentation,
  withPendingSelection,
  clearPendingSlot,
  confirmLabel,
  statusTag,
  dayTotalsWithPending,
};
