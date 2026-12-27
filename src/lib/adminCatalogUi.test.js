const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  ACTIONS,
  KINDS,
  catalogActions,
  catalogPath,
  catalogQuery,
  catalogRequestBody,
  createCatalogRunner,
  describeListResult,
  describeMutationResult,
  foodFormValues,
  mealFormValues,
  mealRows,
  pickCatalogList,
  validateFoodForm,
  validateMealForm,
} = require('./adminCatalogUi.js');

const root = path.join(__dirname, '..', '..');
const read = (file) => fs.readFileSync(path.join(root, file), 'utf8');
const id = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const { food: FOOD, meal: MEAL } = KINDS;

// Same shapes as AdminFoodSummary and AdminMealSummary (camelCase JSON).
const foodItem = (overrides = {}) => ({
  foodId: id(1), name: 'Oats', caloriesPer100g: 389, proteinPer100g: 16.9, carbsPer100g: 66.3, fatPer100g: 6.9,
  catalogStatus: 'Active', retiredAt: null, allergens: [{ allergenId: id(50), name: 'Gluten' }], ...overrides,
});
const mealItem = (overrides = {}) => ({
  mealId: id(10), name: 'Porridge', mealType: 'Breakfast', calories: 300, proteinG: 10, carbsG: 50, fatG: 6,
  servingSize: '1 bowl', instructions: 'Cook.\nServe.', catalogStatus: 'Active', retiredAt: null,
  ingredients: [{ foodId: id(1), foodName: 'Oats', quantityGrams: 80, foodCatalogStatus: 'Active' }],
  allergens: [{ allergenId: id(50), name: 'Gluten' }], dietaryPreferences: [{ id: id(60), name: 'Vegetarian' }],
  cuisines: [], hasRetiredIngredients: false, usedInHistory: false, ...overrides,
});
const page = (items) => ({ items, page: 1, pageSize: 20, totalCount: items.length, totalPages: 1 });

test('query and paths: known status, safe page, ids only when well formed', () => {
  assert.equal(catalogQuery({ search: ' oat ', status: 'Retired', page: 2 }), '?search=oat&status=Retired&page=2&pageSize=25');
  assert.equal(catalogQuery({ status: 'Deleted', page: -1 }), '?page=1&pageSize=25');
  assert.equal(catalogPath(FOOD, null, ACTIONS.create), '/api/admin/foods');
  assert.equal(catalogPath(MEAL, id(10), ACTIONS.update), `/api/admin/meals/${id(10)}`);
  assert.equal(catalogPath(MEAL, id(10), ACTIONS.retire), `/api/admin/meals/${id(10)}/retire`);
  assert.equal(catalogPath(FOOD, '../x', ACTIONS.reactivate), null);
  assert.equal(catalogPath(FOOD, id(1), 'delete'), null);
});

test('lists are parsed for both kinds and malformed items are dropped', () => {
  const foods = pickCatalogList(FOOD, page([foodItem(), { foodId: 'bad' }]));
  assert.equal(foods.items.length, 1);
  assert.deepEqual(foods.items[0].allergens, [{ id: id(50), name: 'Gluten' }]);
  const meals = pickCatalogList(MEAL, page([mealItem({ usedInHistory: true })]));
  assert.equal(meals.items[0].usedInHistory, true);
  assert.equal(meals.items[0].ingredients[0].foodName, 'Oats');
  assert.equal(pickCatalogList(FOOD, {}), null);
});

test('list results map ok, session, forbidden, unavailable and connection', () => {
  assert.equal(describeListResult(FOOD, { status: 200, body: page([foodItem()]) }).ok, true);
  assert.equal(describeListResult(FOOD, { status: 401 }).unauthorized, true);
  assert.equal(describeListResult(MEAL, { status: 403 }).title, MEAL.messages.forbidden);
  assert.equal(describeListResult(MEAL, { status: 503 }).unavailable, true);
  assert.equal(describeListResult(FOOD, { status: 0, networkError: 'offline' }).connection, true);
});

