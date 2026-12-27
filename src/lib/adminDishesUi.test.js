const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACTIONS,
  DISH_MESSAGES,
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
  pickDishList,
  validateDishForm,
} = require('./adminDishesUi.js');

const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');

// Shapes as Controllers/AdminDishesController.cs serializes them (camelCase).
const DISH_ID = 'd0000000-0000-4000-8000-000000000001';
const RETIRED_DISH_ID = 'd0000000-0000-4000-8000-000000000002';
const RESTAURANT_ID = 'b0000000-0000-4000-8000-000000000001';
const RETIRED_RESTAURANT_ID = 'b0000000-0000-4000-8000-000000000002';
const NUTS = 'a0000000-0000-4000-8000-000000000001';
const DAIRY = 'a0000000-0000-4000-8000-000000000002';
const listBody = (overrides = {}) => ({
  items: [
    {
      dishId: DISH_ID, restaurantId: RESTAURANT_ID, restaurantName: 'Cedar Grill', restaurantCatalogStatus: 'Active', name: 'Hummus bowl',
      estimatedCalories: 420.5, proteinG: 15, carbsG: 40, fatG: null, price: 8.5, currency: 'USD', lastUpdatedAt: '2026-12-19T09:00:00Z',
      catalogStatus: 'Active', retiredAt: null, allergens: [{ allergenId: NUTS, name: 'Tree nuts' }],
    },
    {
      dishId: RETIRED_DISH_ID, restaurantId: RETIRED_RESTAURANT_ID, restaurantName: 'Old Diner', restaurantCatalogStatus: 'Retired', name: 'Fries',
      estimatedCalories: null, proteinG: null, carbsG: null, fatG: null, price: null, currency: null, lastUpdatedAt: '2026-12-01T09:00:00Z',
      catalogStatus: 'Retired', retiredAt: '2026-12-20T10:00:00Z', allergens: [],
    },
  ],
  page: 1, pageSize: 25, totalCount: 2, totalPages: 1, ...overrides,
});
const active = () => pickDishList(listBody()).items[0];
const retired = () => pickDishList(listBody()).items[1];
const restaurant = { restaurantId: RESTAURANT_ID, name: 'Cedar Grill', catalogStatus: 'Active' };
const createForm = (overrides = {}) => ({ restaurant, name: ' Falafel wrap ', estimatedCalories: '510', proteinG: '18.25', carbsG: '', fatG: '0', price: '6.00', currency: 'USD', allergenIds: [], ...overrides });
const problem = (status, title, errors) => ({ status, body: { status, title, ...(errors ? { errors } : {}) }, networkError: null });

function harness(response, { confirmAnswer = true } = {}) {
  const calls = { submit: [], refresh: 0, busy: [], confirm: [] };
  const runner = createDishRunner({
    submit: async (action, dish, body) => {
      calls.submit.push({ action, dishId: dish?.dishId ?? null, body });
      return typeof response === 'function' ? response() : response;
    },
    refresh: async () => { calls.refresh += 1; },
    confirm: async (question) => { calls.confirm.push(question); return confirmAnswer; },
    onBusyChange: (value) => calls.busy.push(value),
  });
  return { runner, calls };
}

test('the list query carries only a valid search, a well-formed restaurant, a known status and a safe page', () => {
  assert.equal(adminDishesQuery({}), '?page=1&pageSize=25');
  assert.equal(
    adminDishesQuery({ search: ' Hummus & co ', restaurantId: RESTAURANT_ID, status: 'Retired', page: 3, pageSize: 25 }),
    `?search=Hummus%20%26%20co&restaurantId=${RESTAURANT_ID}&status=Retired&page=3&pageSize=25`,
  );
  assert.equal(adminDishesQuery({ search: 'x'.repeat(101), restaurantId: '1 OR 1=1', status: 'Deleted', page: -1, pageSize: 1000 }), '?page=1&pageSize=25');
  assert.deepEqual(STATUS_FILTERS.map((option) => option.value), [null, 'Active', 'Retired']);
});

