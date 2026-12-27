const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  ANALYZE_PATH,
  ANALYZE_TIMEOUT_MS,
  assertNotRnUriFormPart,
  buildAnalyzeHeaders,
  buildAnalyzeUrl,
  buildNativeFoodPhotoFormData,
  buildWebFoodPhotoFormData,
  describeAnalyzeHeaders,
  describeAnalyzeRequestTarget,
  describeNativeFoodPhotoParts,
  executeFoodPhotoAnalyze,
} = require('./foodPhotoUpload.js');

class FakeFormData {
  constructor() {
    this.parts = [];
  }

  append(name, value) {
    this.parts.push({ name, value });
  }
}

function fakeExpoFile(uri = 'file:///tmp/food.jpg') {
  return {
    uri,
    name: 'food.jpg',
    bytes: async () => new Uint8Array([1, 2, 3]),
    arrayBuffer: async () => new ArrayBuffer(3),
  };
}

test('native multipart uses photo + Expo File and rejects RN uri objects', () => {
  const expoFile = fakeExpoFile();
  const form = buildNativeFoodPhotoFormData(expoFile, FakeFormData);
  assert.deepEqual(
    form.parts.map((p) => p.name),
    ['photo'],
  );
  assert.equal(form.parts[0].value, expoFile);

  assert.throws(
    () =>
      buildNativeFoodPhotoFormData(
        { uri: 'file:///tmp/x.jpg', name: 'x.jpg', type: 'image/jpeg' },
        FakeFormData,
      ),
    /Unsupported FormDataPart implementation/,
  );
  assert.throws(
    () =>
      assertNotRnUriFormPart({
        uri: 'file:///tmp/x.jpg',
        name: 'x.jpg',
        type: 'image/jpeg',
      }),
    /Unsupported FormDataPart implementation/,
  );
});

test('web multipart keeps browser photo field contract', () => {
  const webFile = { name: 'meal.png', type: 'image/png', size: 12 };
  const form = buildWebFoodPhotoFormData(webFile, FakeFormData);
  assert.deepEqual(
    form.parts.map((p) => p.name),
    ['photo'],
  );
  assert.equal(form.parts[0].value, webFile);
});

test('authorization header is Bearer token and Content-Type is omitted', () => {
  const headers = buildAnalyzeHeaders('access-token-value');
  assert.equal(headers.Accept, 'application/json');
  assert.equal(headers.Authorization, 'Bearer access-token-value');
  assert.equal(Object.prototype.hasOwnProperty.call(headers, 'Content-Type'), false);

  const described = describeAnalyzeHeaders(headers);
  assert.equal(described.hasAuthorizationHeader, true);
  assert.equal(described.authorizationRedacted, 'Bearer [redacted]');
  assert.equal(described.contentTypeHeaderSet, false);
  assert.doesNotMatch(JSON.stringify(described), /access-token-value/);
});

test('request URL matches food-photo analyze contract on phone proxy port', () => {
  assert.equal(
    buildAnalyzeUrl('http://192.168.0.110:5228'),
    'http://192.168.0.110:5228/api/account/food-photo-analyses',
  );
  assert.equal(ANALYZE_PATH, '/api/account/food-photo-analyses');
  assert.equal(ANALYZE_TIMEOUT_MS, 120000);

  const target = describeAnalyzeRequestTarget('http://192.168.0.110:5228');
  assert.equal(target.host, '192.168.0.110:5228');
  assert.equal(target.method, 'POST');
  assert.equal(target.path, ANALYZE_PATH);

  const parts = describeNativeFoodPhotoParts('file:///private/var/food.jpg', fakeExpoFile());
  assert.equal(parts.transport, 'expo-file-expo-fetch');
  assert.equal(parts.fileKind, 'expo-file-system.File');
  assert.deepEqual(parts.fields, ['photo']);
  assert.doesNotMatch(JSON.stringify(parts), /private\/var/);
});

