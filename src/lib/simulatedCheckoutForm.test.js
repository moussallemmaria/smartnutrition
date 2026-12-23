// FR-069 simulated checkout page: test-only card form rules and page behaviour.
// The real page script (wwwroot/js/simulated-checkout.js) runs against a small fake DOM built from the real
// markup (Views/SimulatedCheckout/Index.cshtml). No network, no provider, no browser.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const rules = require('../../wwwroot/js/simulated-checkout-form.js');

const repoRoot = path.resolve(__dirname, '../..');
const read = (file) => fs.readFileSync(path.join(repoRoot, file), 'utf8');
const PAGE = read('Views/SimulatedCheckout/Index.cshtml');
const SCRIPT = read('wwwroot/js/simulated-checkout.js');
const FORM_SCRIPT = read('wwwroot/js/simulated-checkout-form.js');

const NOW = new Date(2026, 11, 14, 12, 0, 0);
const goodCard = (overrides = {}) => ({
  name: 'Test User',
  number: '4242 4242 4242 4242',
  expiry: '12/30',
  cvv: '123',
  ...overrides,
});

// ---- rules ------------------------------------------------------------------------------------------

test('form 1. input is formatted as the user types', () => {
  assert.equal(rules.formatCardNumber('4242424242424242'), '4242 4242 4242 4242');
  assert.equal(rules.formatCardNumber('4242-4242 42abc'), '4242 4242 42');
  assert.equal(rules.formatCardNumber('42424242424242429999'), '4242 4242 4242 4242');
  assert.equal(rules.formatExpiry('1'), '1');
  assert.equal(rules.formatExpiry('12'), '12/');
  assert.equal(rules.formatExpiry('1230'), '12/30');
  assert.equal(rules.formatExpiry('5'), '05/');
  assert.equal(rules.formatExpiry('12/309'), '12/30');
  assert.equal(rules.formatCvv('12a34'), '123');
});

test('form 2. every listed test card passes the Luhn check and decides the simulated outcome', () => {
  for (const card of rules.TEST_CARDS) {
    assert.equal(rules.luhnValid(card.number), true, card.number);
    const checked = rules.validateCard(goodCard({ number: card.number }), NOW);
    assert.equal(checked.ok, true, card.number);
    assert.equal(checked.outcome, card.outcome);
    assert.equal(checked.brand, card.brand);
  }
  assert.equal(rules.validateCard(goodCard(), NOW).outcome, 'Pay');
  assert.equal(rules.validateCard(goodCard({ number: '4000 0000 0000 0002' }), NOW).outcome, 'Decline');
  // The page lists exactly these cards.
  for (const card of rules.TEST_CARDS) {
    assert.match(PAGE, new RegExp(rules.formatCardNumber(card.number)));
  }
});

test('form 3. a real-looking card number is refused even when it is valid', () => {
  for (const number of ['4111 1111 1111 1111', '5105 1051 0510 5100', '4012 8888 8888 1881']) {
    assert.equal(rules.luhnValid(rules.digitsOnly(number)), true);
    const checked = rules.validateCard(goodCard({ number }), NOW);
    assert.equal(checked.ok, false);
    assert.equal(checked.errors.number, rules.MESSAGES.numberNotTest);
    assert.equal(checked.outcome, null);
  }
  assert.equal(rules.validateCard(goodCard({ number: '4242 4242 4242 4241' }), NOW).errors.number, rules.MESSAGES.numberInvalid);
  assert.equal(rules.validateCard(goodCard({ number: '4242 4242' }), NOW).errors.number, rules.MESSAGES.numberIncomplete);
  assert.equal(rules.validateCard(goodCard({ number: '' }), NOW).errors.number, rules.MESSAGES.numberIncomplete);
});

