// FR-077 Part 9E. System Administrator restaurant dish directory and management (Controllers/AdminDishesController.cs):
// GET /api/admin/dishes, POST /api/admin/dishes, PUT /api/admin/dishes/{id}, POST /api/admin/dishes/{id}/retire and
// /reactivate. Pure logic for src/app/admin/dishes.js; reuses the Part 7A search, paging, date and response rules in
// adminUi.js. Dishes are never deleted, never renamed (the catalog import recognises dishes by their name) and never
// moved to another restaurant. Ids, status, times and actor fields are never sent in a body.
const { LIMITS, classifyAdminResponse, formatDate, validateSearch } = require('./adminUi.js');

// Same rules as the backend (AdminDishCatalogService.Validate and AdminFoodCatalogService.Nutrient): name 1-160
// characters after trimming, no control characters; each nutrient empty or 0-999999.99 with up to 2 decimals; price
// empty or 0-99999999.99 with up to 2 decimals; currency three upper-case letters, given exactly when a price is;
// up to 30 allergens, required on create (possibly none), kept on edit unless changed.
const DISH_LIMITS = Object.freeze({ nameMax: 160, nutrientMax: 999999.99, priceMax: 99999999.99, allergensMax: 30 });
const DISH_STATUSES = Object.freeze({ active: 'Active', retired: 'Retired' });
const STATUS_FILTERS = Object.freeze([
  { value: null, label: 'All statuses' },
  { value: DISH_STATUSES.active, label: 'Active' },
  { value: DISH_STATUSES.retired, label: 'Retired' },
]);
const NUTRIENTS = Object.freeze([
  { key: 'estimatedCalories', label: 'Calories (kcal)' },
  { key: 'proteinG', label: 'Protein (g)' },
  { key: 'carbsG', label: 'Carbs (g)' },
  { key: 'fatG', label: 'Fat (g)' },
]);
const FORM_FIELDS = Object.freeze(['restaurantId', 'name', ...NUTRIENTS.map((item) => item.key), 'price', 'currency', 'allergenIds']);
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const DECIMAL = /^\d+(\.\d{1,2})?$/;
const CURRENCY = /^[A-Z]{3}$/;
const ACTIONS = Object.freeze({ create: 'create', update: 'update', retire: 'retire', reactivate: 'reactivate' });
const ACTION_LABELS = Object.freeze({ update: 'Edit', retire: 'Retire', reactivate: 'Reactivate' });

const DISH_MESSAGES = Object.freeze({
  forbidden: 'Only an active System Administrator can manage restaurant dishes.',
  listFailed: 'The dish list could not be loaded.',
  allergensFailed: 'The allergen list could not be loaded, so dishes cannot be created or edited right now.',
  noDishes: 'No dishes yet.',
  noMatches: 'No dishes match this search.',
  noActive: 'No active dishes match.',
  noRetired: 'No retired dishes match.',
  restaurantRequired: 'Choose a restaurant.',
  restaurantRetiredCreate: 'This restaurant is retired. Reactivate the restaurant first.',
  nameRequired: 'Enter the dish name.',
  nameLength: `Use up to ${DISH_LIMITS.nameMax} characters for the dish name.`,
  nameControl: 'Remove control characters from the dish name.',
  nutrient: 'Use a number from 0 with up to 2 decimals.',
  price: 'Use a price from 0 with up to 2 decimals.',
  currencyCode: 'Use a three-letter upper-case currency code, such as USD.',
  priceCurrency: 'Give a price and its currency together, or neither.',
  allergensMax: `Choose up to ${DISH_LIMITS.allergensMax} known allergens.`,
  nameLocked: "A dish's name can't be changed: the restaurant catalog import recognises dishes by their name. Retire this dish and create a new one instead.",
  restaurantLocked: 'A dish stays with its restaurant and cannot be moved.',
  invalid: 'Check the dish details.',
  notFound: 'This dish or its restaurant was not found. The list has been refreshed.',
  unavailable: 'Restaurant dishes could not be changed right now. Nothing was changed. Try again shortly.',
  connection: "The server could not be reached, so we can't tell whether the change was saved. The list has been refreshed; check it before trying again.",
  sessionEnded: 'Your session has ended. Sign in again.',
  conflict: {
    create: 'This restaurant is retired. Reactivate the restaurant first.',
    update: 'Reactivate this dish before editing it.',
    retire: 'This dish is already retired.',
    reactivate: 'This dish is already active.',
  },
  failed: {
    create: 'The dish could not be created.',
    update: 'The dish could not be saved.',
    retire: 'The dish could not be retired.',
    reactivate: 'The dish could not be reactivated.',
  },
  done: {
    create: (name) => `${name} was created and is active.`,
    update: (name) => `${name} was saved.`,
    retire: (name) => `${name} was retired. It is no longer offered; plans and history keep it.`,
    reactivate: (name) => `${name} was reactivated and can be offered again.`,
  },
  notSet: 'Not set',
  noAllergens: 'None declared',
});

