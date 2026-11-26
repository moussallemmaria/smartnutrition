// FR-026 / FR-033. Shapes grocery-list API payloads for the mobile screen.

function pickAccess(raw) {
  if (!raw) {
    return {
      planCode: 'Free',
      isPremium: false,
      accessMode: 'Basic',
      isOptimized: false,
      listType: 'Basic',
    };
  }
  return {
    planCode: raw.planCode ?? 'Free',
    isPremium: raw.isPremium === true,
    accessMode: raw.accessMode ?? 'Basic',
    isOptimized: raw.isOptimized === true,
    listType: raw.listType ?? (raw.isOptimized ? 'Optimized' : 'Basic'),
  };
}

function pickItem(raw) {
  if (!raw) return null;
  return {
    itemId: raw.itemId ?? raw.ItemId ?? '',
    foodId: raw.foodId ?? raw.FoodId ?? null,
    name: raw.name ?? '',
    quantityGrams: Number(raw.quantityGrams ?? 0),
    isChecked: raw.isChecked === true,
    mealCount: Number(raw.mealCount ?? 0),
    estimatedCost: raw.estimatedCost == null ? null : Number(raw.estimatedCost),
    currency: raw.currency ?? null,
    servings: Number(raw.servings ?? 0),
    usedIn: (Array.isArray(raw.usedIn) ? raw.usedIn : [])
      .map((meal) => ({
        mealId: meal?.mealId ?? '',
        mealName: (meal?.mealName ?? '').trim(),
        servings: Number(meal?.servings ?? 0),
      }))
      .filter((meal) => meal.mealName),
  };
}

function pickList(raw) {
  if (!raw) return null;
  return {
    groceryListId: raw.groceryListId ?? '',
    planId: raw.planId ?? '',
    listType: raw.listType ?? 'Basic',
    createdAt: raw.createdAt ?? null,
    items: (raw.items ?? []).map(pickItem).filter(Boolean),
    selectedMealCount: Number(raw.selectedMealCount ?? 0),
    mealsMissingIngredients: Number(raw.mealsMissingIngredients ?? 0),
    unselectedHomeSlots: Number(raw.unselectedHomeSlots ?? 0),
    notes: Array.isArray(raw.notes) ? raw.notes.filter(Boolean) : [],
    estimatedTotalCost: raw.estimatedTotalCost == null ? null : Number(raw.estimatedTotalCost),
    currency: raw.currency ?? null,
    access: pickAccess(raw.access),
    isOutdated: raw.isOutdated === true,
    addedItemCount: Number(raw.addedItemCount ?? 0),
    removedItemCount: Number(raw.removedItemCount ?? 0),
    changedItemCount: Number(raw.changedItemCount ?? 0),
  };
}

// FR-033. "Used in: Porridge × 3, Oat cookies" — the selected recipes that need this item.
function formatUsedIn(item) {
  const meals = item?.usedIn ?? [];
  if (!meals.length) return null;
  const parts = meals.map((meal) => (meal.servings > 1 ? `${meal.mealName} × ${meal.servings}` : meal.mealName));
  return `Used in: ${parts.join(', ')}`;
}

function plural(count, word) {
  return `${count} ${word}${count === 1 ? '' : 's'}`;
}

// FR-033. Shown when confirmed meal choices changed after the list was made.
function describeOutdatedList(list) {
  if (!list?.isOutdated) return null;
  const parts = [];
  if (list.changedItemCount > 0) parts.push(`${plural(list.changedItemCount, 'item')} changed amount`);
  if (list.addedItemCount > 0) parts.push(`${plural(list.addedItemCount, 'new item')}`);
  if (list.removedItemCount > 0) parts.push(`${plural(list.removedItemCount, 'item')} no longer needed`);
  return {
    title: 'Your meal choices changed',
    body: parts.length
      ? `Regenerate to match your plan: ${parts.join(', ')}.`
      : 'Regenerate to match your plan.',
  };
}

function formatGrams(grams) {
  const value = Number(grams);
  if (!Number.isFinite(value) || value <= 0) return '—';
  if (value >= 1000) {
    const kg = value / 1000;
    return `${Number.isInteger(kg) ? kg.toFixed(0) : String(Number(kg.toFixed(2)))} kg`;
  }
  return `${value % 1 === 0 ? value.toFixed(0) : value.toFixed(1)} g`;
}

function formatCost(amount, currency) {
  if (amount == null || !Number.isFinite(Number(amount))) return null;
  const code = currency || '';
  return `${code ? `${code} ` : ''}${Number(amount).toFixed(2)}`.trim();
}

function describeListState({ loading, error, list, noPlan }) {
  if (loading) return 'loading';
  if (error) return 'error';
  if (noPlan) return 'no-plan';
  if (!list) return 'empty';
  if (!list.items.length) return 'empty-items';
  return 'ready';
}

function premiumOptimizedPrompt(access) {
  if (!access || access.isOptimized) return null;
  return 'Premium unlocks an optimized grocery list: ingredients ordered by how often you use them, plus price estimates when food prices are recorded.';
}

function withItemChecked(list, itemId, isChecked) {
  if (!list) return list;
  return {
    ...list,
    items: list.items.map((item) => (item.itemId === itemId ? { ...item, isChecked } : item)),
  };
}

// Confirmed home-cooking picks only (SelectedMealID). Pending UI taps do not count.
function countConfirmedHomeMeals(plan) {
  let count = 0;
  for (const day of plan?.days ?? []) {
    for (const slot of day?.slots ?? []) {
      if (slot?.selectedMealId) count += 1;
    }
  }
  return count;
}

module.exports = {
  formatUsedIn,
  describeOutdatedList,
  pickAccess,
  pickItem,
  pickList,
  formatGrams,
  formatCost,
  describeListState,
  premiumOptimizedPrompt,
  withItemChecked,
  countConfirmedHomeMeals,
};
