const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  AI_MESSAGES,
  FEATURES,
  TIMEOUT_MODES,
  aiSummaryRows,
  createAiSettingsRunner,
  describeLoadResult,
  describeSaveResult,
  formFromSettings,
  pickAiSettings,
  validateAiForm,
} = require('./adminAiSettingsUi.js');

const root = path.join(__dirname, '..', '..');
const read = (file) => fs.readFileSync(path.join(root, file), 'utf8');
const [ASSISTANT, FOOD] = FEATURES;

// Same shape as AdminAiFeatureSettings (camelCase JSON). Model names here are test data from the "server".
function feature(overrides = {}) {
  return {
    feature: 'assistant',
    enabled: true,
    providerConfigured: true,
    model: 'model-default',
    modelOverridden: false,
    configuredModel: 'model-default',
    allowedModels: ['model-default', 'model-extra'],
    timeoutSeconds: 45,
    timeoutOverridden: false,
    configuredTimeoutSeconds: 45,
    minTimeoutSeconds: 5,
    maxTimeoutSeconds: 60,
    updatedAt: null,
    ...overrides,
  };
}
const body = () => ({ assistant: feature(), foodPhoto: feature({ feature: 'food-photo', allowedModels: ['model-default', 'vision-extra'] }) });

test('pickAiSettings reads both features and refuses an unexpected shape', () => {
  const value = pickAiSettings(body());
  assert.equal(value.assistant.feature, 'assistant');
  assert.deepEqual(value.foodPhoto.allowedModels, ['model-default', 'vision-extra']);
  assert.equal(pickAiSettings({ assistant: feature() }), null);
  assert.equal(pickAiSettings({ assistant: feature({ allowedModels: [] }), foodPhoto: feature() }), null);
  assert.equal(pickAiSettings({ assistant: feature({ enabled: 'yes' }), foodPhoto: feature() }), null);
  assert.equal(pickAiSettings(null), null);
});

test('form starts from the stored overrides; defaults are null and "default"', () => {
  assert.deepEqual(formFromSettings(pickAiSettings(body()).assistant), { enabled: true, model: null, timeoutMode: TIMEOUT_MODES.default, timeoutText: '45', errors: {} });
  const overridden = pickAiSettings({ assistant: feature({ model: 'model-extra', modelOverridden: true, timeoutSeconds: 20, timeoutOverridden: true }), foodPhoto: feature() }).assistant;
  assert.deepEqual(formFromSettings(overridden), { enabled: true, model: 'model-extra', timeoutMode: TIMEOUT_MODES.custom, timeoutText: '20', errors: {} });
});

test('validation uses only the server allowlist and range and builds exactly the PUT body', () => {
  const settings = pickAiSettings(body()).assistant;
  assert.deepEqual(validateAiForm(settings, { enabled: false, model: 'model-extra', timeoutMode: 'custom', timeoutText: ' 30 ' }),
    { ok: true, body: { enabled: false, model: 'model-extra', timeoutSeconds: 30 } });
  assert.deepEqual(validateAiForm(settings, { enabled: true, model: null, timeoutMode: 'default', timeoutText: 'junk' }),
    { ok: true, body: { enabled: true, model: null, timeoutSeconds: null } });
  assert.equal(validateAiForm(settings, { enabled: true, model: 'vision-extra', timeoutMode: 'default' }).errors.model, AI_MESSAGES.modelInvalid);
  assert.equal(validateAiForm(settings, { enabled: true, model: 'model-extra ', timeoutMode: 'default' }).errors.model, AI_MESSAGES.modelInvalid);
  assert.equal(validateAiForm(settings, { enabled: true, model: null, timeoutMode: 'custom', timeoutText: '4' }).errors.timeoutSeconds, AI_MESSAGES.timeoutRange(5, 60));
  assert.equal(validateAiForm(settings, { enabled: true, model: null, timeoutMode: 'custom', timeoutText: '61' }).errors.timeoutSeconds, AI_MESSAGES.timeoutRange(5, 60));
  assert.equal(validateAiForm(settings, { enabled: true, model: null, timeoutMode: 'custom', timeoutText: '2.5' }).errors.timeoutSeconds, AI_MESSAGES.timeoutRequired);
  assert.equal(validateAiForm(settings, { enabled: true, model: null, timeoutMode: 'custom', timeoutText: '' }).errors.timeoutSeconds, AI_MESSAGES.timeoutRequired);
  assert.deepEqual(Object.keys(validateAiForm(settings, { enabled: true, model: null, timeoutMode: 'default' }).body), ['enabled', 'model', 'timeoutSeconds']);
});

test('summary shows effective values and marks configuration defaults; never credentials', () => {
  const rows = aiSummaryRows(pickAiSettings({ assistant: feature({ providerConfigured: false, enabled: false }), foodPhoto: feature() }).assistant);
  assert.deepEqual(rows, [
    ['Status', 'Off'],
    ['Model', 'model-default (configuration default)'],
    ['Timeout', '45 seconds (configuration default)'],
    ['Provider credentials', 'Not configured'],
  ]);
});