const isGuid = (value) => typeof value === 'string' && GUID.test(value);

// Query string for GET /api/admin/dishes: a valid search, a well-formed restaurant id, a known status, a safe page.
function adminDishesQuery({ search, restaurantId, status, page, pageSize } = {}) {
  const parts = [];
  const checked = validateSearch(search);
  if (checked.ok && checked.value) parts.push(`search=${encodeURIComponent(checked.value)}`);
  if (isGuid(restaurantId)) parts.push(`restaurantId=${restaurantId}`);
  if (status === DISH_STATUSES.active || status === DISH_STATUSES.retired) parts.push(`status=${status}`);
  const pageNumber = Number.isInteger(page) && page >= 1 && page <= LIMITS.pageMax ? page : 1;
  const size = Number.isInteger(pageSize) && pageSize >= 1 && pageSize <= 100 ? pageSize : LIMITS.pageSize;
  parts.push(`page=${pageNumber}`, `pageSize=${size}`);
  return `?${parts.join('&')}`;
}

// Only a well-formed dish id is ever put in a path.
function dishPath(dishId, action) {
  if (!isGuid(dishId)) return null;
  const base = `/api/admin/dishes/${dishId}`;
  if (action === ACTIONS.update) return base;
  if (action === ACTIONS.retire || action === ACTIONS.reactivate) return `${base}/${action}`;
  return null;
}

const text = (value) => (typeof value === 'string' ? value : '');
const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);
const amount = (value) => (typeof value === 'number' && Number.isFinite(value) && value >= 0 ? value : null);
const status = (value) => (value === DISH_STATUSES.retired ? DISH_STATUSES.retired : DISH_STATUSES.active);

function pickDish(item) {
  if (!item || !isGuid(item.dishId) || !isGuid(item.restaurantId)) return null;
  const catalogStatus = status(item.catalogStatus);
  const price = amount(item.price);
  const currency = text(item.currency).trim();
  return {
    dishId: item.dishId,
    restaurantId: item.restaurantId,
    restaurantName: text(item.restaurantName).trim() || 'Unnamed restaurant',
    restaurantCatalogStatus: status(item.restaurantCatalogStatus),
    // The exact stored name: an edit sends it back unchanged (the server refuses any other name).
    name: text(item.name),
    estimatedCalories: amount(item.estimatedCalories),
    proteinG: amount(item.proteinG),
    carbsG: amount(item.carbsG),
    fatG: amount(item.fatG),
    price: price !== null && CURRENCY.test(currency) ? price : null,
    currency: price !== null && CURRENCY.test(currency) ? currency : null,
    lastUpdatedAt: typeof item.lastUpdatedAt === 'string' ? item.lastUpdatedAt : null,
    catalogStatus,
    retiredAt: catalogStatus === DISH_STATUSES.retired && typeof item.retiredAt === 'string' ? item.retiredAt : null,
    allergens: Array.isArray(item.allergens)
      ? item.allergens.filter((allergen) => allergen && isGuid(allergen.allergenId)).map((allergen) => ({ allergenId: allergen.allergenId, name: text(allergen.name).trim() || 'Unnamed allergen' }))
      : [],
  };
}

