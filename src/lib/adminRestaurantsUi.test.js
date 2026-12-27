const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACTIONS,
  RESTAURANT_MESSAGES,
  STATUS_FILTERS,
  adminRestaurantsQuery,
  confirmation,
  createRestaurantRunner,
  describeMutationResult,
  emptyRestaurantMessage,
  pickRestaurantList,
  restaurantActions,
  restaurantPageLabel,
  restaurantPath,
  restaurantRows,
  restaurantTone,
  validateRestaurantForm,
} = require('./adminRestaurantsUi.js');

const read = (relative) => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');

// Shapes as Controllers/AdminRestaurantsController.cs serializes them (camelCase).
const ACTIVE_ID = 'b0000000-0000-4000-8000-000000000001';
const RETIRED_ID = 'b0000000-0000-4000-8000-000000000002';
const listBody = (overrides = {}) => ({
  items: [
    { restaurantId: ACTIVE_ID, name: 'Cedar Grill', location: 'Hamra Street', externalReference: 'osm:node/42', catalogStatus: 'Active', retiredAt: null, dishCount: 3 },
    { restaurantId: RETIRED_ID, name: 'Old Diner', location: null, externalReference: null, catalogStatus: 'Retired', retiredAt: '2026-12-20T10:00:00Z', dishCount: 0 },
  ],
  page: 1,
  pageSize: 25,
  totalCount: 2,
  totalPages: 1,
  ...overrides,
});
const list = () => pickRestaurantList(listBody());
const active = () => list().items[0];
const retired = () => list().items[1];
const problem = (status, title, errors) => ({ status, body: { status, title, ...(errors ? { errors } : {}) }, networkError: null });

function harness(response, { confirmAnswer = true } = {}) {
  const calls = { submit: [], refresh: 0, busy: [], confirm: [] };
  const runner = createRestaurantRunner({
    submit: async (action, restaurant, body) => {
      calls.submit.push({ action, restaurantId: restaurant?.restaurantId ?? null, body });
      return typeof response === 'function' ? response() : response;
    },
    refresh: async () => {
      calls.refresh += 1;
    },
    confirm: async (question) => {
      calls.confirm.push(question);
      return confirmAnswer;
    },
    onBusyChange: (value) => calls.busy.push(value),
  });
  return { runner, calls };
}

test('the list query carries only a valid search, a known status and a safe page', () => {
  assert.equal(adminRestaurantsQuery({}), '?page=1&pageSize=25');
  assert.equal(adminRestaurantsQuery({ search: ' Hamra & Co ', status: 'Retired', page: 2, pageSize: 25 }), '?search=Hamra%20%26%20Co&status=Retired&page=2&pageSize=25');
  assert.equal(adminRestaurantsQuery({ search: 'a'.repeat(101), status: 'Deleted', page: 0, pageSize: 500 }), '?page=1&pageSize=25');
  assert.equal(adminRestaurantsQuery({ status: 'Active' }), '?status=Active&page=1&pageSize=25');
  assert.deepEqual(STATUS_FILTERS.map((option) => option.value), [null, 'Active', 'Retired']);
});

test('the directory shows name, location, status, retirement time, dish count and the read-only import reference', () => {
  const page = list();
  assert.equal(page.items.length, 2);
  assert.equal(restaurantPageLabel(page), 'Page 1 of 1 · 2 restaurants');
  assert.deepEqual(restaurantRows(active(), 'en-GB'), [
    ['Location', 'Hamra Street'], ['Status', 'Active'], ['Dishes', '3'], ['Import reference', 'osm:node/42'],
  ]);
  const rows = Object.fromEntries(restaurantRows(retired(), 'en-GB'));
  assert.equal(rows.Location, RESTAURANT_MESSAGES.notSet);
  assert.equal(rows.Status, 'Retired');
  assert.equal(rows['Retired on'], '20 Dec 2026');
  assert.equal(rows.Dishes, '0');
  assert.equal('Import reference' in rows, false);
  assert.equal(restaurantTone(active()), 'success');
  assert.equal(restaurantTone(retired()), 'failed');
});

test('malformed items are dropped and an unknown status is never shown as retired', () => {
  const page = pickRestaurantList(listBody({
    items: [
      { restaurantId: 'not-a-guid', name: 'Bad' },
      { restaurantId: ACTIVE_ID, name: '  ', catalogStatus: 'Deleted', retiredAt: '2026-01-01T00:00:00Z', dishCount: -4 },
    ],
    totalCount: 2,
  }));
  assert.equal(page.items.length, 1);
  assert.equal(page.items[0].name, 'Unnamed restaurant');
  assert.equal(page.items[0].catalogStatus, 'Active');
  assert.equal(page.items[0].retiredAt, null);
  assert.equal(page.items[0].dishCount, 0);
  assert.equal(pickRestaurantList({ items: 'x' }), null);
  assert.equal(pickRestaurantList(null), null);
  const paged = pickRestaurantList(listBody({ page: 2, totalPages: 3, totalCount: 60 }));
  assert.equal(paged.hasPrevious, true);
  assert.equal(paged.hasNext, true);
});