test('food form: create requires allergens list; edit sends allergens only when changed', () => {
  const created = validateFoodForm({ ...foodFormValues(null), name: ' Rice ', caloriesPer100g: '130' });
  assert.deepEqual(created, { ok: true, body: { name: 'Rice', caloriesPer100g: 130, proteinPer100g: null, carbsPer100g: null, fatPer100g: null, allergenIds: [] } });
  const food = pickCatalogList(FOOD, page([foodItem()])).items[0];
  const edited = validateFoodForm({ ...foodFormValues(food), fatPer100g: '7' }, { food });
  assert.equal('allergenIds' in edited.body, false);
  assert.deepEqual(validateFoodForm({ ...foodFormValues(food), allergenIds: [] }, { food }).body.allergenIds, []);
  const bad = validateFoodForm({ name: '', caloriesPer100g: '-1', proteinPer100g: '1.234' });
  assert.deepEqual(Object.keys(bad.errors).sort(), ['caloriesPer100g', 'name', 'proteinPer100g']);
});

test('meal form: BR-116 ingredients, meal type, quantities and distinct foods', () => {
  const blank = { ...mealFormValues(null), name: 'Salad', mealType: 'Lunch' };
  assert.equal(validateMealForm(blank).errors.ingredients, MEAL.messages.ingredientsRequired);
  assert.equal(validateMealForm({ ...blank, mealType: 'Brunch', ingredients: [] }).errors.mealType, MEAL.messages.mealType);
  const oats = { foodId: id(1), foodName: 'Oats', foodCatalogStatus: 'Active' };
  assert.equal(validateMealForm({ ...blank, ingredients: [{ ...oats, quantity: '0' }] }).errors.ingredients, MEAL.messages.quantity);
  assert.equal(validateMealForm({ ...blank, ingredients: [{ ...oats, quantity: '5' }, { ...oats, quantity: '6' }] }).errors.ingredients, MEAL.messages.ingredientsDistinct);
  assert.equal(validateMealForm({ ...blank, instructions: 'a\u0007b', ingredients: [{ ...oats, quantity: '5' }] }).errors.instructions, MEAL.messages.instructions);
  const ok = validateMealForm({ ...blank, instructions: 'Mix.\nServe.', ingredients: [{ ...oats, quantity: '120.5' }] });
  assert.deepEqual(ok.body, {
    name: 'Salad', mealType: 'Lunch', calories: null, proteinG: null, carbsG: null, fatG: null, servingSize: null,
    instructions: 'Mix.\nServe.', ingredients: [{ foodId: id(1), quantityGrams: 120.5 }], dietaryPreferenceIds: [], cuisineIds: [],
  });
});

test('meal edit: unchanged lists are omitted; a retired ingredient may stay but not be added or changed', () => {
  const meal = pickCatalogList(MEAL, page([mealItem({ ingredients: [{ foodId: id(1), foodName: 'Oats', quantityGrams: 80, foodCatalogStatus: 'Retired' }] })])).items[0];
  const kept = validateMealForm({ ...mealFormValues(meal), calories: '310' }, { meal });
  assert.equal(kept.ok, true);
  assert.equal('ingredients' in kept.body || 'dietaryPreferenceIds' in kept.body || 'cuisineIds' in kept.body, false);
  const changed = mealFormValues(meal);
  changed.ingredients[0].quantity = '90';
  assert.equal(validateMealForm(changed, { meal }).errors.ingredients, MEAL.messages.retiredIngredient);
  assert.equal(validateMealForm({ ...mealFormValues(meal), ingredients: [] }, { meal }).errors.ingredients, MEAL.messages.ingredientsCount);
});

test('request bodies copy known fields only; create always declares lists', () => {
  const food = catalogRequestBody(FOOD, ACTIONS.create, { name: 'A', catalogStatus: 'Retired', foodId: id(9) });
  assert.deepEqual(food, { name: 'A', caloriesPer100g: null, proteinPer100g: null, carbsPer100g: null, fatPer100g: null, allergenIds: [] });
  const meal = catalogRequestBody(MEAL, ACTIONS.update, { name: 'B', mealType: 'Dinner', usedInHistory: true, ingredients: [{ foodId: id(1), quantityGrams: 5, foodName: 'x' }] });
  assert.deepEqual(Object.keys(meal), ['name', 'mealType', 'calories', 'proteinG', 'carbsG', 'fatG', 'servingSize', 'instructions', 'ingredients']);
  assert.deepEqual(meal.ingredients, [{ foodId: id(1), quantityGrams: 5 }]);
});