test('form 4. name, expiry and CVV are checked', () => {
  assert.equal(rules.validateCard(goodCard({ name: '' }), NOW).errors.name, rules.MESSAGES.nameRequired);
  assert.equal(rules.validateCard(goodCard({ name: 'A' }), NOW).errors.name, rules.MESSAGES.nameRequired);
  assert.equal(rules.validateCard(goodCard({ name: '1234' }), NOW).errors.name, rules.MESSAGES.nameRequired);
  assert.equal(rules.validateCard(goodCard({ name: "Ana-Maria O'Neil" }), NOW).ok, true);

  assert.equal(rules.validateCard(goodCard({ expiry: '13/30' }), NOW).errors.expiry, rules.MESSAGES.expiryInvalid);
  assert.equal(rules.validateCard(goodCard({ expiry: '1230' }), NOW).errors.expiry, rules.MESSAGES.expiryInvalid);
  assert.equal(rules.validateCard(goodCard({ expiry: '11/26' }), NOW).errors.expiry, rules.MESSAGES.expiryPast);
  // The current month is still valid.
  assert.equal(rules.validateCard(goodCard({ expiry: '12/26' }), NOW).ok, true);
  assert.equal(rules.validateCard(goodCard({ expiry: '01/99' }), NOW).errors.expiry, rules.MESSAGES.expiryTooFar);

  for (const cvv of ['', '12', '1234', 'abc']) {
    assert.equal(rules.validateCard(goodCard({ cvv }), NOW).errors.cvv, rules.MESSAGES.cvvInvalid, cvv);
  }
  const all = rules.validateCard({}, NOW);
  assert.deepEqual(Object.keys(all.errors).sort(), ['cvv', 'expiry', 'name', 'number']);
});

test('form 5. the OMT reference is display-only and made from the checkout reference', () => {
  assert.equal(rules.omtReference('sim-0a1b2c-3d4e5f'), 'OMT-TEST-2C3D4E5F');
  assert.equal(rules.omtReference('sim-abc'), 'OMT-TEST-SIMABC');
  assert.equal(rules.omtReference(''), 'OMT-TEST');
  assert.equal(rules.omtReference('<script>'), 'OMT-TEST-SCRIPT');
});

// ---- the page ---------------------------------------------------------------------------------------

/** Elements from the real markup: every id, with its tag, data-action and hidden state. */
function fakeDocument() {
  const elements = new Map();
  const tagPattern = /<(\w+)([^>]*)>/g;
  let match;
  while ((match = tagPattern.exec(PAGE))) {
    const [, tag, attributes] = match;
    const id = /\sid="([^"]+)"/.exec(attributes)?.[1];
    if (!id) continue;
    const listeners = {};
    elements.set(id, {
      id,
      tag: tag.toLowerCase(),
      action: /\sdata-action="([^"]+)"/.exec(attributes)?.[1] ?? null,
      name: /\sname="/.test(attributes),
      hidden: /\shidden(\s|$|>)/.test(`${attributes} `),
      value: '',
      textContent: '',
      disabled: false,
      listeners,
      addEventListener(type, handler) {
        (listeners[type] ||= []).push(handler);
      },
      getAttribute(name) {
        return name === 'data-action' ? this.action : null;
      },
      fire(type) {
        for (const handler of listeners[type] || []) handler();
      },
    });
  }
  const buttons = [...elements.values()].filter((item) => item.tag === 'button');
  return {
    elements,
    document: {
      getElementById: (id) => elements.get(id) || null,
      querySelectorAll: (selector) => {
        if (selector === '#details button') return buttons;
        if (selector === '#details button[data-action]') return buttons.filter((item) => item.action);
        throw new Error(`unexpected selector ${selector}`);
      },
    },
  };
}

const flush = () => new Promise((resolve) => setImmediate(resolve));