test('empty states follow the search and the status filter', () => {
  assert.equal(emptyRestaurantMessage({}), RESTAURANT_MESSAGES.noRestaurants);
  assert.equal(emptyRestaurantMessage({ search: 'zz' }), RESTAURANT_MESSAGES.noMatches);
  assert.equal(emptyRestaurantMessage({ status: 'Active' }), RESTAURANT_MESSAGES.noActive);
  assert.equal(emptyRestaurantMessage({ status: 'Retired', search: 'zz' }), RESTAURANT_MESSAGES.noRetired);
  assert.equal(restaurantPageLabel(pickRestaurantList(listBody({ items: [], totalCount: 0, totalPages: 0 }))), 'No restaurants');
});

test('active restaurants can be edited or retired; retired ones only reactivated; nothing is ever deleted', () => {
  assert.deepEqual(restaurantActions(active()), [ACTIONS.update, ACTIONS.retire]);
  assert.deepEqual(restaurantActions(retired()), [ACTIONS.reactivate]);
  assert.equal(Object.values(ACTIONS).includes('delete'), false);
  assert.equal(restaurantPath(ACTIVE_ID, ACTIONS.update), `/api/admin/restaurants/${ACTIVE_ID}`);
  assert.equal(restaurantPath(ACTIVE_ID, ACTIONS.retire), `/api/admin/restaurants/${ACTIVE_ID}/retire`);
  assert.equal(restaurantPath(RETIRED_ID, ACTIONS.reactivate), `/api/admin/restaurants/${RETIRED_ID}/reactivate`);
  assert.equal(restaurantPath('../users', ACTIONS.retire), null);
  assert.equal(restaurantPath(ACTIVE_ID, 'delete'), null);
});

test('the form applies only the backend rules and its body holds only name and location', () => {
  assert.deepEqual(validateRestaurantForm({ name: '  Cedar  Grill ', location: '  Hamra ' }), { ok: true, body: { name: 'Cedar  Grill', location: 'Hamra' } });
  assert.deepEqual(validateRestaurantForm({ name: 'Cedar', location: '   ' }), { ok: true, body: { name: 'Cedar' } });
  // Editing sends location null so a blank location clears it.
  assert.deepEqual(validateRestaurantForm({ name: 'Cedar', location: '' }, { editing: true }), { ok: true, body: { name: 'Cedar', location: null } });
  assert.equal(validateRestaurantForm({ name: '' }).errors.name, RESTAURANT_MESSAGES.nameRequired);
  assert.equal(validateRestaurantForm({ name: 'a'.repeat(161) }).errors.name, RESTAURANT_MESSAGES.nameLength);
  assert.equal(validateRestaurantForm({ name: 'a'.repeat(160) }).ok, true);
  assert.equal(validateRestaurantForm({ name: 'Bad\u0007name' }).errors.name, RESTAURANT_MESSAGES.nameControl);
  assert.equal(validateRestaurantForm({ name: 'Cedar', location: 'Line\nbreak' }).errors.location, RESTAURANT_MESSAGES.locationControl);
  // No invented rules: one-character names, duplicate names and long locations are accepted.
  assert.equal(validateRestaurantForm({ name: 'X' }).ok, true);
  assert.equal(validateRestaurantForm({ name: 'Cedar', location: 'L'.repeat(5000) }).ok, true);
  // Extra fields given to the form never reach the body.
  const extra = validateRestaurantForm({ name: 'Cedar', location: 'Hamra', externalReference: 'osm:1', catalogStatus: 'Retired', restaurantId: ACTIVE_ID });
  assert.deepEqual(Object.keys(extra.body), ['name', 'location']);
});

