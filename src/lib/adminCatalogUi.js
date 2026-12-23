// FR-077 Part 10. System Administrator food and meal (recipe) catalog (Controllers/AdminFoodsController.cs,
// Controllers/AdminMealsController.cs): GET /api/admin/{foods|meals}?search&status&page&pageSize, POST (create, 201),
// PUT /{id} (edit, 200), POST /{id}/retire and /reactivate (200). Pure logic for src/app/admin/foods.js and meals.js;
// same structure as adminDishesUi.js (Part 9E). Nothing is ever deleted. Ids, status, times and actor fields are
// never sent in a body. A meal used by a meal plan or food log cannot be edited (BR-115); a new meal needs at least one
// ingredient (BR-116); new or changed ingredients must be active foods (Part 9B/9C). The server checks all of this
// again; the checks here only spare a round trip.
const { LIMITS, classifyAdminResponse, formatDate, validateSearch } = require('./adminUi.js');

// Same limits as AdminFoodCatalogService / AdminMealCatalogService.
const CATALOG_LIMITS = Object.freeze({
  nameMax: 160,
  nutrientMax: 999999.99,
  allergensMax: 30,
  servingMax: 80,
  quantityMax: 9999999.99,
  ingredientsMax: 50,
  linksMax: 30,
});
const CATALOG_STATUSES = Object.freeze({ active: 'Active', retired: 'Retired' });
const STATUS_FILTERS = Object.freeze([
  { value: null, label: 'All statuses' },
  { value: CATALOG_STATUSES.active, label: 'Active' },
  { value: CATALOG_STATUSES.retired, label: 'Retired' },
]);
// DomainRules.MealTypes.All (the server also names them in its error message).
const MEAL_TYPES = Object.freeze(['Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink']);
const ACTIONS = Object.freeze({ create: 'create', update: 'update', retire: 'retire', reactivate: 'reactivate' });
const ACTION_LABELS = Object.freeze({ update: 'Edit', retire: 'Retire', reactivate: 'Reactivate' });

const FOOD_NUTRIENTS = Object.freeze([
  { key: 'caloriesPer100g', label: 'Calories per 100 g (kcal)' },
  { key: 'proteinPer100g', label: 'Protein per 100 g (g)' },
  { key: 'carbsPer100g', label: 'Carbs per 100 g (g)' },
  { key: 'fatPer100g', label: 'Fat per 100 g (g)' },
]);
const MEAL_NUTRIENTS = Object.freeze([
  { key: 'calories', label: 'Calories (kcal)' },
  { key: 'proteinG', label: 'Protein (g)' },
  { key: 'carbsG', label: 'Carbs (g)' },
  { key: 'fatG', label: 'Fat (g)' },
]);

const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;
const INSTRUCTION_CONTROL = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const DECIMAL = /^\d+(\.\d{1,2})?$/;

const COMMON = Object.freeze({
  nutrient: 'Use a number from 0 with up to 2 decimals.',
  allergensMax: `Choose up to ${CATALOG_LIMITS.allergensMax} known allergens.`,
  linksMax: `Choose up to ${CATALOG_LIMITS.linksMax} known values.`,
  connection: "The server could not be reached, so we can't tell whether the change was saved. The list has been refreshed; check it before trying again.",
  sessionEnded: 'Your session has ended. Sign in again.',
  optionsFailed: 'The allergen, dietary preference and cuisine lists could not be loaded, so items cannot be created or edited right now.',
  notSet: 'Not set',
  none: 'None',
});

