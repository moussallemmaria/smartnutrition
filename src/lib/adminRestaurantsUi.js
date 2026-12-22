// FR-077 Part 9E. System Administrator restaurant directory and management (Controllers/AdminRestaurantsController.cs):
// GET /api/admin/restaurants, POST /api/admin/restaurants, PUT /api/admin/restaurants/{id},
// POST /api/admin/restaurants/{id}/retire and /reactivate. Pure logic for src/app/admin/restaurants.js; reuses the
// Part 7A search, paging, date and response rules in adminUi.js. Restaurants are never deleted. ExternalReference is
// set only by the catalog import: it is shown, never sent.
const { LIMITS, classifyAdminResponse, formatDate, validateSearch } = require('./adminUi.js');

// Same rules as the backend (AdminRestaurantCatalogService.Validate): name 1-160 characters after trimming, no control
// characters; location optional text (no length limit in the schema), no control characters. Names need not be unique.
const RESTAURANT_LIMITS = Object.freeze({ nameMax: 160 });
const RESTAURANT_STATUSES = Object.freeze({ active: 'Active', retired: 'Retired' });
const STATUS_FILTERS = Object.freeze([
  { value: null, label: 'All statuses' },
  { value: RESTAURANT_STATUSES.active, label: 'Active' },
  { value: RESTAURANT_STATUSES.retired, label: 'Retired' },
]);
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const ACTIONS = Object.freeze({ create: 'create', update: 'update', retire: 'retire', reactivate: 'reactivate' });

const RESTAURANT_MESSAGES = Object.freeze({
  forbidden: 'Only an active System Administrator can manage restaurants.',
  listFailed: 'The restaurant list could not be loaded.',
  noRestaurants: 'No restaurants yet.',
  noMatches: 'No restaurants match this search.',
  noActive: 'No active restaurants match.',
  noRetired: 'No retired restaurants match.',
  nameRequired: 'Enter the restaurant name.',
  nameLength: `Use up to ${RESTAURANT_LIMITS.nameMax} characters for the restaurant name.`,
  nameControl: 'Remove control characters from the restaurant name.',
  locationControl: 'Remove line breaks and control characters from the location.',
  invalid: 'Check the restaurant details.',
  notFound: 'This restaurant was not found. The list has been refreshed.',
  unavailable: 'Restaurants could not be changed right now. Nothing was changed. Try again shortly.',
  connection: "The server could not be reached, so we can't tell whether the change was saved. The list has been refreshed; check it before trying again.",
  sessionEnded: 'Your session has ended. Sign in again.',
  conflict: {
    update: 'Reactivate this restaurant before editing it.',
    retire: 'This restaurant is already retired.',
    reactivate: 'This restaurant is already active.',
    create: 'The restaurant could not be created.',
  },
  failed: {
    create: 'The restaurant could not be created.',
    update: 'The restaurant could not be saved.',
    retire: 'The restaurant could not be retired.',
    reactivate: 'The restaurant could not be reactivated.',
  },
  done: {
    create: (name) => `${name} was created and is active.`,
    update: (name) => `${name} was saved.`,
    retire: (name) => `${name} was retired. Its dishes are no longer offered; plans and history keep them.`,
    reactivate: (name) => `${name} was reactivated. Its active dishes can be offered again.`,
  },
  notSet: 'Not set',
});

// Query string for GET /api/admin/restaurants: a valid search, a known status and a safe page only.
function adminRestaurantsQuery({ search, status, page, pageSize } = {}) {
  const parts = [];
  const checked = validateSearch(search);
  if (checked.ok && checked.value) parts.push(`search=${encodeURIComponent(checked.value)}`);
  if (status === RESTAURANT_STATUSES.active || status === RESTAURANT_STATUSES.retired) parts.push(`status=${status}`);
  const pageNumber = Number.isInteger(page) && page >= 1 && page <= LIMITS.pageMax ? page : 1;
  const size = Number.isInteger(pageSize) && pageSize >= 1 && pageSize <= 100 ? pageSize : LIMITS.pageSize;
  parts.push(`page=${pageNumber}`, `pageSize=${size}`);
  return `?${parts.join('&')}`;
}

// Only a well-formed restaurant id is ever put in a path.
function restaurantPath(restaurantId, action) {
  if (typeof restaurantId !== 'string' || !GUID.test(restaurantId)) return null;
  const base = `/api/admin/restaurants/${restaurantId}`;
  if (action === ACTIONS.update) return base;
  if (action === ACTIONS.retire || action === ACTIONS.reactivate) return `${base}/${action}`;
  return null;
}

const text = (value) => (typeof value === 'string' ? value : '');
const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);

