// FR-034. The restaurant dish chosen for a meal that is set to ordering.
// Menus are not in the database, so the choice is kept on this device only.
// Pure helpers; storage lives in src/restaurantPickStore.js.

const KEY_PREFIX = 'smartnutrition.restaurantPick.';

// SecureStore keys allow letters, digits, ".", "-" and "_".
function pickKey(slotId) {
  const safe = String(slotId ?? '').replace(/[^A-Za-z0-9._-]/g, '');
  return safe ? `${KEY_PREFIX}${safe}` : null;
}

// "450-550" → 500; "520" → 520; anything else → null.
function rangeMidpoint(range) {
  if (typeof range !== 'string') return null;
  const numbers = range.match(/\d+(?:\.\d+)?/g);
  if (!numbers || numbers.length === 0 || numbers.length > 2) return null;
  const values = numbers.map(Number);
  return values.length === 1 ? values[0] : (values[0] + values[1]) / 2;
}

function number(value) {
  if (value == null || value === '') return null;
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}

// Compact record so each stored value stays small.
function toPickRecord(dish) {
  if (!dish?.dishId) return null;
  return {
    dishId: dish.dishId,
    name: dish.displayName || dish.dishName || '',
    restaurantName: dish.restaurantName || '',
    calories: number(dish.estimatedCalories) ?? rangeMidpoint(dish.caloriesRange),
    caloriesEstimated: dish.estimatedCalories == null && rangeMidpoint(dish.caloriesRange) != null,
    proteinG: number(dish.proteinG) ?? rangeMidpoint(dish.proteinRange),
    carbsG: number(dish.carbsG) ?? rangeMidpoint(dish.carbsRange),
    fatG: number(dish.fatG) ?? rangeMidpoint(dish.fatRange),
  };
}

function parsePickRecord(raw) {
  if (typeof raw !== 'string' || !raw) return null;
  try {
    const value = JSON.parse(raw);
    if (!value?.dishId || typeof value.dishId !== 'string') return null;
    return {
      dishId: value.dishId,
      name: typeof value.name === 'string' ? value.name : '',
      restaurantName: typeof value.restaurantName === 'string' ? value.restaurantName : '',
      calories: number(value.calories),
      caloriesEstimated: value.caloriesEstimated === true,
      proteinG: number(value.proteinG),
      carbsG: number(value.carbsG),
      fatG: number(value.fatG),
    };
  } catch {
    return null;
  }
}

// Only picks for meals that are still set to ordering apply.
function activePicks(plan, picksBySlotId) {
  const active = {};
  for (const day of plan?.days ?? []) {
    for (const slot of day?.slots ?? []) {
      const pick = picksBySlotId?.[slot.slotId];
      if (pick && slot.preparationMode === 'Restaurant') active[slot.slotId] = pick;
    }
  }
  return active;
}

function restaurantSlotIds(plan) {
  const ids = [];
  for (const day of plan?.days ?? []) {
    for (const slot of day?.slots ?? []) {
      if (slot?.preparationMode === 'Restaurant' && slot.slotId) ids.push(slot.slotId);
    }
  }
  return ids;
}

module.exports = {
  pickKey,
  rangeMidpoint,
  toPickRecord,
  parsePickRecord,
  activePicks,
  restaurantSlotIds,
};