const KINDS = Object.freeze({
  food: Object.freeze({
    key: 'food',
    idField: 'foodId',
    base: '/api/admin/foods',
    noun: 'food',
    plural: 'foods',
    fields: ['name', ...FOOD_NUTRIENTS.map((item) => item.key), 'allergenIds'],
    messages: Object.freeze({
      forbidden: 'Only an active System Administrator can manage the food catalog.',
      listFailed: 'The food list could not be loaded.',
      empty: 'No foods yet.',
      noMatches: 'No foods match this search.',
      noActive: 'No active foods match.',
      noRetired: 'No retired foods match.',
      nameRequired: 'Enter the food name.',
      nameLength: `Use up to ${CATALOG_LIMITS.nameMax} characters for the food name.`,
      nameControl: 'Remove control characters from the food name.',
      invalid: 'Check the food details.',
      notFound: 'This food was not found. The list has been refreshed.',
      unavailable: 'The food catalog could not be changed right now. Nothing was changed. Try again shortly.',
      conflict: {
        create: 'The food could not be created.',
        update: 'Reactivate this food before editing it.',
        retire: 'This food is already retired.',
        reactivate: 'This food is already active.',
      },
      failed: {
        create: 'The food could not be created.',
        update: 'The food could not be saved.',
        retire: 'The food could not be retired.',
        reactivate: 'The food could not be reactivated.',
      },
      done: {
        create: (name) => `${name} was created and is active.`,
        update: (name) => `${name} was saved.`,
        retire: (name) => `${name} was retired. It can no longer be added to meals; existing meals, plans and history keep it.`,
        reactivate: (name) => `${name} was reactivated and can be used in meals again.`,
      },
    }),
  }),
  meal: Object.freeze({
    key: 'meal',
    idField: 'mealId',
    base: '/api/admin/meals',
    noun: 'meal',
    plural: 'meals',
    fields: ['name', 'mealType', ...MEAL_NUTRIENTS.map((item) => item.key), 'servingSize', 'instructions', 'ingredients', 'dietaryPreferenceIds', 'cuisineIds'],
    messages: Object.freeze({
      forbidden: 'Only an active System Administrator can manage meals and recipes.',
      listFailed: 'The meal list could not be loaded.',
      empty: 'No meals yet.',
      noMatches: 'No meals match this search.',
      noActive: 'No active meals match.',
      noRetired: 'No retired meals match.',
      nameRequired: 'Enter the meal name.',
      nameLength: `Use up to ${CATALOG_LIMITS.nameMax} characters for the meal name.`,
      nameControl: 'Remove control characters from the meal name.',
      mealType: `Choose one of: ${MEAL_TYPES.join(', ')}.`,
      serving: `Use up to ${CATALOG_LIMITS.servingMax} characters, without control characters.`,
      instructions: 'Remove control characters from the instructions.',
      ingredientsRequired: "Add the meal's ingredients: its allergens come from them.",
      ingredientsCount: `Add 1 to ${CATALOG_LIMITS.ingredientsMax} ingredients.`,
      ingredientsDistinct: 'Each ingredient names a different known food.',
      quantity: 'Each quantity is more than 0 g, with up to 2 decimals.',
      retiredIngredient: 'Choose active foods for new or changed ingredients.',
      usedInHistory: 'This meal is used in existing meal plans or food logs, so it cannot be changed. Retire it and create a new meal instead.',
      retiredIngredientsNote: 'An ingredient food is retired, so this meal is kept out of new recommendations.',
      invalid: 'Check the meal details.',
      notFound: 'This meal was not found. The list has been refreshed.',
      unavailable: 'The meal catalog could not be changed right now. Nothing was changed. Try again shortly.',
      conflict: {
        create: 'The meal could not be created.',
        update: 'Reactivate this meal before editing it.',
        retire: 'This meal is already retired.',
        reactivate: 'This meal is already active.',
      },
      failed: {
        create: 'The meal could not be created.',
        update: 'The meal could not be saved.',
        retire: 'The meal could not be retired.',
        reactivate: 'The meal could not be reactivated.',
      },
      done: {
        create: (name) => `${name} was created and is active.`,
        update: (name) => `${name} was saved.`,
        retire: (name) => `${name} was retired. It is no longer offered; existing plans and history keep it.`,
        reactivate: (name) => `${name} was reactivated and can be offered again.`,
      },
    }),
  }),
});

const isGuid = (value) => typeof value === 'string' && GUID.test(value);
const text = (value) => (typeof value === 'string' ? value : '');
const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);
const amount = (value) => (typeof value === 'number' && Number.isFinite(value) && value >= 0 ? value : null);
const status = (value) => (value === CATALOG_STATUSES.retired ? CATALOG_STATUSES.retired : CATALOG_STATUSES.active);
const labels = (list, idKey) => (Array.isArray(list)
  ? list.filter((item) => item && isGuid(item[idKey])).map((item) => ({ id: item[idKey], name: text(item.name).trim() || 'Unnamed' }))
  : []);