function pickRestaurant(item) {
  if (!item || typeof item.restaurantId !== 'string' || !GUID.test(item.restaurantId)) return null;
  const status = item.catalogStatus === RESTAURANT_STATUSES.retired ? RESTAURANT_STATUSES.retired : RESTAURANT_STATUSES.active;
  return {
    restaurantId: item.restaurantId,
    name: text(item.name).trim() || 'Unnamed restaurant',
    location: text(item.location).trim() || null,
    externalReference: text(item.externalReference).trim() || null,
    catalogStatus: status,
    retiredAt: status === RESTAURANT_STATUSES.retired && typeof item.retiredAt === 'string' ? item.retiredAt : null,
    dishCount: count(item.dishCount),
  };
}

function pickRestaurantList(body) {
  if (!body || !Array.isArray(body.items)) return null;
  const page = Math.max(count(body.page), 1);
  const totalPages = count(body.totalPages);
  return {
    items: body.items.map(pickRestaurant).filter(Boolean),
    page,
    pageSize: count(body.pageSize) || LIMITS.pageSize,
    totalCount: count(body.totalCount),
    totalPages,
    hasPrevious: page > 1,
    hasNext: page < totalPages,
  };
}

function restaurantPageLabel(list) {
  if (!list || list.totalCount === 0) return 'No restaurants';
  return `Page ${list.page} of ${Math.max(list.totalPages, 1)} · ${list.totalCount} ${list.totalCount === 1 ? 'restaurant' : 'restaurants'}`;
}

function emptyRestaurantMessage(query = {}) {
  if (query.status === RESTAURANT_STATUSES.active) return RESTAURANT_MESSAGES.noActive;
  if (query.status === RESTAURANT_STATUSES.retired) return RESTAURANT_MESSAGES.noRetired;
  return query.search ? RESTAURANT_MESSAGES.noMatches : RESTAURANT_MESSAGES.noRestaurants;
}

// The lines shown on a restaurant card. The import reference is read-only and shown only when present.
function restaurantRows(restaurant, locale) {
  const rows = [
    ['Location', restaurant.location || RESTAURANT_MESSAGES.notSet],
    ['Status', restaurant.catalogStatus],
  ];
  if (restaurant.catalogStatus === RESTAURANT_STATUSES.retired) rows.push(['Retired on', formatDate(restaurant.retiredAt, locale)]);
  rows.push(['Dishes', String(restaurant.dishCount)]);
  if (restaurant.externalReference) rows.push(['Import reference', restaurant.externalReference]);
  return rows;
}

const restaurantTone = (restaurant) => (restaurant?.catalogStatus === RESTAURANT_STATUSES.retired ? 'failed' : 'success');

// Active: edit and retire. Retired: reactivate only (a retired restaurant cannot be edited). Never delete.
function restaurantActions(restaurant) {
  if (!restaurant) return [];
  return restaurant.catalogStatus === RESTAURANT_STATUSES.retired ? [ACTIONS.reactivate] : [ACTIONS.update, ACTIONS.retire];
}

const ACTION_LABELS = Object.freeze({ update: 'Edit', retire: 'Retire', reactivate: 'Reactivate' });

function confirmation(action, restaurant) {
  const name = restaurant?.name || 'this restaurant';
  if (action === ACTIONS.retire) {
    return {
      title: 'Retire restaurant?',
      body: `Retire ${name}? Its dishes stop being offered in recommendations and new plan choices. Existing plans, logs and its dishes are kept, and you can reactivate it later.`,
      confirm: 'Retire',
    };
  }
  if (action === ACTIONS.reactivate) {
    return {
      title: 'Reactivate restaurant?',
      body: `Reactivate ${name}? Its active dishes can be offered again. Retired dishes stay retired.`,
      confirm: 'Reactivate',
    };
  }
  return null;
}

// Create and edit forms: trimmed values and field errors, as the backend checks them. The body holds only name and
// location (never ExternalReference, status, times or ids). Create omits a blank location; edit sends null to clear it.
function validateRestaurantForm({ name, location } = {}, { editing = false } = {}) {
  const errors = {};
  const cleanName = typeof name === 'string' ? name.trim() : '';
  const cleanLocation = typeof location === 'string' && location.trim() ? location.trim() : null;
  if (!cleanName) errors.name = RESTAURANT_MESSAGES.nameRequired;
  else if (cleanName.length > RESTAURANT_LIMITS.nameMax) errors.name = RESTAURANT_MESSAGES.nameLength;
  else if (CONTROL.test(cleanName)) errors.name = RESTAURANT_MESSAGES.nameControl;
  if (cleanLocation !== null && CONTROL.test(cleanLocation)) errors.location = RESTAURANT_MESSAGES.locationControl;
  if (Object.keys(errors).length) return { ok: false, errors };
  if (editing) return { ok: true, body: { name: cleanName, location: cleanLocation } };
  return { ok: true, body: cleanLocation === null ? { name: cleanName } : { name: cleanName, location: cleanLocation } };
}

