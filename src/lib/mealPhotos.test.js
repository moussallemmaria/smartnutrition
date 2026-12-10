const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { MEAL_PHOTO_KEYS, mealPhotoKey, otherMealPhotoKey } = require('./mealPhotos');

test('meal photos: the second photo on a screen never repeats the first', () => {
  for (const type of ['Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink', 'Brunch', undefined]) {
    const other = otherMealPhotoKey(type);
    assert.ok(MEAL_PHOTO_KEYS.includes(other));
    assert.notEqual(other, mealPhotoKey(type));
  }
});

test('meal photos: each meal type maps to its photo', () => {
  assert.equal(mealPhotoKey('Breakfast'), 'breakfast');
  assert.equal(mealPhotoKey('Lunch'), 'lunch');
  assert.equal(mealPhotoKey('Dinner'), 'dinner');
  assert.equal(mealPhotoKey('Snack'), 'snack');
  assert.equal(mealPhotoKey('AfternoonSnack'), 'snack');
  assert.equal(mealPhotoKey('Drink'), 'drink');
});

test('meal photos: unknown or empty types fall back to the icon', () => {
  assert.equal(mealPhotoKey('Brunch'), null);
  assert.equal(mealPhotoKey(''), null);
  assert.equal(mealPhotoKey(undefined), null);
});

test('meal photos: every photo file exists and is wired in the component map', () => {
  const root = path.join(__dirname, '..', '..');
  const map = fs.readFileSync(path.join(root, 'src', 'components', 'mealPhotos.js'), 'utf8');
  for (const key of MEAL_PHOTO_KEYS) {
    assert.ok(fs.existsSync(path.join(root, 'assets', 'images', 'meals', `${key}.jpg`)), `${key}.jpg missing`);
    assert.ok(map.includes(`assets/images/meals/${key}.jpg`), `${key} not in component map`);
  }
});

test('dish photos: the slug follows the meal name', () => {
  const { dishPhotoSlug } = require('./mealPhotos');
  assert.equal(dishPhotoSlug("Za'atar pita with fresh vegetables"), 'zaatar-pita-with-fresh-vegetables');
  assert.equal(dishPhotoSlug('Za\u2019atar pita with fresh vegetables'), 'zaatar-pita-with-fresh-vegetables');
  assert.equal(dishPhotoSlug('Eggs with avocado, feta, and spinach'), 'eggs-with-avocado-feta-and-spinach');
  assert.equal(dishPhotoSlug('  Green Tea '), 'green-tea');
  assert.equal(dishPhotoSlug(undefined), '');
});

test('dish photos: every catalog meal has a photo file wired in the map', () => {
  const { dishPhotoSlug } = require('./mealPhotos');
  const root = path.join(__dirname, '..', '..');
  const seed = fs.readFileSync(path.join(root, 'Data', 'Model', 'MealCatalogSeed.cs'), 'utf8');
  const names = [...seed.matchAll(/new\(\d+, "([^"]+)", "(?:Breakfast|Lunch|Dinner|Snack|Drink)"/g)].map((m) => m[1]);
  assert.ok(names.length >= 69, `expected the catalog meals, found ${names.length}`);
  const map = fs.readFileSync(path.join(root, 'src', 'components', 'dishPhotoMap.js'), 'utf8');
  for (const name of names) {
    const slug = dishPhotoSlug(name);
    assert.ok(fs.existsSync(path.join(root, 'assets', 'images', 'meals', 'dishes', `${slug}.jpg`)), `photo missing for ${name}`);
    assert.ok(map.includes(`dishes/${slug}.jpg`), `${name} not in dishPhotoMap.js`);
  }
});

test('restaurant dish photos: the map points at real files, every file is used, and Barbar display names resolve', () => {
  const root = path.join(__dirname, '..', '..');
  const mapText = fs.readFileSync(path.join(root, 'src', 'components', 'restaurantDishPhotoMap.js'), 'utf8');
  const entries = [...mapText.matchAll(/'([a-z0-9-]+)': require\('\.\.\/\.\.\/assets\/images\/restaurant-dishes\/([a-z0-9-]+)\.jpg'\)/g)];
  assert.ok(entries.length > 60);
  const dir = path.join(root, 'assets', 'images', 'restaurant-dishes');
  for (const [, , file] of entries) assert.ok(fs.existsSync(path.join(dir, `${file}.jpg`)), file);
  const used = new Set(entries.map((e) => e[2]));
  for (const f of fs.readdirSync(dir).filter((n) => n.endsWith('.jpg'))) assert.ok(used.has(f.slice(0, -4)), `unused ${f}`);
  const keys = new Set(entries.map((e) => e[1]));
  const { dishPhotoSlug } = require('./mealPhotos');
  for (const name of ['Shawarma Chicken', 'Chicken Shawarma', 'FIVE SPICES KHAROUF', "L'AMI JEAN RICE PUDDING"]) {
    assert.ok(keys.has(dishPhotoSlug(name)), name);
  }
});