test('the directory shows restaurant, status, retirement, nutrition, price, allergens and last update', () => {
  const rows = Object.fromEntries(dishRows(active(), 'en-GB'));
  assert.equal(rows.Restaurant, 'Cedar Grill');
  assert.equal(rows.Status, 'Active');
  assert.equal('Retired on' in rows, false);
  assert.equal(rows['Calories (kcal)'], '420.5');
  assert.equal(rows['Protein (g)'], '15');
  assert.equal(rows['Fat (g)'], DISH_MESSAGES.notSet);
  assert.equal(rows.Price, '8.50 USD');
  assert.equal(rows.Allergens, 'Tree nuts');
  assert.equal(rows['Last updated'], '19 Dec 2026');
  const old = Object.fromEntries(dishRows(retired(), 'en-GB'));
  assert.equal(old.Restaurant, 'Old Diner (retired)');
  assert.equal(old['Retired on'], '20 Dec 2026');
  assert.equal(old.Price, DISH_MESSAGES.notSet);
  assert.equal(old.Allergens, DISH_MESSAGES.noAllergens);
  assert.equal(dishTone(active()), 'success');
  assert.equal(dishTone(retired()), 'failed');
  assert.equal(dishPageLabel(pickDishList(listBody())), 'Page 1 of 1 · 2 dishes');
});

test('malformed items are dropped and inconsistent values are not shown as real', () => {
  const page = pickDishList(listBody({
    items: [
      { dishId: 'bad', restaurantId: RESTAURANT_ID, name: 'X' },
      { dishId: DISH_ID, restaurantId: RESTAURANT_ID, name: 'Soup', price: 4, currency: 'usd', proteinG: -1, catalogStatus: 'Deleted', retiredAt: '2026-01-01T00:00:00Z', allergens: [{ allergenId: 'bad' }] },
    ],
  }));
  assert.equal(page.items.length, 1);
  const [dish] = page.items;
  assert.equal(dish.price, null);
  assert.equal(dish.currency, null);
  assert.equal(dish.proteinG, null);
  assert.equal(dish.catalogStatus, 'Active');
  assert.equal(dish.retiredAt, null);
  assert.deepEqual(dish.allergens, []);
  assert.equal(pickDishList({ items: null }), null);
});

test('empty states follow the search, restaurant and status filters', () => {
  assert.equal(emptyDishMessage({}), DISH_MESSAGES.noDishes);
  assert.equal(emptyDishMessage({ search: 'zz' }), DISH_MESSAGES.noMatches);
  assert.equal(emptyDishMessage({ restaurantId: RESTAURANT_ID }), DISH_MESSAGES.noMatches);
  assert.equal(emptyDishMessage({ status: 'Active' }), DISH_MESSAGES.noActive);
  assert.equal(emptyDishMessage({ status: 'Retired' }), DISH_MESSAGES.noRetired);
  assert.equal(dishPageLabel(pickDishList(listBody({ items: [], totalCount: 0, totalPages: 0 }))), 'No dishes');
});

test('allergen choices come from the profile options lookup', () => {
  assert.deepEqual(allergenChoices({ allergens: [{ id: NUTS, name: 'Tree nuts' }, { id: 'bad', name: 'X' }, { id: DAIRY, name: '' }] }), [
    { value: NUTS, label: 'Tree nuts' }, { value: DAIRY, label: 'Unnamed allergen' },
  ]);
  assert.deepEqual(allergenChoices(null), []);
});

test('active dishes can be edited or retired; retired ones only reactivated; nothing is ever deleted', () => {
  assert.deepEqual(dishActions(active()), [ACTIONS.update, ACTIONS.retire]);
  assert.deepEqual(dishActions(retired()), [ACTIONS.reactivate]);
  assert.equal(Object.values(ACTIONS).includes('delete'), false);
  assert.equal(dishPath(DISH_ID, ACTIONS.update), `/api/admin/dishes/${DISH_ID}`);
  assert.equal(dishPath(DISH_ID, ACTIONS.retire), `/api/admin/dishes/${DISH_ID}/retire`);
  assert.equal(dishPath(DISH_ID, ACTIONS.reactivate), `/api/admin/dishes/${DISH_ID}/reactivate`);
  assert.equal(dishPath('../restaurants', ACTIONS.retire), null);
  assert.equal(dishPath(DISH_ID, 'delete'), null);
});