function pickDishList(body) {
  if (!body || !Array.isArray(body.items)) return null;
  const page = Math.max(count(body.page), 1);
  const totalPages = count(body.totalPages);
  return {
    items: body.items.map(pickDish).filter(Boolean),
    page,
    pageSize: count(body.pageSize) || LIMITS.pageSize,
    totalCount: count(body.totalCount),
    totalPages,
    hasPrevious: page > 1,
    hasNext: page < totalPages,
  };
}

// Allergen choices from GET /api/profile/options ({ allergens: [{ id, name }] }), for ChoiceChips.
function allergenChoices(options) {
  const list = Array.isArray(options?.allergens) ? options.allergens : [];
  return list.filter((item) => item && isGuid(item.id)).map((item) => ({ value: item.id, label: text(item.name).trim() || 'Unnamed allergen' }));
}

function dishPageLabel(list) {
  if (!list || list.totalCount === 0) return 'No dishes';
  return `Page ${list.page} of ${Math.max(list.totalPages, 1)} · ${list.totalCount} ${list.totalCount === 1 ? 'dish' : 'dishes'}`;
}

function emptyDishMessage(query = {}) {
  if (query.status === DISH_STATUSES.active) return DISH_MESSAGES.noActive;
  if (query.status === DISH_STATUSES.retired) return DISH_MESSAGES.noRetired;
  return query.search || query.restaurantId ? DISH_MESSAGES.noMatches : DISH_MESSAGES.noDishes;
}

const shown = (value) => (value === null ? DISH_MESSAGES.notSet : String(value));

function priceLabel(dish) {
  return dish.price === null ? DISH_MESSAGES.notSet : `${dish.price.toFixed(2)} ${dish.currency}`;
}

// The lines shown on a dish card.
function dishRows(dish, locale) {
  const rows = [
    ['Restaurant', dish.restaurantCatalogStatus === DISH_STATUSES.retired ? `${dish.restaurantName} (retired)` : dish.restaurantName],
    ['Status', dish.catalogStatus],
  ];
  if (dish.catalogStatus === DISH_STATUSES.retired) rows.push(['Retired on', formatDate(dish.retiredAt, locale)]);
  for (const nutrient of NUTRIENTS) rows.push([nutrient.label, shown(dish[nutrient.key])]);
  rows.push(['Price', priceLabel(dish)]);
  rows.push(['Allergens', dish.allergens.length ? dish.allergens.map((allergen) => allergen.name).join(', ') : DISH_MESSAGES.noAllergens]);
  rows.push(['Last updated', formatDate(dish.lastUpdatedAt, locale)]);
  return rows;
}

const dishTone = (dish) => (dish?.catalogStatus === DISH_STATUSES.retired ? 'failed' : 'success');

// Active dish: edit and retire. Retired dish: reactivate (the server refuses it while the restaurant is retired and
// says why). Never delete.
function dishActions(dish) {
  if (!dish) return [];
  return dish.catalogStatus === DISH_STATUSES.retired ? [ACTIONS.reactivate] : [ACTIONS.update, ACTIONS.retire];
}

function confirmation(action, dish) {
  const name = dish?.name || 'this dish';
  if (action === ACTIONS.retire) {
    return {
      title: 'Retire dish?',
      body: `Retire ${name}? It stops being offered in recommendations and new plan choices. Existing plans and history keep it, and you can reactivate it later.`,
      confirm: 'Retire',
    };
  }
  if (action === ACTIONS.reactivate) {
    return {
      title: 'Reactivate dish?',
      body: `Reactivate ${name}? It can be offered again. A dish cannot be reactivated while its restaurant is retired.`,
      confirm: 'Reactivate',
    };
  }
  return null;
}

// The form's text values for a dish being edited (or a blank create form).
function dishFormValues(dish) {
  const value = (number) => (number === null || number === undefined ? '' : String(number));
  return {
    restaurant: dish ? { restaurantId: dish.restaurantId, name: dish.restaurantName } : null,
    name: dish ? dish.name : '',
    estimatedCalories: value(dish?.estimatedCalories),
    proteinG: value(dish?.proteinG),
    carbsG: value(dish?.carbsG),
    fatG: value(dish?.fatG),
    price: value(dish?.price),
    currency: dish?.currency || '',
    allergenIds: dish ? dish.allergens.map((allergen) => allergen.allergenId) : [],
  };
}

