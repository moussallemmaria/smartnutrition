const { test } = require('node:test');
const assert = require('node:assert/strict');
const { DEFAULT_ROUTE, resolveReturnRoute } = require('./profileReturn');

test('known return target goes back to the nutrition review', () => {
  assert.equal(resolveReturnRoute('nutrition-assessment'), '/nutrition-assessment');
  assert.equal(resolveReturnRoute(['nutrition-assessment']), '/nutrition-assessment');
});

test('missing or unknown targets fall back to the profile screen', () => {
  for (const value of [undefined, null, '', 'https://example.com', '/nutrition-assessment', 'constructor', '__proto__', 42]) {
    assert.equal(resolveReturnRoute(value), DEFAULT_ROUTE);
  }
});