test('create validates exactly the backend rules and builds the create body', () => {
  const ok = validateDishForm(createForm());
  assert.deepEqual(ok, {
    ok: true,
    body: { restaurantId: RESTAURANT_ID, name: 'Falafel wrap', estimatedCalories: 510, proteinG: 18.25, carbsG: null, fatG: 0, price: 6, currency: 'USD', allergenIds: [] },
  });
  assert.equal(validateDishForm(createForm({ restaurant: null })).errors.restaurantId, DISH_MESSAGES.restaurantRequired);
  assert.equal(validateDishForm(createForm({ restaurant: { ...restaurant, catalogStatus: 'Retired' } })).errors.restaurantId, DISH_MESSAGES.restaurantRetiredCreate);
  assert.equal(validateDishForm(createForm({ name: '  ' })).errors.name, DISH_MESSAGES.nameRequired);
  assert.equal(validateDishForm(createForm({ name: 'a'.repeat(161) })).errors.name, DISH_MESSAGES.nameLength);
  assert.equal(validateDishForm(createForm({ name: 'a'.repeat(160) })).ok, true);
  assert.equal(validateDishForm(createForm({ name: 'Bad\tname' })).errors.name, DISH_MESSAGES.nameControl);
  for (const bad of ['-1', '1.234', 'abc', '1e3', '1000000']) {
    assert.equal(validateDishForm(createForm({ proteinG: bad })).errors.proteinG, DISH_MESSAGES.nutrient, bad);
  }
  assert.equal(validateDishForm(createForm({ estimatedCalories: '999999.99' })).ok, true);
  assert.equal(validateDishForm(createForm({ price: '99999999.99' })).ok, true);
  assert.equal(validateDishForm(createForm({ price: '100000000' })).errors.price, DISH_MESSAGES.price);
  assert.equal(validateDishForm(createForm({ price: '1.005' })).errors.price, DISH_MESSAGES.price);
  assert.equal(validateDishForm(createForm({ currency: 'usd' })).errors.currency, DISH_MESSAGES.currencyCode);
  assert.equal(validateDishForm(createForm({ currency: '' })).errors.currency, DISH_MESSAGES.priceCurrency);
  assert.equal(validateDishForm(createForm({ price: '', currency: 'USD' })).errors.currency, DISH_MESSAGES.priceCurrency);
  assert.deepEqual(validateDishForm(createForm({ price: '', currency: '' })).body.price, null);
  const many = Array.from({ length: 31 }, (_, index) => `a0000000-0000-4000-8000-${String(index).padStart(12, '0')}`);
  assert.equal(validateDishForm(createForm({ allergenIds: many })).errors.allergenIds, DISH_MESSAGES.allergensMax);
  assert.deepEqual(validateDishForm(createForm({ allergenIds: [NUTS, NUTS, 'bad'] })).body.allergenIds, [NUTS]);
});

test('edit keeps the stored name and restaurant, and sends allergens only when changed', () => {
  const dish = active();
  const values = dishFormValues(dish);
  assert.equal(values.name, 'Hummus bowl');
  assert.equal(values.estimatedCalories, '420.5');
  assert.equal(values.fatG, '');
  assert.deepEqual(values.allergenIds, [NUTS]);
  // A typed name or restaurant is ignored: the body carries the dish's own name and no restaurant.
  const unchanged = validateDishForm({ ...values, name: 'Renamed', restaurant: { restaurantId: RETIRED_RESTAURANT_ID } }, { dish });
  assert.deepEqual(unchanged.body, { name: 'Hummus bowl', estimatedCalories: 420.5, proteinG: 15, carbsG: 40, fatG: null, price: 8.5, currency: 'USD' });
  assert.equal('allergenIds' in unchanged.body, false);
  assert.equal('restaurantId' in unchanged.body, false);
  const changed = validateDishForm({ ...values, allergenIds: [DAIRY, NUTS], price: '', currency: '' }, { dish });
  assert.deepEqual(changed.body.allergenIds, [DAIRY, NUTS]);
  assert.equal(changed.body.price, null);
  assert.deepEqual(validateDishForm({ ...values, allergenIds: [] }, { dish }).body.allergenIds, []);
});

test('the request body copies only the DTO fields and never ids, status, times or actor', () => {
  const extra = { restaurantId: RESTAURANT_ID, name: 'Wrap', estimatedCalories: 1, proteinG: null, carbsG: 2, fatG: 3, price: 4, currency: 'USD', allergenIds: [NUTS], dishId: DISH_ID, catalogStatus: 'Retired', lastUpdatedAt: 'x', retiredAt: 'y', actorUserId: 'z' };
  assert.deepEqual(Object.keys(dishRequestBody(ACTIONS.create, extra)), ['restaurantId', 'name', 'estimatedCalories', 'proteinG', 'carbsG', 'fatG', 'price', 'currency', 'allergenIds']);
  assert.deepEqual(Object.keys(dishRequestBody(ACTIONS.update, extra)), ['name', 'estimatedCalories', 'proteinG', 'carbsG', 'fatG', 'price', 'currency', 'allergenIds']);
  const { allergenIds, ...withoutAllergens } = extra;
  assert.equal('allergenIds' in dishRequestBody(ACTIONS.update, withoutAllergens), false);
  // Create always declares allergens (an empty list when none).
  assert.deepEqual(dishRequestBody(ACTIONS.create, withoutAllergens).allergenIds, []);
});