// Query string for the list: a valid search, a known status, a safe page.
function catalogQuery({ search, status: wanted, page, pageSize } = {}) {
  const parts = [];
  const checked = validateSearch(search);
  if (checked.ok && checked.value) parts.push(`search=${encodeURIComponent(checked.value)}`);
  if (wanted === CATALOG_STATUSES.active || wanted === CATALOG_STATUSES.retired) parts.push(`status=${wanted}`);
  const pageNumber = Number.isInteger(page) && page >= 1 && page <= LIMITS.pageMax ? page : 1;
  const size = Number.isInteger(pageSize) && pageSize >= 1 && pageSize <= 100 ? pageSize : LIMITS.pageSize;
  parts.push(`page=${pageNumber}`, `pageSize=${size}`);
  return `?${parts.join('&')}`;
}

// Only a well-formed id is ever put in a path.
function catalogPath(kind, id, action) {
  if (!kind) return null;
  if (action === ACTIONS.create) return kind.base;
  if (!isGuid(id)) return null;
  if (action === ACTIONS.update) return `${kind.base}/${id}`;
  if (action === ACTIONS.retire || action === ACTIONS.reactivate) return `${kind.base}/${id}/${action}`;
  return null;
}

function pickFood(item) {
  if (!item || !isGuid(item.foodId)) return null;
  const catalogStatus = status(item.catalogStatus);
  const food = { foodId: item.foodId, name: text(item.name), catalogStatus };
  for (const nutrient of FOOD_NUTRIENTS) food[nutrient.key] = amount(item[nutrient.key]);
  food.retiredAt = catalogStatus === CATALOG_STATUSES.retired && typeof item.retiredAt === 'string' ? item.retiredAt : null;
  food.allergens = labels(item.allergens, 'allergenId');
  return food;
}

function pickMeal(item) {
  if (!item || !isGuid(item.mealId)) return null;
  const catalogStatus = status(item.catalogStatus);
  const meal = { mealId: item.mealId, name: text(item.name), mealType: text(item.mealType), catalogStatus };
  for (const nutrient of MEAL_NUTRIENTS) meal[nutrient.key] = amount(item[nutrient.key]);
  meal.servingSize = text(item.servingSize) || null;
  meal.instructions = text(item.instructions) || null;
  meal.retiredAt = catalogStatus === CATALOG_STATUSES.retired && typeof item.retiredAt === 'string' ? item.retiredAt : null;
  meal.ingredients = Array.isArray(item.ingredients)
    ? item.ingredients
      .filter((ingredient) => ingredient && isGuid(ingredient.foodId) && amount(ingredient.quantityGrams) !== null)
      .map((ingredient) => ({
        foodId: ingredient.foodId,
        foodName: text(ingredient.foodName).trim() || 'Unnamed food',
        quantityGrams: ingredient.quantityGrams,
        foodCatalogStatus: status(ingredient.foodCatalogStatus),
      }))
    : [];
  meal.allergens = labels(item.allergens, 'allergenId');
  meal.dietaryPreferences = labels(item.dietaryPreferences, 'id');
  meal.cuisines = labels(item.cuisines, 'id');
  meal.hasRetiredIngredients = item.hasRetiredIngredients === true;
  meal.usedInHistory = item.usedInHistory === true;
  return meal;
}

const PICKERS = { food: pickFood, meal: pickMeal };

function pickCatalogList(kind, body) {
  if (!kind || !body || !Array.isArray(body.items)) return null;
  const page = Math.max(count(body.page), 1);
  const totalPages = count(body.totalPages);
  return {
    items: body.items.map(PICKERS[kind.key]).filter(Boolean),
    page,
    pageSize: count(body.pageSize) || LIMITS.pageSize,
    totalCount: count(body.totalCount),
    totalPages,
    hasPrevious: page > 1,
    hasNext: page < totalPages,
  };
}

// Choices from GET /api/profile/options ({ allergens, dietaryPreferences, cuisines: [{ id, name }] }) for ChoiceChips.
function optionChoices(options, key) {
  const list = Array.isArray(options?.[key]) ? options[key] : [];
  return list.filter((item) => item && isGuid(item.id)).map((item) => ({ value: item.id, label: text(item.name).trim() || 'Unnamed' }));
}

function catalogPageLabel(kind, list) {
  if (!list || list.totalCount === 0) return `No ${kind.plural}`;
  return `Page ${list.page} of ${Math.max(list.totalPages, 1)} · ${list.totalCount} ${list.totalCount === 1 ? kind.noun : kind.plural}`;
}