test('results map 201/200, 400, 401, 403, 404, 409, 503 and connection loss to clear messages', () => {
  const created = describeMutationResult(ACTIONS.create, { status: 201, body: { name: 'Cedar Grill' }, networkError: null });
  assert.equal(created.ok, true);
  assert.equal(created.kind, 'success');
  assert.match(created.title, /Cedar Grill was created/);
  assert.equal(created.refresh, true);
  assert.match(describeMutationResult(ACTIONS.update, { status: 200, body: { name: 'Cedar' } }).title, /Cedar was saved/);
  assert.match(describeMutationResult(ACTIONS.retire, { status: 200, body: { name: 'Cedar' } }).title, /retired.*no longer offered/);
  assert.match(describeMutationResult(ACTIONS.reactivate, { status: 200, body: { name: 'Cedar' } }).title, /reactivated/);
  // A create answered 200 is not treated as created.
  assert.equal(describeMutationResult(ACTIONS.create, { status: 200, body: { name: 'Cedar' } }).ok, false);

  const invalid = describeMutationResult(ACTIONS.create, problem(400, 'Check the restaurant details.', { name: ['Enter the restaurant name.'], Location: ['Remove control characters from the location.'], other: ['x'] }));
  assert.equal(invalid.invalid, true);
  assert.deepEqual(invalid.errors, { name: 'Enter the restaurant name.', location: 'Remove control characters from the location.' });
  assert.equal(invalid.refresh, false);

  assert.equal(describeMutationResult(ACTIONS.retire, problem(401, 'x')).unauthorized, true);
  const forbidden = describeMutationResult(ACTIONS.retire, problem(403, 'x'));
  assert.equal(forbidden.forbidden, true);
  assert.equal(forbidden.title, RESTAURANT_MESSAGES.forbidden);
  const missing = describeMutationResult(ACTIONS.update, problem(404, 'This restaurant was not found.'));
  assert.equal(missing.notFound, true);
  assert.equal(missing.refresh, true);
  // 409 shows the server's reason and refreshes (another administrator may have changed it).
  const conflict = describeMutationResult(ACTIONS.update, problem(409, 'Reactivate this restaurant before editing it.'));
  assert.equal(conflict.conflict, true);
  assert.equal(conflict.title, 'Reactivate this restaurant before editing it.');
  assert.equal(conflict.refresh, true);
  assert.equal(describeMutationResult(ACTIONS.retire, { status: 409, body: null }).title, RESTAURANT_MESSAGES.conflict.retire);
  assert.equal(describeMutationResult(ACTIONS.reactivate, problem(503, 'x')).title, RESTAURANT_MESSAGES.unavailable);
  const lost = describeMutationResult(ACTIONS.create, { status: 0, body: null, networkError: 'offline' });
  assert.equal(lost.connection, true);
  assert.equal(lost.refresh, true);
});

test('create sends only the validated body once and refreshes; repeated taps are ignored', async () => {
  let release;
  const pending = new Promise((resolve) => { release = resolve; });
  const { runner, calls } = harness(() => pending.then(() => ({ status: 201, body: { name: 'Cedar' }, networkError: null })));
  const first = runner.run(ACTIONS.create, null, { name: ' Cedar ', location: '' });
  assert.deepEqual(await runner.run(ACTIONS.create, null, { name: 'Cedar' }), { status: 'busy' });
  release();
  const result = await first;
  assert.equal(result.outcome.ok, true);
  assert.deepEqual(calls.submit, [{ action: 'create', restaurantId: null, body: { name: 'Cedar' } }]);
  assert.equal(calls.refresh, 1);
  assert.deepEqual(calls.busy, [true, false]);
  assert.equal(calls.confirm.length, 0);
});

test('an invalid form is refused without a request', async () => {
  const { runner, calls } = harness({ status: 201, body: {} });
  const result = await runner.run(ACTIONS.create, null, { name: '   ' });
  assert.equal(result.status, 'invalid');
  assert.equal(result.errors.name, RESTAURANT_MESSAGES.nameRequired);
  assert.equal(calls.submit.length, 0);
});

test('edit sends name and location (null clears it) for an active restaurant only', async () => {
  const { runner, calls } = harness({ status: 200, body: { name: 'Cedar House' } });
  const result = await runner.run(ACTIONS.update, active(), { name: 'Cedar House', location: ' ' });
  assert.equal(result.outcome.ok, true);
  assert.deepEqual(calls.submit, [{ action: 'update', restaurantId: ACTIVE_ID, body: { name: 'Cedar House', location: null } }]);

  // A retired restaurant is never sent for editing; the screen explains that it must be reactivated first.
  const blocked = harness({ status: 200, body: {} });
  const refused = await blocked.runner.run(ACTIONS.update, retired(), { name: 'Old Diner 2' });
  assert.equal(refused.outcome.conflict, true);
  assert.equal(refused.outcome.title, RESTAURANT_MESSAGES.conflict.update);
  assert.equal(blocked.calls.submit.length, 0);
});

