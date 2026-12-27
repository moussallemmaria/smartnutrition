// NFR-008: what the app does when a service or the server cannot be reached.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');

const { describeConnectionFailure, publicConnectionMessage } = require('./apiConfig');
const { executePhotoUpload } = require('./bodyPhotoUpload');

const read = (file) => fs.readFileSync(path.join(__dirname, '..', file), 'utf8').replace(/\r\n/g, '\n');
const PUBLIC = 'https://smartnutrition.example.test';
const TECHNICAL = /Scripts\/|proxy|Firewall|5228|https?:/;

test('NFR-008 people on a public server get plain wording with a next step', () => {
  for (const timedOut of [false, true]) {
    const message = describeConnectionFailure(PUBLIC, { timedOut });
    const text = `${message.title} ${message.hint}`;
    assert.equal(message.kind, 'connection');
    assert.match(text, /try again/i);
    assert.doesNotMatch(text, TECHNICAL);
  }
});

test('NFR-008 local development keeps the technical hints', () => {
  for (const url of ['http://192.168.0.10:5228', 'http://localhost:5227', 'https://localhost:7000', null, 'nonsense']) {
    assert.equal(publicConnectionMessage(url), null);
  }
  assert.match(describeConnectionFailure('http://192.168.0.10:5228').hint, /start-smartnutrition-dev/);
});

test('NFR-008 a photo upload that times out explains itself without technical words', async () => {
  const result = await executePhotoUpload({
    baseUrl: PUBLIC,
    token: 'test-only',
    assessmentId: 'a',
    form: {},
    fetchImpl: async () => {
      throw Object.assign(new Error('aborted'), { name: 'AbortError' });
    },
  });
  assert.equal(result.ok, false);
  assert.match(result.title, /try again/i);
  assert.doesNotMatch(result.title, TECHNICAL);
});

test('NFR-008 both photo screens use the plain wording on a public server', () => {
  for (const file of ['api/foodPhoto.js', 'api/bodyAssessment.js']) {
    const source = read(file);
    const technical = source.match(/`Could not reach the server at/g).length;
    assert.equal(source.match(/unreachable\(baseUrl\) \|\| `Could not reach the server at/g).length, technical, file);
  }
});

test('NFR-008 an assistant question is sent once, waits longer than the server, and stays in the box when it fails', () => {
  const api = read('api/assistant.js');
  const ask = api.slice(api.indexOf('export async function askAssistant'));
  assert.match(ask, /retry: false/);
  assert.match(ask, /timeoutMs: ASK_TIMEOUT_MS/);
  assert.ok(Number(api.match(/ASK_TIMEOUT_MS = (\d+)/)[1]) > 60000);
  const screen = read('app/assistant/index.js');
  const send = screen.slice(screen.indexOf('const send = async'));
  assert.ok(send.indexOf('if (!result.ok)') < send.indexOf("setDraft('')"), 'the text is cleared only after success');
});

test('NFR-008 water reminders never report success when the account or the phone did not get the change', () => {
  const screen = read('app/water-reminders/index.js');
  const save = screen.slice(screen.indexOf('const onSave = async'));
  const success = save.indexOf("kind: 'success'");
  const offline = save.indexOf('if (!remote.ok) {');
  const none = save.indexOf('sync.scheduled === 0');
  assert.ok(offline > 0 && offline < success);
  assert.ok(none > 0 && none < success);
  assert.match(save, /Saved on this phone only/);
  assert.match(save, /\.catch\(\(\) => \(\{ scheduled: 0/);
});