function emptyCatalogMessage(kind, query = {}) {
  if (query.status === CATALOG_STATUSES.active) return kind.messages.noActive;
  if (query.status === CATALOG_STATUSES.retired) return kind.messages.noRetired;
  return query.search ? kind.messages.noMatches : kind.messages.empty;
}

const shown = (value) => (value === null || value === undefined ? COMMON.notSet : String(value));
const names = (list) => (list.length ? list.map((item) => item.name).join(', ') : COMMON.none);

function foodRows(food, locale) {
  const rows = [['Status', food.catalogStatus]];
  if (food.catalogStatus === CATALOG_STATUSES.retired) rows.push(['Retired on', formatDate(food.retiredAt, locale)]);
  for (const nutrient of FOOD_NUTRIENTS) rows.push([nutrient.label, shown(food[nutrient.key])]);
  rows.push(['Allergens', food.allergens.length ? names(food.allergens) : 'None declared']);
  return rows;
}

function mealRows(meal, locale) {
  const rows = [['Status', meal.catalogStatus], ['Meal type', meal.mealType || COMMON.notSet]];
  if (meal.catalogStatus === CATALOG_STATUSES.retired) rows.push(['Retired on', formatDate(meal.retiredAt, locale)]);
  for (const nutrient of MEAL_NUTRIENTS) rows.push([nutrient.label, shown(meal[nutrient.key])]);
  rows.push(['Serving size', shown(meal.servingSize)]);
  rows.push(['Ingredients', meal.ingredients.length
    ? meal.ingredients.map((item) => `${item.foodName} ${item.quantityGrams} g${item.foodCatalogStatus === CATALOG_STATUSES.retired ? ' (retired)' : ''}`).join(', ')
    : COMMON.none]);
  rows.push(['Allergens (from ingredients)', names(meal.allergens)]);
  rows.push(['Dietary preferences', names(meal.dietaryPreferences)]);
  rows.push(['Cuisines', names(meal.cuisines)]);
  rows.push(['Used in plans or food logs', meal.usedInHistory ? 'Yes (content fixed)' : 'No']);
  return rows;
}

const catalogTone = (item) => (item?.catalogStatus === CATALOG_STATUSES.retired ? 'failed' : 'success');

// Active: edit (not for a meal used in history, BR-115) and retire. Retired: reactivate. Never delete.
function catalogActions(kind, item) {
  if (!item) return [];
  if (item.catalogStatus === CATALOG_STATUSES.retired) return [ACTIONS.reactivate];
  if (kind?.key === 'meal' && item.usedInHistory) return [ACTIONS.retire];
  return [ACTIONS.update, ACTIONS.retire];
}

function confirmation(kind, action, item) {
  const name = item?.name || `this ${kind.noun}`;
  if (action === ACTIONS.retire) {
    return {
      title: `Retire ${kind.noun}?`,
      body: kind.key === 'food'
        ? `Retire ${name}? It can no longer be added to meals. Meals that already use it, plans and history keep it, and you can reactivate it later.`
        : `Retire ${name}? It stops being offered in recommendations and new plans. Existing plans and history keep it, and you can reactivate it later.`,
      confirm: 'Retire',
    };
  }
  if (action === ACTIONS.reactivate) {
    return { title: `Reactivate ${kind.noun}?`, body: `Reactivate ${name}? It can be used again.`, confirm: 'Reactivate' };
  }
  return null;
}

const valueText = (number) => (number === null || number === undefined ? '' : String(number));

function foodFormValues(food) {
  const values = { name: food ? food.name : '', allergenIds: food ? food.allergens.map((item) => item.id) : [] };
  for (const nutrient of FOOD_NUTRIENTS) values[nutrient.key] = valueText(food?.[nutrient.key]);
  return values;
}

function mealFormValues(meal) {
  const values = {
    name: meal ? meal.name : '',
    mealType: meal ? meal.mealType : null,
    servingSize: meal?.servingSize || '',
    instructions: meal?.instructions || '',
    ingredients: meal ? meal.ingredients.map((item) => ({ foodId: item.foodId, foodName: item.foodName, foodCatalogStatus: item.foodCatalogStatus, quantity: String(item.quantityGrams) })) : [],
    dietaryPreferenceIds: meal ? meal.dietaryPreferences.map((item) => item.id) : [],
    cuisineIds: meal ? meal.cuisines.map((item) => item.id) : [],
  };
  for (const nutrient of MEAL_NUTRIENTS) values[nutrient.key] = valueText(meal?.[nutrient.key]);
  return values;
}