/** Runs the page with a describe answer; fetch answers come from `answers` (by path suffix). */
async function openPage({ method = 'Card', acceptsPayment = true, submitAnswer } = {}) {
  const { elements, document } = fakeDocument();
  const requests = [];
  const timers = [];
  const windowListeners = {};
  const location = {
    hash: '#token=AbC_d-123xyz',
    pathname: '/api/payments/simulated/checkout/sim-0a1b2c-3d4e5f',
    href: 'about:blank',
  };
  const fetch = async (url, options) => {
    requests.push({ url, options, body: JSON.parse(options.body) });
    if (url.endsWith('/describe')) {
      return {
        ok: true,
        status: 200,
        json: async () => ({
          method,
          amount: 27.5,
          currency: 'USD',
          expiresAt: '2026-12-14T10:25:00Z',
          acceptsPayment,
          label: 'Test payment – no money moved',
        }),
      };
    }
    if (submitAnswer) return submitAnswer();
    return { ok: true, status: 200, json: async () => ({ message: 'Return to SmartNutrition to see your payment status.' }) };
  };
  const formContext = { window: {} };
  vm.runInNewContext(FORM_SCRIPT, formContext);
  const window = {
    location,
    history: { replaceState: (_s, _t, url) => { location.hash = ''; location.replacedWith = url; } },
    setTimeout: (handler) => timers.push(handler),
    addEventListener: (type, handler) => ((windowListeners[type] ||= []).push(handler)),
    SimulatedCheckoutForm: formContext.window.SimulatedCheckoutForm,
  };
  vm.runInNewContext(SCRIPT, { window, document, fetch, JSON, Number, Date, Object, Array });
  await flush();
  await flush();
  const el = (id) => elements.get(id);
  const type = (id, value) => {
    el(id).value = value;
    el(id).fire('input');
  };
  const fillCard = (card) => {
    type('card-name', card.name);
    type('card-number', card.number);
    type('card-expiry', card.expiry);
    type('card-cvv', card.cvv);
  };
  const runTimers = () => timers.splice(0).forEach((handler) => handler());
  return { el, type, fillCard, requests, location, runTimers, windowListeners };
}

const CARD_IDS = ['card-name', 'card-number', 'card-expiry', 'card-cvv'];
const submits = (page) => page.requests.filter((request) => request.url.endsWith('/submit'));

test('page 1. each method shows its own panel; only the card panel has fields', async () => {
  const card = await openPage({ method: 'Card' });
  assert.equal(card.el('card-panel').hidden, false);
  assert.equal(card.el('whish-panel').hidden, true);
  assert.equal(card.el('omt-panel').hidden, true);
  assert.equal(card.el('card-pay').textContent, 'Pay 27.50 USD (test)');
  assert.equal(card.el('label').textContent, 'Test payment – no money moved');
  // The token was taken from the fragment and removed from the address bar.
  assert.equal(card.location.hash, '');

  const whish = await openPage({ method: 'Whish' });
  assert.equal(whish.el('whish-panel').hidden, false);
  assert.equal(whish.el('card-panel').hidden, true);
  assert.equal(whish.el('whish-amount').textContent, '27.50 USD to SmartNutrition (test)');

  const omt = await openPage({ method: 'OMT' });
  assert.equal(omt.el('omt-panel').hidden, false);
  assert.equal(omt.el('omt-reference').textContent, 'OMT-TEST-2C3D4E5F');
  assert.equal(omt.el('omt-amount').textContent, '27.50 USD');

  // Whish and OMT never ask for anything: their panels (from the Whish panel to the error line) have no input.
  const walletPanels = PAGE.slice(PAGE.indexOf('id="whish-panel"'), PAGE.indexOf('id="error"'));
  assert.ok(walletPanels.includes('id="omt-panel"'));
  assert.doesNotMatch(walletPanels, /<input|<select|<textarea/i);

  const closed = await openPage({ method: 'Card', acceptsPayment: false });
  assert.equal(closed.el('closed').hidden, false);
  assert.equal(closed.el('card-panel').hidden, true);
});

test('page 2. an approved test card sends only the token and "Pay", then clears every field', async () => {
  const page = await openPage();
  page.fillCard(goodCard({ number: '4242424242424242', expiry: '1230' }));
  // Formatting happened while typing.
  assert.equal(page.el('card-number').value, '4242 4242 4242 4242');
  assert.equal(page.el('card-expiry').value, '12/30');
  page.el('card-pay').fire('click');
  // Cleared before anything is sent.
  for (const id of CARD_IDS) assert.equal(page.el(id).value, '', id);
  await flush();
  await flush();

  const sent = submits(page);
  assert.equal(sent.length, 1);
  assert.deepEqual(sent[0].body, { token: 'AbC_d-123xyz', action: 'Pay' });
  for (const request of page.requests) {
    assert.doesNotMatch(request.options.body, /4242|12\/30|Test User|"123"/);
    assert.equal(request.options.credentials, 'omit');
  }
  assert.equal(page.el('return').hidden, false);
  page.runTimers();
  assert.equal(page.location.href, 'smartnutrition://payments/return');
});