test('retire and reactivate ask first; cancelling sends nothing', async () => {
  const cancelled = harness({ status: 200, body: { name: 'Cedar Grill' } }, { confirmAnswer: false });
  assert.deepEqual(await cancelled.runner.run(ACTIONS.retire, active()), { status: 'cancelled' });
  assert.equal(cancelled.calls.submit.length, 0);
  assert.equal(cancelled.calls.confirm[0].title, 'Retire restaurant?');
  assert.match(cancelled.calls.confirm[0].body, /Cedar Grill/);
  assert.match(cancelled.calls.confirm[0].body, /kept/);

  const confirmed = harness({ status: 200, body: { name: 'Cedar Grill' } });
  const result = await confirmed.runner.run(ACTIONS.retire, active());
  assert.equal(result.outcome.ok, true);
  assert.deepEqual(confirmed.calls.submit, [{ action: 'retire', restaurantId: ACTIVE_ID, body: null }]);
  assert.equal(confirmed.calls.refresh, 1);

  const reactivate = harness({ status: 200, body: { name: 'Old Diner' } });
  await reactivate.runner.run(ACTIONS.reactivate, retired());
  assert.equal(reactivate.calls.confirm[0].confirm, 'Reactivate');
  assert.deepEqual(reactivate.calls.submit, [{ action: 'reactivate', restaurantId: RETIRED_ID, body: null }]);
  assert.equal(confirmation('delete', active()), null);
});

test('a 409 after confirming refreshes the list and shows the server reason', async () => {
  const { runner, calls } = harness(problem(409, 'This restaurant is already retired.'));
  const result = await runner.run(ACTIONS.retire, active());
  assert.equal(result.outcome.title, 'This restaurant is already retired.');
  assert.equal(calls.refresh, 1);
});

test('a thrown request is reported as a connection loss and the list is refreshed', async () => {
  const { runner, calls } = harness(() => { throw new Error('boom'); });
  const result = await runner.run(ACTIONS.reactivate, retired());
  assert.equal(result.outcome.connection, true);
  assert.equal(calls.refresh, 1);
  assert.deepEqual(calls.busy, [true, false]);
});

test('the API never sends ExternalReference, status, times or ids, retries nothing and has no delete', () => {
  const api = read('api/adminRestaurants.js');
  assert.doesNotMatch(api, /'DELETE'/);
  assert.equal((api.match(/method: 'PUT'/g) || []).length, 1);
  assert.equal((api.match(/method: 'POST'/g) || []).length, 2);
  // The shared admin API file is unchanged: no restaurant calls were added to it.
  assert.doesNotMatch(read('api/admin.js'), /restaurant/i);
  const start = api.indexOf('export async function changeAdminRestaurant');
  const block = api.slice(start, api.indexOf('\n}\n', start));
  assert.ok(start > 0);
  assert.doesNotMatch(block, /externalReference|catalogStatus|retiredAt|restaurantId:|actor|DELETE/i);
  assert.match(block, /method: 'POST', token, body: payload, retry: false/);
  assert.match(block, /method: 'PUT', token, body: \{ name: body\?\.name, location: body\?\.location \?\? null \}, retry: false/);
  assert.match(block, /return request\(path, \{ method: 'POST', token, retry: false \}\)/);
  assert.match(api, /request\(`\/api\/admin\/restaurants\$\{adminRestaurantsQuery\(filters\)\}`, \{ token \}\)/);
});

test('the screen is reachable from the System Admin home and offers no delete', () => {
  const screen = read('app/admin/restaurants.js');
  // A System Administrator bottom-navigation tab (once), not a Home tile.
  const nav = require('./bottomNav');
  assert.equal(nav.SYSTEM_ADMIN_NAV_TABS.filter((tab) => tab.href === '/admin/restaurants').length, 1);
  assert.equal(nav.activeTabFor('/admin/restaurants', 'systemAdmin')?.label, 'Restaurants');
  assert.match(screen, /listAdminRestaurants\(session\.accessToken/);
  assert.match(screen, /from '\.\.\/\.\.\/api\/adminRestaurants'/);
  assert.match(screen, /changeAdminRestaurant\(session\.accessToken, action, restaurant\?\.restaurantId, body\)/);
  assert.match(screen, /router\.replace\('\/sign-in\?expired=1'\)/);
  assert.match(screen, /accessibilityLabel="Loading restaurants"/);
  assert.match(screen, /Search by name or location/);
  assert.doesNotMatch(screen, /title="Delete|title=\{?'Delete|'DELETE'|externalReference:/);
  // The import reference is only displayed, never an input.
  assert.doesNotMatch(screen, /label="Import reference/);
});

test('the test runner includes this file', () => {
  const pkg = JSON.parse(fs.readFileSync(path.join(__dirname, '..', '..', 'package.json'), 'utf8'));
  assert.match(pkg.scripts.test, /src\/lib\/adminRestaurantsUi\.test\.js/);
});