function decimal(raw, max, key, errors) {
  const value = typeof raw === 'string' ? raw.trim() : raw === null || raw === undefined ? '' : String(raw);
  if (!value) return null;
  if (!DECIMAL.test(value) || Number(value) > max) {
    errors[key] = COMMON.nutrient;
    return null;
  }
  return Number(value);
}

function checkName(kind, raw, errors) {
  const name = typeof raw === 'string' ? raw.trim() : '';
  if (!name) errors.name = kind.messages.nameRequired;
  else if (name.length > CATALOG_LIMITS.nameMax) errors.name = kind.messages.nameLength;
  else if (CONTROL.test(name)) errors.name = kind.messages.nameControl;
  return name;
}

const ids = (list) => (Array.isArray(list) ? [...new Set(list.filter(isGuid))] : []);
const sameSet = (left, right) => left.length === right.length && [...left].sort().join() === [...right].sort().join();

// Food create and edit body: { name, caloriesPer100g, proteinPer100g, carbsPer100g, fatPer100g, allergenIds }.
// allergenIds is required on create (possibly empty) and sent on edit only when the selection changed.
function validateFoodForm(form = {}, { food = null } = {}) {
  const kind = KINDS.food;
  const errors = {};
  const body = { name: checkName(kind, form.name, errors) };
  for (const nutrient of FOOD_NUTRIENTS) body[nutrient.key] = decimal(form[nutrient.key], CATALOG_LIMITS.nutrientMax, nutrient.key, errors);
  const allergenIds = ids(form.allergenIds);
  if (allergenIds.length > CATALOG_LIMITS.allergensMax) errors.allergenIds = COMMON.allergensMax;
  if (!food || !sameSet(allergenIds, food.allergens.map((item) => item.id))) body.allergenIds = allergenIds;
  if (Object.keys(errors).length) return { ok: false, errors };
  return { ok: true, body };
}

const sameIngredients = (left, right) => left.length === right.length
  && left.every((item) => right.some((other) => other.foodId === item.foodId && other.quantityGrams === item.quantityGrams));

// Meal create and edit body: { name, mealType, calories, proteinG, carbsG, fatG, servingSize, instructions,
// ingredients: [{ foodId, quantityGrams }], dietaryPreferenceIds, cuisineIds }. The three lists are required on create
// (ingredients non-empty, BR-116) and sent on edit only when changed (omitted keeps the current list).
function validateMealForm(form = {}, { meal = null } = {}) {
  const kind = KINDS.meal;
  const { messages } = kind;
  const errors = {};
  const body = { name: checkName(kind, form.name, errors) };
  const mealType = MEAL_TYPES.find((value) => value === form.mealType) || null;
  if (!mealType) errors.mealType = messages.mealType;
  body.mealType = mealType;
  for (const nutrient of MEAL_NUTRIENTS) body[nutrient.key] = decimal(form[nutrient.key], CATALOG_LIMITS.nutrientMax, nutrient.key, errors);
  const serving = typeof form.servingSize === 'string' && form.servingSize.trim() ? form.servingSize.trim() : null;
  if (serving !== null && (serving.length > CATALOG_LIMITS.servingMax || CONTROL.test(serving))) errors.servingSize = messages.serving;
  body.servingSize = serving;
  const instructions = typeof form.instructions === 'string' && form.instructions.trim() ? form.instructions.trim() : null;
  if (instructions !== null && INSTRUCTION_CONTROL.test(instructions)) errors.instructions = messages.instructions;
  body.instructions = instructions;

  const rows = Array.isArray(form.ingredients) ? form.ingredients : [];
  const ingredients = [];
  let quantityError = false;
  for (const row of rows) {
    const raw = typeof row?.quantity === 'string' ? row.quantity.trim() : '';
    const quantity = DECIMAL.test(raw) ? Number(raw) : NaN;
    if (!(quantity > 0) || quantity > CATALOG_LIMITS.quantityMax) quantityError = true;
    ingredients.push({ foodId: row?.foodId, quantityGrams: quantity });
  }
  const current = meal ? meal.ingredients.map((item) => ({ foodId: item.foodId, quantityGrams: item.quantityGrams })) : [];
  const changed = !meal || !sameIngredients(ingredients, current);
  if (changed) {
    if (ingredients.length === 0) errors.ingredients = meal ? messages.ingredientsCount : messages.ingredientsRequired;
    else if (ingredients.length > CATALOG_LIMITS.ingredientsMax) errors.ingredients = messages.ingredientsCount;
    else if (ingredients.some((item) => !isGuid(item.foodId)) || new Set(ingredients.map((item) => item.foodId)).size !== ingredients.length) errors.ingredients = messages.ingredientsDistinct;
    else if (quantityError) errors.ingredients = messages.quantity;
    else if (rows.some((row, index) => row?.foodCatalogStatus === CATALOG_STATUSES.retired
      && !current.some((item) => item.foodId === row.foodId && item.quantityGrams === ingredients[index].quantityGrams))) {
      errors.ingredients = messages.retiredIngredient;
    } else body.ingredients = ingredients;
  }
  for (const [key, labelKey] of [['dietaryPreferenceIds', 'dietaryPreferences'], ['cuisineIds', 'cuisines']]) {
    const chosen = ids(form[key]);
    if (chosen.length > CATALOG_LIMITS.linksMax) errors[key] = COMMON.linksMax;
    else if (!meal || !sameSet(chosen, meal[labelKey].map((item) => item.id))) body[key] = chosen;
  }
  if (Object.keys(errors).length) return { ok: false, errors };
  return { ok: true, body };
}