test('page 3. the decline test card sends "Decline"', async () => {
  const page = await openPage();
  page.fillCard(goodCard({ number: '4000000000000002' }));
  page.el('card-pay').fire('click');
  await flush();
  assert.deepEqual(submits(page)[0].body, { token: 'AbC_d-123xyz', action: 'Decline' });
});

test('page 4. invalid or real card details are refused in the page and nothing is sent', async () => {
  const page = await openPage();
  page.fillCard(goodCard({ number: '4111 1111 1111 1111', cvv: '12' }));
  page.el('card-pay').fire('click');
  await flush();
  assert.equal(submits(page).length, 0);
  assert.equal(page.el('card-number-error').hidden, false);
  assert.equal(page.el('card-number-error').textContent, rules.MESSAGES.numberNotTest);
  assert.equal(page.el('card-cvv-error').textContent, rules.MESSAGES.cvvInvalid);
  assert.equal(page.el('card-name-error').hidden, true);

  // Correcting the number and CVV removes the errors and pays.
  page.type('card-number', '5555555555554444');
  page.type('card-cvv', '321');
  page.el('card-pay').fire('click');
  await flush();
  assert.equal(page.el('card-number-error').hidden, true);
  assert.deepEqual(submits(page).map((request) => request.body.action), ['Pay']);
});

test('page 5. cancelling clears the fields and sends "Cancel"', async () => {
  const page = await openPage();
  page.fillCard(goodCard());
  page.el('card-cancel').fire('click');
  for (const id of CARD_IDS) assert.equal(page.el(id).value, '', id);
  await flush();
  assert.deepEqual(submits(page)[0].body, { token: 'AbC_d-123xyz', action: 'Cancel' });
});

test('page 6. Whish and OMT choices map to the simulator actions', async () => {
  for (const [method, id, action] of [
    ['Whish', 'whish-approve', 'Pay'],
    ['Whish', 'whish-reject', 'Decline'],
    ['Whish', 'whish-cancel', 'Cancel'],
    ['OMT', 'omt-paid', 'Pay'],
    ['OMT', 'omt-unpaid', 'Decline'],
    ['OMT', 'omt-cancel', 'Cancel'],
  ]) {
    const page = await openPage({ method });
    page.el(id).fire('click');
    await flush();
    assert.deepEqual(submits(page)[0].body, { token: 'AbC_d-123xyz', action }, `${method} ${id}`);
  }
});

test('page 7. a failed send clears the card fields, shows an error and allows another try', async () => {
  const page = await openPage({ submitAnswer: async () => ({ ok: false, status: 500, json: async () => ({}) }) });
  page.fillCard(goodCard());
  page.el('card-pay').fire('click');
  await flush();
  await flush();
  for (const id of CARD_IDS) assert.equal(page.el(id).value, '', id);
  assert.equal(page.el('error').hidden, false);
  assert.equal(page.el('card-pay').disabled, false);
  assert.equal(page.el('return').hidden, true);
});

test('page 8. leaving the page clears the fields', async () => {
  const page = await openPage();
  page.fillCard(goodCard());
  for (const handler of page.windowListeners.pagehide || []) handler();
  for (const id of CARD_IDS) assert.equal(page.el(id).value, '', id);
});

test('page 9. the markup and scripts never store, log or submit the test card values', () => {
  assert.doesNotMatch(PAGE, /<form/i);
  const inputs = PAGE.match(/<input[^>]*>/gi);
  assert.equal(inputs.length, 4);
  for (const input of inputs) {
    assert.doesNotMatch(input, /\sname=/i);
    assert.match(input, /autocomplete="off"/);
  }
  assert.match(PAGE, /id="card-cvv" type="password"/);
  assert.match(PAGE, /Test payment – no money moved/);
  assert.match(PAGE, /Never enter a real card, wallet PIN or login\./);
  for (const source of [SCRIPT, FORM_SCRIPT]) {
    for (const forbidden of ['localStorage', 'sessionStorage', 'indexedDB', 'document.cookie', 'console.', 'sendBeacon', 'XMLHttpRequest', 'innerHTML']) {
      assert.equal(source.includes(forbidden), false, forbidden);
    }
  }
  assert.equal((SCRIPT.match(/\bpost\(/g) || []).length, 3);
  assert.match(SCRIPT, /post\('\/submit', \{ token: token, action: action \}\)/);
});