test('load results map to ok, session, forbidden, unavailable and connection states', () => {
  assert.equal(describeLoadResult({ status: 200, body: body() }).ok, true);
  assert.equal(describeLoadResult({ status: 200, body: {} }).title, AI_MESSAGES.loadFailed);
  assert.equal(describeLoadResult({ status: 401 }).unauthorized, true);
  assert.equal(describeLoadResult({ status: 403 }).title, AI_MESSAGES.forbidden);
  assert.equal(describeLoadResult({ status: 503 }).title, AI_MESSAGES.unavailable);
  assert.equal(describeLoadResult({ status: 0, networkError: 'offline' }).connection, true);
});

test('save results map every status, keep server field errors and use the saved value', () => {
  const saved = describeSaveResult(ASSISTANT, { status: 200, body: feature({ enabled: false }) });
  assert.equal(saved.ok, true);
  assert.equal(saved.title, AI_MESSAGES.saved('AI Assistant', false));
  assert.equal(saved.value.enabled, false);
  const invalid = describeSaveResult(FOOD, { status: 400, body: { title: 'Check the AI settings.', errors: { model: ['Choose one of the allowed models: a, b.'], timeoutSeconds: ['Use a timeout from 5 to 60 seconds.'] } } });
  assert.deepEqual(invalid.errors, { model: 'Choose one of the allowed models: a, b.', timeoutSeconds: 'Use a timeout from 5 to 60 seconds.' });
  assert.equal(describeSaveResult(FOOD, { status: 401 }).unauthorized, true);
  assert.equal(describeSaveResult(FOOD, { status: 403 }).title, AI_MESSAGES.forbidden);
  assert.equal(describeSaveResult(FOOD, { status: 404 }).title, AI_MESSAGES.notFound);
  assert.equal(describeSaveResult(FOOD, { status: 503 }).title, AI_MESSAGES.saveUnavailable);
  const lost = describeSaveResult(FOOD, { status: 0, networkError: 'offline' });
  assert.equal(lost.connection, true);
  assert.equal(lost.refresh, true);
  assert.equal(describeSaveResult(FOOD, { status: 500 }).kind, 'danger');
});

test('runner sends one valid change at a time and skips unchanged or invalid forms', async () => {
  const settings = pickAiSettings(body()).assistant;
  const calls = [];
  let release;
  const runner = createAiSettingsRunner({
    submit: (key, payload) => {
      calls.push([key, payload]);
      return new Promise((resolve) => { release = () => resolve({ status: 200, body: feature({ enabled: false }) }); });
    },
  });
  assert.equal((await runner.save(ASSISTANT, settings, formFromSettings(settings))).outcome.unchanged, true);
  assert.equal((await runner.save(ASSISTANT, settings, { ...formFromSettings(settings), model: 'unknown' })).status, 'invalid');
  assert.equal(calls.length, 0);
  const first = runner.save(ASSISTANT, settings, { ...formFromSettings(settings), enabled: false });
  assert.equal((await runner.save(ASSISTANT, settings, { ...formFromSettings(settings), enabled: false })).status, 'busy');
  release();
  const done = await first;
  assert.equal(done.outcome.ok, true);
  assert.deepEqual(calls, [['assistant', { enabled: false, model: null, timeoutSeconds: null }]]);
  assert.equal(runner.busy, false);
});

test('runner treats a thrown request as a lost connection and reloads', async () => {
  let refreshed = 0;
  const settings = pickAiSettings(body()).foodPhoto;
  const runner = createAiSettingsRunner({ submit: () => { throw new Error('boom'); }, refresh: () => { refreshed += 1; } });
  const result = await runner.save(FOOD, settings, { ...formFromSettings(settings), timeoutMode: 'custom', timeoutText: '30' });
  assert.equal(result.outcome.connection, true);
  assert.equal(refreshed, 1);
});

test('frontend names no model, sends no credentials and uses the admin endpoints', () => {
  const lib = read('src/lib/adminAiSettingsUi.js');
  const api = read('src/api/adminAiSettings.js');
  const screen = read('src/app/admin/ai-settings.js');
  for (const source of [lib, api, screen]) {
    assert.doesNotMatch(source, /gpt-|claude-|gemini|llama/i);
    assert.doesNotMatch(source, /apiKey|api_key|secret|endpoint|password|authorization/i);
  }
  assert.match(api, /request\('\/api\/admin\/ai-settings', \{ token \}\)/);
  assert.match(api, /method: 'PUT', token, body: payload, retry: false/);
  assert.match(api, /const payload = \{\s*enabled:[^}]*model:[^}]*timeoutSeconds:[^}]*\};/);
  assert.match(api, /\['assistant', 'food-photo'\]/);
  assert.match(screen, /settings\.allowedModels\.map/);
});

test('System Admin home links to the AI settings screen', () => {
  const home = read('src/components/SystemAdminHome.js');
  // Opened from the System Admin side menu (Platform operations), not a Home tile.
  assert.match(home, /<SideMenu visible=\{menuOpen\}[^\n]*sections=\{ADMIN_MENU_SECTIONS\}/);
  assert.match(home, /onPress=\{\(\) => setMenuOpen\(true\)\}/);
  assert.match(home, /key: 'operations',\s+title: 'Platform operations'/);
  assert.match(home, /label: 'AI settings', href: '\/admin\/ai-settings'/);
  assert.doesNotMatch(home, /title="AI settings"/);
  assert.ok(fs.existsSync(path.join(root, 'src/app/admin/ai-settings.js')));
});