test('actions: retired items reactivate only; meals used in history cannot be edited (BR-115)', () => {
  const [meal] = pickCatalogList(MEAL, page([mealItem({ usedInHistory: true })])).items;
  assert.deepEqual(catalogActions(MEAL, meal), [ACTIONS.retire]);
  assert.deepEqual(catalogActions(FOOD, { catalogStatus: 'Active' }), [ACTIONS.update, ACTIONS.retire]);
  assert.deepEqual(catalogActions(FOOD, { catalogStatus: 'Retired' }), [ACTIONS.reactivate]);
  assert.ok(mealRows(meal).some(([label, value]) => label === 'Used in plans or food logs' && value.startsWith('Yes')));
});

test('mutation results map every status, keep server field errors and the 409 reason', () => {
  assert.equal(describeMutationResult(FOOD, ACTIONS.create, { status: 201, body: { name: 'Rice' } }).title, FOOD.messages.done.create('Rice'));
  assert.equal(describeMutationResult(FOOD, ACTIONS.create, { status: 200, body: {} }).ok, false);
  const invalid = describeMutationResult(MEAL, ACTIONS.create, { status: 400, body: { title: 'Check the meal details.', errors: { Ingredients: ['Choose active foods for new or changed ingredients.'], __retiredIngredient: [] } } });
  assert.deepEqual(invalid.errors, { ingredients: 'Choose active foods for new or changed ingredients.' });
  const conflict = describeMutationResult(MEAL, ACTIONS.update, { status: 409, body: { title: MEAL.messages.usedInHistory } });
  assert.equal(conflict.title, MEAL.messages.usedInHistory);
  assert.equal(conflict.refresh, true);
  assert.equal(describeMutationResult(FOOD, ACTIONS.retire, { status: 404 }).notFound, true);
  assert.equal(describeMutationResult(FOOD, ACTIONS.retire, { status: 403 }).forbidden, true);
  assert.equal(describeMutationResult(FOOD, ACTIONS.retire, { status: 401 }).unauthorized, true);
  assert.equal(describeMutationResult(FOOD, ACTIONS.retire, { status: 503 }).title, FOOD.messages.unavailable);
  assert.equal(describeMutationResult(FOOD, ACTIONS.retire, { status: 0, networkError: 'x' }).connection, true);
  assert.equal(describeMutationResult(FOOD, ACTIONS.retire, { status: 500 }).kind, 'danger');
});

test('runner: confirm before retiring, one change at a time, no request for blocked edits', async () => {
  const calls = [];
  let release;
  let refreshed = 0;
  const runner = createCatalogRunner(MEAL, {
    confirm: async () => true,
    refresh: () => { refreshed += 1; },
    submit: (action, item, body) => {
      calls.push([action, item.mealId, body]);
      return new Promise((resolve) => { release = () => resolve({ status: 200, body: { name: item.name } }); });
    },
  });
  const [used] = pickCatalogList(MEAL, page([mealItem({ usedInHistory: true })])).items;
  assert.equal((await runner.run(ACTIONS.update, used, mealFormValues(used))).outcome.title, MEAL.messages.usedInHistory);
  const first = runner.run(ACTIONS.retire, used);
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal((await runner.run(ACTIONS.retire, used)).status, 'busy');
  release();
  assert.equal((await first).outcome.ok, true);
  assert.deepEqual(calls, [['retire', id(10), null]]);
  assert.equal(refreshed, 1);
  const cancelled = createCatalogRunner(FOOD, { confirm: async () => false, submit: () => assert.fail('no request') });
  assert.equal((await cancelled.run(ACTIONS.reactivate, { foodId: id(1), catalogStatus: 'Retired' })).status, 'cancelled');
});

test('screens and home: routes, endpoints, no retry on changes, no delete', () => {
  const api = read('src/api/adminCatalog.js');
  assert.match(api, /retry: false/);
  assert.doesNotMatch(api, /DELETE/);
  const home = read('src/components/SystemAdminHome.js');
  // In the Admin side menu's Platform management section.
  assert.match(home, /<SideMenu visible=\{menuOpen\}[^\n]*sections=\{ADMIN_MENU_SECTIONS\}/);
  assert.match(home, /key: 'management',\s+title: 'Platform management'/);
  assert.match(home, /label: 'Foods', href: '\/admin\/foods'/);
  assert.match(home, /label: 'Meals and recipes', href: '\/admin\/meals'/);
  assert.match(read('src/app/admin/foods.js'), /kindKey="food"/);
  const meals = read('src/app/admin/meals.js');
  assert.match(meals, /kindKey="meal"/);
  assert.match(meals, /status: CATALOG_STATUSES\.active/);
});