const FOOD_BODY = ['name', ...FOOD_NUTRIENTS.map((item) => item.key)];
const MEAL_BODY = ['name', 'mealType', ...MEAL_NUTRIENTS.map((item) => item.key), 'servingSize', 'instructions'];

/** Only the known fields, copied one by one (anything else given is dropped). Lists: required on create, optional on edit. */
function catalogRequestBody(kind, action, body) {
  const payload = {};
  const creating = action === ACTIONS.create;
  const list = (key) => {
    if (creating) payload[key] = Array.isArray(body?.[key]) ? body[key] : [];
    else if (Array.isArray(body?.[key])) payload[key] = body[key];
  };
  for (const field of kind.key === 'food' ? FOOD_BODY : MEAL_BODY) payload[field] = body?.[field] ?? null;
  if (kind.key === 'food') {
    list('allergenIds');
  } else {
    list('ingredients');
    if (Array.isArray(payload.ingredients)) payload.ingredients = payload.ingredients.map((item) => ({ foodId: item?.foodId, quantityGrams: item?.quantityGrams }));
    list('dietaryPreferenceIds');
    list('cuisineIds');
  }
  return payload;
}

function fieldErrors(kind, responseBody) {
  const errors = {};
  const source = responseBody && typeof responseBody.errors === 'object' && responseBody.errors ? responseBody.errors : {};
  for (const [key, messages] of Object.entries(source)) {
    const field = kind.fields.find((name) => name.toLowerCase() === key.toLowerCase());
    if (field && Array.isArray(messages) && typeof messages[0] === 'string') errors[field] = messages[0].slice(0, 200);
  }
  return errors;
}

const serverTitle = (body, fallback) => (typeof body?.title === 'string' && body.title.trim() ? body.title.trim().slice(0, 300) : fallback);

/** List result (api module): { ok, value } or { ok:false, kind, title, forbidden|unauthorized|unavailable|connection }. */
function describeListResult(kind, result) {
  const { messages } = kind;
  switch (classifyAdminResponse(result)) {
    case 'ok': {
      const value = pickCatalogList(kind, result.body);
      return value ? { ok: true, value } : { ok: false, kind: 'danger', title: messages.listFailed };
    }
    case 'connection':
      return { ok: false, kind: 'warning', title: messages.listFailed, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: COMMON.sessionEnded, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: messages.forbidden, forbidden: true };
    case 'invalid':
      return { ok: false, kind: 'warning', title: serverTitle(result.body, messages.listFailed), invalid: true };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: serverTitle(result.body, messages.listFailed), unavailable: true };
    default:
      return { ok: false, kind: 'danger', title: messages.listFailed };
  }
}