// Server field errors (ValidationProblemDetails) for the two form fields only.
function fieldErrors(body) {
  const errors = {};
  const source = body && typeof body.errors === 'object' && body.errors ? body.errors : {};
  for (const [key, messages] of Object.entries(source)) {
    const field = key.toLowerCase();
    if ((field === 'name' || field === 'location') && Array.isArray(messages) && typeof messages[0] === 'string') {
      errors[field] = messages[0].slice(0, 200);
    }
  }
  return errors;
}

const serverTitle = (body, fallback) => (typeof body?.title === 'string' && body.title.trim() ? body.title.trim().slice(0, 300) : fallback);

// What the screen shows after a create, edit, retire or reactivate. refresh: reload the directory from the server.
function describeMutationResult(action, result) {
  const status = result?.status;
  const okStatus = action === ACTIONS.create ? 201 : 200;
  if (status === okStatus) {
    const name = text(result.body?.name).trim() || 'The restaurant';
    return { ok: true, kind: 'success', title: RESTAURANT_MESSAGES.done[action](name), refresh: true };
  }
  switch (classifyAdminResponse(result)) {
    case 'connection':
      return { ok: false, kind: 'warning', title: RESTAURANT_MESSAGES.connection, refresh: true, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: RESTAURANT_MESSAGES.sessionEnded, refresh: false, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: RESTAURANT_MESSAGES.forbidden, refresh: false, forbidden: true };
    case 'invalid':
      return { ok: false, kind: 'warning', title: RESTAURANT_MESSAGES.invalid, refresh: false, invalid: true, errors: fieldErrors(result.body) };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: RESTAURANT_MESSAGES.unavailable, refresh: false, unavailable: true };
    default:
      if (status === 404) return { ok: false, kind: 'warning', title: RESTAURANT_MESSAGES.notFound, refresh: true, notFound: true };
      // 409: the server says why (retired restaurant edited, already retired, already active); the list is refreshed
      // because another administrator may have changed it.
      if (status === 409) return { ok: false, kind: 'warning', title: serverTitle(result.body, RESTAURANT_MESSAGES.conflict[action]), refresh: true, conflict: true };
      return { ok: false, kind: 'danger', title: RESTAURANT_MESSAGES.failed[action] || RESTAURANT_MESSAGES.failed.update, refresh: true };
  }
}

// One change at a time; repeated taps while a request runs are ignored. Retire and reactivate ask first.
// submit(action, restaurant, body) -> request result; confirm({ title, body, confirm }) -> Promise<boolean>.
function createRestaurantRunner({ submit, refresh, confirm, onBusyChange } = {}) {
  let busy = false;
  const setBusy = (value) => {
    busy = value;
    if (typeof onBusyChange === 'function') onBusyChange(value);
  };
  return {
    get busy() {
      return busy;
    },
    async run(action, restaurant, form) {
      if (busy) return { status: 'busy' };
      if (!Object.values(ACTIONS).includes(action)) return { status: 'invalid', errors: {} };
      if (action !== ACTIONS.create && !restaurantPath(restaurant?.restaurantId, action)) return { status: 'invalid', errors: {} };
      if (action === ACTIONS.update && restaurant.catalogStatus !== RESTAURANT_STATUSES.active) {
        return { status: 'done', outcome: { ok: false, kind: 'warning', title: RESTAURANT_MESSAGES.conflict.update, refresh: false, conflict: true } };
      }
      let body = null;
      if (action === ACTIONS.create || action === ACTIONS.update) {
        const checked = validateRestaurantForm(form, { editing: action === ACTIONS.update });
        if (!checked.ok) return { status: 'invalid', errors: checked.errors };
        body = checked.body;
      } else {
        const question = confirmation(action, restaurant);
        let yes = false;
        try {
          yes = typeof confirm === 'function' ? await confirm(question) : false;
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
          result = await submit(action, restaurant || null, body);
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
  RESTAURANT_LIMITS,
  RESTAURANT_MESSAGES,
  RESTAURANT_STATUSES,
  STATUS_FILTERS,
  adminRestaurantsQuery,
  confirmation,
  createRestaurantRunner,
  describeMutationResult,
  emptyRestaurantMessage,
  pickRestaurant,
  pickRestaurantList,
  restaurantActions,
  restaurantPageLabel,
  restaurantPath,
  restaurantRows,
  restaurantTone,
  validateRestaurantForm,
};