test('results map 201/200, 400, 401, 403, 404, 409, 503 and connection loss', () => {
  assert.match(describeMutationResult(ACTIONS.create, { status: 201, body: { name: 'Wrap' } }).title, /Wrap was created/);
  assert.equal(describeMutationResult(ACTIONS.create, { status: 200, body: {} }).ok, false);
  assert.match(describeMutationResult(ACTIONS.update, { status: 200, body: { name: 'Wrap' } }).title, /Wrap was saved/);
  assert.match(describeMutationResult(ACTIONS.retire, { status: 200, body: { name: 'Wrap' } }).title, /retired/);
  const invalid = describeMutationResult(ACTIONS.create, problem(400, 'Check the dish details.', { price: ['Use a price from 0 with up to 2 decimals.'], AllergenIds: ['Choose up to 30 known allergens.'], restaurantId: ['Choose a restaurant.'], status: ['x'] }));
  assert.equal(invalid.invalid, true);
  assert.deepEqual(invalid.errors, { price: 'Use a price from 0 with up to 2 decimals.', allergenIds: 'Choose up to 30 known allergens.', restaurantId: 'Choose a restaurant.' });
  assert.equal(describeMutationResult(ACTIONS.update, problem(401, 'x')).unauthorized, true);
  assert.equal(describeMutationResult(ACTIONS.update, problem(403, 'x')).title, DISH_MESSAGES.forbidden);
  const missing = describeMutationResult(ACTIONS.update, problem(404, 'This dish was not found.'));
  assert.equal(missing.notFound, true);
  assert.equal(missing.refresh, true);
  // 409 shows the server's reason: a retired restaurant, a blocked rename, an already retired dish.
  for (const reason of ['This restaurant is retired. Reactivate the restaurant first.', DISH_MESSAGES.nameLocked, 'This dish is already retired.']) {
    const conflict = describeMutationResult(ACTIONS.reactivate, problem(409, reason));
    assert.equal(conflict.title, reason);
    assert.equal(conflict.conflict, true);
    assert.equal(conflict.refresh, true);
  }
  assert.equal(describeMutationResult(ACTIONS.reactivate, { status: 409, body: null }).title, DISH_MESSAGES.conflict.reactivate);
  const unavailable = describeMutationResult(ACTIONS.create, problem(503, 'x'));
  assert.equal(unavailable.unavailable, true);
  assert.equal(unavailable.title, DISH_MESSAGES.unavailable);
  assert.equal(describeMutationResult(ACTIONS.create, { status: 0, networkError: 'offline' }).connection, true);
});

test('create sends one validated request and refreshes; repeated taps are ignored', async () => {
  let release;
  const pending = new Promise((resolve) => { release = resolve; });
  const { runner, calls } = harness(() => pending.then(() => ({ status: 201, body: { name: 'Falafel wrap' } })));
  const first = runner.run(ACTIONS.create, null, createForm());
  assert.deepEqual(await runner.run(ACTIONS.create, null, createForm()), { status: 'busy' });
  release();
  assert.equal((await first).outcome.ok, true);
  assert.equal(calls.submit.length, 1);
  assert.equal(calls.submit[0].body.restaurantId, RESTAURANT_ID);
  assert.equal(calls.refresh, 1);
  assert.deepEqual(calls.busy, [true, false]);
});

test('invalid forms and retired dishes are refused without a request', async () => {
  const { runner, calls } = harness({ status: 201, body: {} });
  const invalid = await runner.run(ACTIONS.create, null, createForm({ price: '5', currency: '' }));
  assert.equal(invalid.status, 'invalid');
  assert.equal(invalid.errors.currency, DISH_MESSAGES.priceCurrency);
  const blocked = await runner.run(ACTIONS.update, retired(), dishFormValues(retired()));
  assert.equal(blocked.outcome.title, DISH_MESSAGES.conflict.update);
  assert.equal(calls.submit.length, 0);
});