// What the screen shows after a change. refresh: reload the list from the server.
function describeMutationResult(kind, action, result) {
  const { messages } = kind;
  const code = result?.status;
  if (code === (action === ACTIONS.create ? 201 : 200)) {
    const name = text(result.body?.name).trim() || `The ${kind.noun}`;
    return { ok: true, kind: 'success', title: messages.done[action](name), refresh: true };
  }
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ok: false, kind: 'warning', title: COMMON.connection, refresh: true, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: COMMON.sessionEnded, refresh: false, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: messages.forbidden, refresh: false, forbidden: true };
    case 'invalid':
      return { ok: false, kind: 'warning', title: serverTitle(result.body, messages.invalid), refresh: false, invalid: true, errors: fieldErrors(kind, result.body) };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: messages.unavailable, refresh: false, unavailable: true };
    default:
      if (code === 404) return { ok: false, kind: 'warning', title: messages.notFound, refresh: true, notFound: true };
      // 409: the server says why (retired, already retired or active, used in history).
      if (code === 409) return { ok: false, kind: 'warning', title: serverTitle(result.body, messages.conflict[action]), refresh: true, conflict: true };
      return { ok: false, kind: 'danger', title: messages.failed[action] || messages.failed.update, refresh: true };
  }
}

// One change at a time; repeated taps while a request runs are ignored. Retire and reactivate ask first.
// submit(action, item, body) -> request result; confirm({ title, body, confirm }) -> Promise<boolean>.
function createCatalogRunner(kind, { submit, refresh, confirm, onBusyChange } = {}) {
  let busy = false;
  const setBusy = (value) => {
    busy = value;
    if (typeof onBusyChange === 'function') onBusyChange(value);
  };
  const validate = kind.key === 'food'
    ? (form, item) => validateFoodForm(form, { food: item })
    : (form, item) => validateMealForm(form, { meal: item });
  return {
    get busy() {
      return busy;
    },
    async run(action, item, form) {
      if (busy) return { status: 'busy' };
      if (!Object.values(ACTIONS).includes(action)) return { status: 'invalid', errors: {} };
      if (action !== ACTIONS.create && !catalogPath(kind, item?.[kind.idField], action)) return { status: 'invalid', errors: {} };
      if (action === ACTIONS.update && item.catalogStatus !== CATALOG_STATUSES.active) {
        return { status: 'done', outcome: { ok: false, kind: 'warning', title: kind.messages.conflict.update, refresh: false, conflict: true } };
      }
      if (action === ACTIONS.update && kind.key === 'meal' && item.usedInHistory) {
        return { status: 'done', outcome: { ok: false, kind: 'warning', title: kind.messages.usedInHistory, refresh: false, conflict: true } };
      }
      let body = null;
      if (action === ACTIONS.create || action === ACTIONS.update) {
        const checked = validate(form, action === ACTIONS.update ? item : null);
        if (!checked.ok) return { status: 'invalid', errors: checked.errors };
        body = checked.body;
      } else {
        let yes = false;
        try {
          yes = typeof confirm === 'function' ? await confirm(confirmation(kind, action, item)) : false;
        } catch {
          yes = false;
        }
        if (!yes) return { status: 'cancelled' };
        if (busy) return { status: 'busy' };
      }
      setBusy(true);
      try {
        let result;
        try {
          result = await submit(action, item || null, body);
        } catch {
          result = { status: 0, body: null, networkError: 'request failed' };
        }
        const outcome = describeMutationResult(kind, action, result);
        if (outcome.refresh && typeof refresh === 'function') {
          try {
            await refresh();
          } catch {
            // The message already says what happened.
          }
        }
        return { status: 'done', outcome };
      } finally {
        setBusy(false);
      }
    },
  };
}

module.exports = {
  ACTIONS,
  ACTION_LABELS,
  CATALOG_LIMITS,
  CATALOG_STATUSES,
  COMMON,
  FOOD_NUTRIENTS,
  KINDS,
  MEAL_NUTRIENTS,
  MEAL_TYPES,
  STATUS_FILTERS,
  catalogActions,
  catalogPageLabel,
  catalogPath,
  catalogQuery,
  catalogRequestBody,
  catalogTone,
  confirmation,
  createCatalogRunner,
  describeListResult,
  describeMutationResult,
  emptyCatalogMessage,
  foodFormValues,
  foodRows,
  mealFormValues,
  mealRows,
  optionChoices,
  pickCatalogList,
  pickFood,
  pickMeal,
  validateFoodForm,
  validateMealForm,
};
