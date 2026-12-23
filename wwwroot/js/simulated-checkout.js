// FR-069 simulated checkout page script (test environment only).
// - The checkout token arrives in the URL fragment (#token=...), which browsers never send to a server.
//   It is read once, removed from the address bar, kept only in this closure and sent only in POST bodies.
// - Nothing on this page claims that a payment went through. SmartNutrition confirms a payment only after its
//   backend asks the provider; the app shows the result.
// - The return address is fixed. It is never taken from the URL, the response or any other input.
// - Card fields are a test-only demonstration (only listed test cards are accepted). Their values are read
//   once when Pay is pressed, checked in this page, turned into the simulator's choice and cleared. They are
//   never sent, stored or logged: the only request body is { token, action }.
(function () {
  'use strict';

  var RETURN_URL = 'smartnutrition://payments/return';
  var CARD_FIELDS = ['card-name', 'card-number', 'card-expiry', 'card-cvv'];
  var PANELS = { Card: 'card-panel', Whish: 'whish-panel', OMT: 'omt-panel' };
  var rules = window.SimulatedCheckoutForm;

  var token = readToken();
  var base = window.location.pathname.replace(/\/+$/, '');
  var reference = base.slice(base.lastIndexOf('/') + 1);

  function readToken() {
    var hash = window.location.hash || '';
    var match = /(?:^#|&)token=([A-Za-z0-9_-]{1,128})(?:&|$)/.exec(hash);
    if (window.history && window.history.replaceState) {
      window.history.replaceState(null, '', window.location.pathname);
    }
    return match ? match[1] : null;
  }

  function element(id) {
    return document.getElementById(id);
  }

  function show(id, visible) {
    element(id).hidden = !visible;
  }

  function text(id, value) {
    element(id).textContent = value;
  }

  function post(path, body) {
    return fetch(base + path, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
      credentials: 'omit',
      cache: 'no-store',
      referrerPolicy: 'no-referrer',
    });
  }

  function setButtonsDisabled(disabled) {
    Array.prototype.forEach.call(document.querySelectorAll('#details button'), function (button) {
      button.disabled = disabled;
    });
  }

  function showFieldError(id, message) {
    text(id + '-error', message || '');
    show(id + '-error', !!message);
  }

  /** Empties every test card field and its error. Called after any outcome, on cancel and on leaving. */
  function clearCardFields() {
    CARD_FIELDS.forEach(function (id) {
      element(id).value = '';
      showFieldError(id, null);
    });
  }

  function hidePanels() {
    Object.keys(PANELS).forEach(function (method) { show(PANELS[method], false); });
  }

  function unavailable() {
    clearCardFields();
    show('loading', false);
    show('details', false);
    show('unavailable', true);
  }

  function showReturn(message) {
    // The safe return content is in place first; the deep link is only attempted afterwards. A browser that
    // cannot open the app's address simply stays on this page.
    clearCardFields();
    show('loading', false);
    show('details', false);
    show('unavailable', false);
    if (message) {
      text('return-message', message);
    }
    show('return', true);
    window.setTimeout(function () {
      window.location.href = RETURN_URL;
    }, 300);
  }

  function describe() {
    if (!token || !rules) {
      unavailable();
      return;
    }

    post('/describe', { token: token })
      .then(function (response) {
        if (!response.ok) {
          throw new Error('unavailable');
        }
        return response.json();
      })
      .then(function (view) {
        var amount = Number(view.amount).toFixed(2) + ' ' + view.currency;
        text('method', view.method);
        text('amount', amount);
        text('expires', new Date(view.expiresAt).toLocaleString());
        text('label', view.label);
        text('whish-amount', amount + ' to SmartNutrition (test)');
        text('omt-amount', amount);
        text('omt-reference', rules.omtReference(reference));
        var panel = PANELS[view.method];
        hidePanels();
        show('closed', !view.acceptsPayment || !panel);
        if (view.acceptsPayment && panel) {
          show(panel, true);
          text('card-pay', 'Pay ' + amount + ' (test)');
        }
        show('loading', false);
        show('details', true);
      })
      .catch(unavailable);
  }

  function submit(action) {
    setButtonsDisabled(true);
    show('error', false);

    // Only the simulator's choice and the checkout token are ever sent.
    post('/submit', { token: token, action: action })
      .then(function (response) {
        if (response.status === 404) {
          unavailable();
          return null;
        }
        if (!response.ok) {
          throw new Error('failed');
        }
        return response.json();
      })
      .then(function (result) {
        if (result) {
          token = null;
          showReturn(result.message);
        }
      })
      .catch(function () {
        clearCardFields();
        text('error', 'Your choice could not be sent. Try again in a moment.');
        show('error', true);
        setButtonsDisabled(false);
      });
  }

  function payWithTestCard() {
    var checked = rules.validateCard(
      {
        name: element('card-name').value,
        number: element('card-number').value,
        expiry: element('card-expiry').value,
        cvv: element('card-cvv').value,
      },
      new Date());
    CARD_FIELDS.forEach(function (id) {
      showFieldError(id, checked.errors[id.slice('card-'.length)]);
    });
    if (!checked.ok) {
      return;
    }
    // The values are not needed any more: they are cleared before anything is sent.
    clearCardFields();
    submit(checked.outcome);
  }

  function formatOnInput(id, format) {
    element(id).addEventListener('input', function () {
      element(id).value = rules ? format(element(id).value) : '';
    });
  }

  if (rules) {
    formatOnInput('card-number', rules.formatCardNumber);
    formatOnInput('card-expiry', rules.formatExpiry);
    formatOnInput('card-cvv', rules.formatCvv);
  }
  element('card-pay').addEventListener('click', payWithTestCard);

  Array.prototype.forEach.call(document.querySelectorAll('#details button[data-action]'), function (button) {
    button.addEventListener('click', function () {
      clearCardFields();
      submit(button.getAttribute('data-action'));
    });
  });

  window.addEventListener('pagehide', clearCardFields);

  describe();
})();