function decimal(raw, max, message, key, errors) {
  const value = typeof raw === 'string' ? raw.trim() : raw === null || raw === undefined ? '' : String(raw);
  if (!value) return null;
  if (!DECIMAL.test(value) || Number(value) > max) {
    errors[key] = message;
    return null;
  }
  return Number(value);
}

const sameSet = (left, right) => left.length === right.length && [...left].sort().join() === [...right].sort().join();

// Create and edit: field errors and the exact request body, as the backend checks them.
// Create body: { restaurantId, name, estimatedCalories, proteinG, carbsG, fatG, price, currency, allergenIds }.
// Edit body: the same without restaurantId; name is the dish's current stored name, and allergenIds is sent only when
// the selection changed (omitted keeps the current allergens).
function validateDishForm(form = {}, { dish = null } = {}) {
  const errors = {};
  const editing = Boolean(dish);
  const body = {};
  if (!editing) {
    const restaurant = form.restaurant;
    if (!restaurant || !isGuid(restaurant.restaurantId)) errors.restaurantId = DISH_MESSAGES.restaurantRequired;
    else if (restaurant.catalogStatus && restaurant.catalogStatus !== DISH_STATUSES.active) errors.restaurantId = DISH_MESSAGES.restaurantRetiredCreate;
    else body.restaurantId = restaurant.restaurantId;
    const name = typeof form.name === 'string' ? form.name.trim() : '';
    if (!name) errors.name = DISH_MESSAGES.nameRequired;
    else if (name.length > DISH_LIMITS.nameMax) errors.name = DISH_MESSAGES.nameLength;
    else if (CONTROL.test(name)) errors.name = DISH_MESSAGES.nameControl;
    body.name = name;
  } else {
    body.name = dish.name;
  }
  for (const nutrient of NUTRIENTS) body[nutrient.key] = decimal(form[nutrient.key], DISH_LIMITS.nutrientMax, DISH_MESSAGES.nutrient, nutrient.key, errors);
  body.price = decimal(form.price, DISH_LIMITS.priceMax, DISH_MESSAGES.price, 'price', errors);
  const currency = typeof form.currency === 'string' && form.currency.trim() ? form.currency.trim() : null;
  if (currency !== null && !CURRENCY.test(currency)) errors.currency = DISH_MESSAGES.currencyCode;
  else if (!errors.price && (body.price === null) !== (currency === null)) errors.currency = DISH_MESSAGES.priceCurrency;
  body.currency = currency;
  const allergenIds = Array.isArray(form.allergenIds) ? [...new Set(form.allergenIds.filter(isGuid))] : [];
  if (allergenIds.length > DISH_LIMITS.allergensMax) errors.allergenIds = DISH_MESSAGES.allergensMax;
  if (!editing || !sameSet(allergenIds, dish.allergens.map((allergen) => allergen.allergenId))) body.allergenIds = allergenIds;
  if (Object.keys(errors).length) return { ok: false, errors };
  return { ok: true, body };
}

const BODY_FIELDS = ['name', 'estimatedCalories', 'proteinG', 'carbsG', 'fatG', 'price', 'currency'];

/** Only the known fields, copied one by one (anything else given is dropped). */
function dishRequestBody(action, body) {
  const payload = {};
  if (action === ACTIONS.create) payload.restaurantId = body?.restaurantId;
  for (const field of BODY_FIELDS) payload[field] = body?.[field] ?? null;
  if (action === ACTIONS.create) payload.allergenIds = Array.isArray(body?.allergenIds) ? body.allergenIds : [];
  else if (Array.isArray(body?.allergenIds)) payload.allergenIds = body.allergenIds;
  return payload;
}

