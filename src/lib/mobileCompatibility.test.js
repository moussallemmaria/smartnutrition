const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// NFR-001. Android loads a photo at its full size unless told to shrink it. A 48-megapixel phone photo
// (6048 x 8064) then stays an empty box; iOS shrinks it by itself.
const app = path.join(__dirname, '../app');

function screens(dir) {
  return fs.readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) return screens(full);
    return entry.name.endsWith('.js') && !entry.name.endsWith('.test.js') ? [full] : [];
  });
}

test('NFR-001: every photo loaded from an address is shrunk on Android', () => {
  let found = 0;
  for (const file of screens(app)) {
    for (const [image] of fs.readFileSync(file, 'utf8').matchAll(/<Image\b[\s\S]*?\/>/g)) {
      if (!/source=\{\{\s*uri:/.test(image)) continue;
      found += 1;
      assert.match(image, /resizeMethod="resize"/, `${path.relative(app, file)}: ${image.slice(0, 90)}`);
    }
  }
  assert.ok(found >= 6, `only ${found} photos found`);
});