test('retire and reactivate ask first; cancelling sends nothing; a retired restaurant reason is shown', async () => {
  const cancelled = harness({ status: 200, body: {} }, { confirmAnswer: false });
  assert.deepEqual(await cancelled.runner.run(ACTIONS.retire, active()), { status: 'cancelled' });
  assert.equal(cancelled.calls.submit.length, 0);
  assert.equal(cancelled.calls.confirm[0].title, 'Retire dish?');
  assert.match(cancelled.calls.confirm[0].body, /Hummus bowl/);

  const confirmed = harness({ status: 200, body: { name: 'Hummus bowl' } });
  await confirmed.runner.run(ACTIONS.retire, active());
  assert.deepEqual(confirmed.calls.submit, [{ action: 'retire', dishId: DISH_ID, body: null }]);

  const reason = 'This restaurant is retired. Reactivate the restaurant first.';
  const refused = harness(problem(409, reason));
  const result = await refused.runner.run(ACTIONS.reactivate, retired());
  assert.equal(refused.calls.confirm[0].confirm, 'Reactivate');
  assert.match(refused.calls.confirm[0].body, /restaurant is retired/);
  assert.deepEqual(refused.calls.submit, [{ action: 'reactivate', dishId: RETIRED_DISH_ID, body: null }]);
  assert.equal(result.outcome.title, reason);
  assert.equal(refused.calls.refresh, 1);
  assert.equal(confirmation('delete', active()), null);
});

test('a thrown request is reported as a connection loss and the list is refreshed', async () => {
  const { runner, calls } = harness(() => { throw new Error('boom'); });
  assert.equal((await runner.run(ACTIONS.retire, active())).outcome.connection, true);
  assert.equal(calls.refresh, 1);
});

test('the dish API module sends GET, one POST create, one PUT and status POSTs only; admin.js is unchanged', () => {
  const api = read('api/adminDishes.js');
  assert.match(api, /request\(`\/api\/admin\/dishes\$\{adminDishesQuery\(filters\)\}`, \{ token \}\)/);
  assert.match(api, /request\('\/api\/admin\/dishes', \{ method: 'POST', token, body: dishRequestBody\(action, body\), retry: false \}\)/);
  assert.match(api, /request\(path, \{ method: 'PUT', token, body: dishRequestBody\(action, body\), retry: false \}\)/);
  assert.match(api, /return request\(path, \{ method: 'POST', token, retry: false \}\)/);
  assert.equal((api.match(/method: 'PUT'/g) || []).length, 1);
  assert.equal((api.match(/method: 'POST'/g) || []).length, 2);
  assert.doesNotMatch(api, /'DELETE'|catalogStatus|lastUpdatedAt|retiredAt|actor[A-Z]/);
  assert.doesNotMatch(read('api/admin.js'), /dish/i);
});

test('the screen is reachable after Restaurants, never renames, moves or deletes', () => {
  const home = read('components/SystemAdminHome.js');
  // Dishes is the first Platform management entry in the Admin side menu; Restaurants is a bottom tab.
  assert.match(home, /<SideMenu visible=\{menuOpen\}[^\n]*sections=\{ADMIN_MENU_SECTIONS\}/);
  assert.equal((home.match(/label: 'Dishes', href: '\/admin\/dishes'/g) || []).length, 1);
  const nav = require('./bottomNav');
  assert.ok(nav.SYSTEM_ADMIN_NAV_TABS.some((tab) => tab.href === '/admin/restaurants'));
  const screen = read('app/admin/dishes.js');
  assert.match(screen, /from '\.\.\/\.\.\/api\/adminDishes'/);
  assert.match(screen, /listAdminRestaurants\(session\.accessToken, \{ \.\.\.query, status: activeOnly \? 'Active' : null/);
  assert.match(screen, /getProfileOptions\(session\.accessToken\)/);
  assert.match(screen, /router\.replace\('\/sign-in\?expired=1'\)/);
  assert.match(screen, /accessibilityLabel="Loading dishes"/);
  assert.match(screen, /DISH_MESSAGES\.nameLocked/);
  assert.match(screen, /DISH_MESSAGES\.restaurantLocked/);
  // The name field exists only in the create branch.
  assert.equal((screen.match(/label="Dish name"/g) || []).length, 1);
  assert.ok(screen.indexOf('label="Dish name"') < screen.indexOf('DISH_MESSAGES.nameLocked'));
  assert.doesNotMatch(screen, /title="Delete|'DELETE'/);
});

test('the test runner includes this file', () => {
  const pkg = JSON.parse(fs.readFileSync(path.join(__dirname, '..', '..', 'package.json'), 'utf8'));
  assert.match(pkg.scripts.test, /src\/lib\/adminDishesUi\.test\.js/);
});
