// FR-069 simulated checkout: test-only card form rules (academic demonstration, isolated test environment).
// - Only the published TEST card numbers below are accepted; any other number, including a real card, is refused.
// - Nothing here sends, stores or logs a value. The page script turns a valid form into the simulator's own
//   choice ("Pay" or "Decline") and sends only that choice with the checkout token.
// - Works in the browser (window.SimulatedCheckoutForm) and in Node tests (module.exports).
(function (root) {
  'use strict';

  var TEST_CARDS = [
    { number: '4242424242424242', brand: 'Visa', outcome: 'Pay', note: 'approved' },
    { number: '5555555555554444', brand: 'Mastercard', outcome: 'Pay', note: 'approved' },
    { number: '4000000000000002', brand: 'Visa', outcome: 'Decline', note: 'declined' },
  ];

  var MESSAGES = {
    nameRequired: 'Enter the cardholder name shown on the test card (letters only).',
    numberIncomplete: 'Enter the 16-digit test card number.',
    numberInvalid: 'This card number is not valid.',
    numberNotTest: 'Only the test card numbers listed on this page are accepted. Never enter a real card.',
    expiryInvalid: 'Enter the expiry date as MM/YY.',
    expiryPast: 'This test card has expired. Use a future date.',
    expiryTooFar: 'Use an expiry date within the next 20 years.',
    cvvInvalid: 'Enter any 3 digits as the test CVV.',
  };

  function digitsOnly(value) {
    return String(value == null ? '' : value).replace(/\D+/g, '');
  }

  /** "4242424242424242" -> "4242 4242 4242 4242" (at most 16 digits). */
  function formatCardNumber(value) {
    var digits = digitsOnly(value).slice(0, 16);
    return digits.replace(/(\d{4})(?=\d)/g, '$1 ');
  }

  /** Typing "1" -> "1", "12" -> "12/", "1228" -> "12/28". A first digit above 1 becomes "0x/". */
  function formatExpiry(value) {
    var digits = digitsOnly(value).slice(0, 4);
    if (digits.length === 1 && digits > '1') digits = '0' + digits;
    if (digits.length >= 2) return digits.slice(0, 2) + '/' + digits.slice(2);
    return digits;
  }

  function formatCvv(value) {
    return digitsOnly(value).slice(0, 3);
  }

  function luhnValid(digits) {
    if (!/^\d{12,19}$/.test(digits)) return false;
    var sum = 0;
    var double = false;
    for (var i = digits.length - 1; i >= 0; i -= 1) {
      var d = digits.charCodeAt(i) - 48;
      if (double) {
        d *= 2;
        if (d > 9) d -= 9;
      }
      sum += d;
      double = !double;
    }
    return sum % 10 === 0;
  }

  function findTestCard(digits) {
    for (var i = 0; i < TEST_CARDS.length; i += 1) {
      if (TEST_CARDS[i].number === digits) return TEST_CARDS[i];
    }
    return null;
  }

  /** "MM/YY" -> { month, year } or null. */
  function parseExpiry(value) {
    var match = /^(\d{2})\/(\d{2})$/.exec(String(value == null ? '' : value).trim());
    if (!match) return null;
    var month = Number(match[1]);
    if (month < 1 || month > 12) return null;
    return { month: month, year: 2000 + Number(match[2]) };
  }

  /**
   * Checks the test form. Returns { ok, errors, outcome, brand }. outcome is the simulator choice
   * ("Pay" or "Decline") decided by which test card was used. `now` is a Date (the device clock).
   */
  function validateCard(form, now) {
    var errors = {};
    var name = String(form && form.name != null ? form.name : '').trim();
    if (!/^[A-Za-z][A-Za-z .'-]{1,49}$/.test(name)) errors.name = MESSAGES.nameRequired;

    var digits = digitsOnly(form && form.number);
    var card = null;
    if (digits.length !== 16) errors.number = MESSAGES.numberIncomplete;
    else if (!luhnValid(digits)) errors.number = MESSAGES.numberInvalid;
    else {
      card = findTestCard(digits);
      if (!card) errors.number = MESSAGES.numberNotTest;
    }

    var expiry = parseExpiry(form && form.expiry);
    if (!expiry) errors.expiry = MESSAGES.expiryInvalid;
    else {
      var today = now instanceof Date ? now : new Date();
      var current = today.getFullYear() * 12 + today.getMonth();
      var given = expiry.year * 12 + (expiry.month - 1);
      if (given < current) errors.expiry = MESSAGES.expiryPast;
      else if (given > current + 20 * 12) errors.expiry = MESSAGES.expiryTooFar;
    }

    if (!/^\d{3}$/.test(String(form && form.cvv != null ? form.cvv : ''))) errors.cvv = MESSAGES.cvvInvalid;

    var ok = Object.keys(errors).length === 0;
    return {
      ok: ok,
      errors: errors,
      outcome: ok ? card.outcome : null,
      brand: ok ? card.brand : null,
    };
  }

  /** A short, display-only OMT reference made from the checkout reference (already in the page address). */
  function omtReference(checkoutReference) {
    var tail = String(checkoutReference == null ? '' : checkoutReference).replace(/[^A-Za-z0-9]/g, '').slice(-8);
    return tail ? 'OMT-TEST-' + tail.toUpperCase() : 'OMT-TEST';
  }

  var api = {
    TEST_CARDS: TEST_CARDS,
    MESSAGES: MESSAGES,
    digitsOnly: digitsOnly,
    formatCardNumber: formatCardNumber,
    formatExpiry: formatExpiry,
    formatCvv: formatCvv,
    luhnValid: luhnValid,
    parseExpiry: parseExpiry,
    validateCard: validateCard,
    omtReference: omtReference,
  };

  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.SimulatedCheckoutForm = api;
})(typeof window !== 'undefined' ? window : this);