// Server field errors (ValidationProblemDetails) for the form fields only.
function fieldErrors(responseBody) {
  const errors = {};
  const source = responseBody && typeof responseBody.errors === 'object' && responseBody.errors ? responseBody.errors : {};
  for (const [key, messages] of Object.entries(source)) {
    const field = FORM_FIELDS.find((name) => name.toLowerCase() === key.toLowerCase());
    if (field && Array.isArray(messages) && typeof messages[0] === 'string') errors[field] = messages[0].slice(0, 200);
  }
  return errors;
}

const serverTitle = (body, fallback) => (typeof body?.title === 'string' && body.title.trim() ? body.title.trim().slice(0, 300) : fallback);

// What the screen shows after a create, edit, retire or reactivate. refresh: reload the directory from the server.
function describeMutationResult(action, result) {
  const code = result?.status;
  if (code === (action === ACTIONS.create ? 201 : 200)) {
    const name = text(result.body?.name).trim() || 'The dish';
    return { ok: true, kind: 'success', title: DISH_MESSAGES.done[action](name), refresh: true };
  }
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ok: false, kind: 'warning', title: DISH_MESSAGES.connection, refresh: true, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: DISH_MESSAGES.sessionEnded, refresh: false, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: DISH_MESSAGES.forbidden, refresh: false, forbidden: true };
    case 'invalid':
      return { ok: false, kind: 'warning', title: DISH_MESSAGES.invalid, refresh: false, invalid: true, errors: fieldErrors(result.body) };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: DISH_MESSAGES.unavailable, refresh: false, unavailable: true };
    default:
      if (code === 404) return { ok: false, kind: 'warning', title: DISH_MESSAGES.notFound, refresh: true, notFound: true };
      // 409: the server says why (restaurant retired, rename blocked, dish retired, already retired or active).
      if (code === 409) return { ok: false, kind: 'warning', title: serverTitle(result.body, DISH_MESSAGES.conflict[action]), refresh: true, conflict: true };
      return { ok: false, kind: 'danger', title: DISH_MESSAGES.failed[action] || DISH_MESSAGES.failed.update, refresh: true };
  }
}

// One change at a time; repeated taps while a request runs are ignored. Retire and reactivate ask first.
// submit(action, dish, body) -> request result; confirm({ title, body, confirm }) -> Promise<boolean>.
function createDishRunner({ submit, refresh, confirm, onBusyChange } = {}) {
  let busy = false;
  const setBusy = (value) => {
    busy = value;
    if (typeof onBusyChange === 'function') onBusyChange(value);
  };
  return {
    get busy() {
      return busy;
    },
    async run(action, dish, form) {
      if (busy) return { status: 'busy' };
      if (!Object.values(ACTIONS).includes(action)) return { status: 'invalid', errors: {} };
      if (action !== ACTIONS.create && !dishPath(dish?.dishId, action)) return { status: 'invalid', errors: {} };
      if (action === ACTIONS.update && dish.catalogStatus !== DISH_STATUSES.active) {
        return { status: 'done', outcome: { ok: false, kind: 'warning', title: DISH_MESSAGES.conflict.update, refresh: false, conflict: true } };
      }
      let body = null;
      if (action === ACTIONS.create || action === ACTIONS.update) {
        const checked = validateDishForm(form, { dish: action === ACTIONS.update ? dish : null });
        if (!checked.ok) return { status: 'invalid', errors: checked.errors };
        body = checked.body;
      } else {
        let yes = false;
        try {
          yes = typeof confirm === 'function' ? await confirm(confirmation(action, dish)) : false;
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
          result = await submit(action, dish || null, body);
        } catch {
          result = { status: 0, body: null, networkError: 'request failed' };
        }
        const outcome = describeMutationResult(action, result);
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
  DISH_LIMITS,
  DISH_MESSAGES,
  DISH_STATUSES,
  NUTRIENTS,
  STATUS_FILTERS,
  adminDishesQuery,
  allergenChoices,
  confirmation,
  createDishRunner,
  describeMutationResult,
  dishActions,
  dishFormValues,
  dishPageLabel,
  dishPath,
  dishRequestBody,
  dishRows,
  dishTone,
  emptyDishMessage,
  pickDish,
  pickDishList,
  validateDishForm,
};
