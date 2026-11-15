const test = require('node:test');
const assert = require('node:assert/strict');
const { useOuterScrollView } = require('./screenShellLayout');

test('default ScreenShell keeps an outer ScrollView for card screens', () => {
  assert.equal(useOuterScrollView(false), true);
  assert.equal(useOuterScrollView(undefined), true);
});

test('chat screens disable the outer ScrollView so FlatList is not nested', () => {
  assert.equal(useOuterScrollView(true), false);
});
