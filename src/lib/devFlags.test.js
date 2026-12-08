const test = require('node:test');
const assert = require('node:assert/strict');
const { showDevTools } = require('./devFlags');

test('developer tools are hidden unless explicitly turned on', () => {
  assert.equal(showDevTools({}), false);
  assert.equal(showDevTools({ EXPO_PUBLIC_SHOW_DEV_TOOLS: '0' }), false);
  assert.equal(showDevTools({ EXPO_PUBLIC_SHOW_DEV_TOOLS: 'true' }), false);
  assert.equal(showDevTools({ EXPO_PUBLIC_SHOW_DEV_TOOLS: '1' }), true);
});
