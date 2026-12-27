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

test('NFR-001 water reminders open even when the phone cannot set a reminder', () => {
  const screen = fs.readFileSync(path.join(__dirname, '../app/water-reminders/index.js'), 'utf8');
  const calls = screen.split('await syncWaterReminderSchedule(').slice(1);
  assert.equal(calls.length, 2);
  for (const call of calls) assert.match(call.slice(0, call.indexOf(';')), /\.catch\(/);
  assert.match(screen, /if \(!sync\) \{\s*setNotice\(\{ kind: 'warning'/);
});

test('NFR-001 the page moves above the keyboard on every phone, also on Android 10', () => {
  for (const name of ['ScreenShell', 'AuthLayout', 'StepShell']) {
    const shell = fs.readFileSync(path.join(__dirname, `../components/${name}.js`), 'utf8');
    assert.match(shell, /<KeyboardAvoidingView[^>]*behavior="padding"/, name);
  }
});

test('NFR-001 every sheet reaches the bottom of the screen on Android 10', () => {
  const files = [path.join(__dirname, '../app'), path.join(__dirname, '../components')].flatMap((folder) =>
    fs.readdirSync(folder, { recursive: true }).filter((file) => file.endsWith('.js')).map((file) => path.join(folder, file)));
  let sheets = 0;
  for (const file of files) {
    for (const [tag] of fs.readFileSync(file, 'utf8').matchAll(/<Modal\b[^>]*/g)) {
      sheets += 1;
      assert.match(tag, /statusBarTranslucent/, file);
    }
  }
  assert.ok(sheets >= 10);
});

test('NFR-001 a refused notification channel does not stop the reminders', () => {
  for (const name of ['waterReminderScheduler', 'appointmentReminderScheduler']) {
    const source = fs.readFileSync(path.join(__dirname, `${name}.js`), 'utf8');
    assert.match(source, /try \{\s*await Notifications\.setNotificationChannelAsync\([\s\S]*?\}\);\s*\} catch \{/, name);
  }
});