test('executeFoodPhotoAnalyze posts multipart with auth and maps success', async () => {
  const form = buildNativeFoodPhotoFormData(fakeExpoFile(), FakeFormData);
  let captured;

  const result = await executeFoodPhotoAnalyze({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok_abc',
    form,
    fetchImpl: async (url, options) => {
      captured = { url, options };
      return {
        status: 201,
        ok: true,
        json: async () => ({ analysisId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee', items: [] }),
      };
    },
  });

  assert.equal(captured.url, 'http://192.168.0.110:5228/api/account/food-photo-analyses');
  assert.equal(captured.options.method, 'POST');
  assert.equal(captured.options.headers.Authorization, 'Bearer tok_abc');
  assert.equal(captured.options.headers.Accept, 'application/json');
  assert.equal(Object.prototype.hasOwnProperty.call(captured.options.headers, 'Content-Type'), false);
  assert.equal(captured.options.body, form);
  assert.equal(result.ok, true);
  assert.equal(result.status, 201);
  assert.equal(result.body.analysisId, 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee');
});

test('executeFoodPhotoAnalyze maps HTTP errors without inventing success', async () => {
  const result = await executeFoodPhotoAnalyze({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok',
    form: buildNativeFoodPhotoFormData(fakeExpoFile(), FakeFormData),
    fetchImpl: async () => ({
      status: 400,
      ok: false,
      json: async () => ({ title: 'Use a JPEG, PNG, or WebP food photo.' }),
    }),
  });
  assert.equal(result.ok, false);
  assert.equal(result.status, 400);
  assert.equal(result.body.title, 'Use a JPEG, PNG, or WebP food photo.');
});

test('executeFoodPhotoAnalyze treats abort as timeout', async () => {
  class FakeAbortController {
    constructor() {
      this.signal = { aborted: false };
      this.abort = () => {
        this.signal.aborted = true;
      };
    }
  }

  const result = await executeFoodPhotoAnalyze({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok',
    form: buildNativeFoodPhotoFormData(fakeExpoFile(), FakeFormData),
    timeoutMs: 5,
    AbortControllerCtor: FakeAbortController,
    setTimeoutFn: (fn) => {
      fn();
      return 1;
    },
    clearTimeoutFn: () => {},
    fetchImpl: async (_url, options) => {
      if (options.signal.aborted) {
        const error = new Error('aborted');
        error.name = 'AbortError';
        throw error;
      }
      return { status: 201, json: async () => ({}) };
    },
  });

  assert.equal(result.ok, false);
  assert.equal(result.timedOut, true);
});

test('executeFoodPhotoAnalyze maps network failures without reaching the server', async () => {
  const result = await executeFoodPhotoAnalyze({
    baseUrl: 'http://192.168.0.110:5228',
    token: 'tok',
    form: buildNativeFoodPhotoFormData(fakeExpoFile(), FakeFormData),
    fetchImpl: async () => {
      throw new TypeError('Network request failed');
    },
  });
  assert.equal(result.ok, false);
  assert.equal(result.networkError, true);
  assert.match(result.title, /Could not reach the server/);
});

// FR-024: run the real src/api/foodPhoto.js (and http.js) with a fake fetch. Only Expo / React Native / config are
// stubbed; the files are transpiled by the project's Babel. No network, no real upload, no AI call.
function loadFoodPhotoApi() {
  const fs = require('node:fs');
  const path = require('node:path');
  const Module = require('node:module');
  const babel = require('@babel/core');
  const stubs = {
    'react-native': { Platform: { OS: 'ios' } },
    'expo/fetch': { fetch: async () => { throw new Error('real fetch must not be used'); } },
    'expo-file-system': { File: class {} },
    [path.join(__dirname, '../config')]: { API_BASE_URL: 'http://192.168.0.110:5228', API_CONFIG_ERROR: null },
    [path.join(__dirname, 'apiCache')]: { invalidateUserData: () => {} },
  };
  const cache = new Map();
  function load(file) {
    if (cache.has(file)) return cache.get(file).exports;
    const source = fs.readFileSync(file, 'utf8');
    const isEsm = /^\s*(import|export)\s/m.test(source);
    if (!isEsm) return require(file);
    const { code } = babel.transformSync(source, {
      filename: file,
      babelrc: false,
      configFile: false,
      plugins: ['@babel/plugin-transform-modules-commonjs'],
    });
    const mod = { exports: {} };
    cache.set(file, mod);
    const localRequire = (request) => {
      if (stubs[request]) return stubs[request];
      if (request.startsWith('.')) {
        const base = path.resolve(path.dirname(file), request);
        if (stubs[base]) return stubs[base];
        const resolved = fs.existsSync(`${base}.js`) ? `${base}.js` : path.join(base, 'index.js');
        return load(resolved);
      }
      return Module.createRequire(file)(request);
    };
    new Function('exports', 'require', 'module', '__filename', '__dirname', code)(
      mod.exports, localRequire, mod, file, path.dirname(file));
    return mod.exports;
  }
  return load(path.join(__dirname, '../api/foodPhoto.js'));
}

async function analyzeWith400(body) {
  const { analyzeFoodPhoto } = loadFoodPhotoApi();
  return analyzeFoodPhoto('tok', { uri: 'file:///photo.jpg', mimeType: 'image/jpeg', name: 'photo.jpg' }, {
    platform: 'ios',
    createExpoFile: () => fakeExpoFile(),
    FormDataCtor: FakeFormData,
    nativeFetch: async () => ({ status: 400, ok: false, json: async () => body }),
    baseUrl: 'http://192.168.0.110:5228',
  });
}

const NO_FOOD = "No food was detected in that photo. Try a photo of a meal or snack. This didn't use your monthly allowance.";

test('FR-024: a 400 with errors.photo shows that exact message as the title', async () => {
  const result = await analyzeWith400({
    title: 'One or more validation errors occurred.',
    status: 400,
    errors: { photo: [NO_FOOD] },
  });
  assert.equal(result.ok, false);
  assert.equal(result.title, NO_FOOD);
  assert.equal(result.kind, 'danger');
});

test('FR-024: a 400 without errors keeps the current title', async () => {
  const withTitle = await analyzeWith400({ title: 'Use a JPEG, PNG, or WebP food photo.' });
  assert.equal(withTitle.ok, false);
  assert.equal(withTitle.title, 'Use a JPEG, PNG, or WebP food photo.');
  const empty = await analyzeWith400({});
  assert.equal(empty.ok, false);
  assert.equal(empty.title, 'Check the photo and try again.');
});
