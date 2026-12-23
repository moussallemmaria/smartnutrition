// FR-069 Phase 6. Mobile deposit payment flow, without React, so it can be tested with mocked APIs.
//
// Rules kept here:
// - Only the backend's verify result can confirm a payment. A browser closing, the return link
//   arriving, or anything the checkout page showed is never treated as success.
// - One action at a time: a second start (double tap, foreground event) while one is running is ignored.
// - The checkout link is used once to open the browser and is not kept in state.
// - Nothing starts a payment automatically; returning or foregrounding only verifies.

const {
  PAYMENT_MESSAGES,
  canSwitchMethod,
  checkoutUrl,
  describeAttempt,
  describeRequestFailure,
  pickPaymentAttempt,
  pickPaymentMethods,
  withoutCheckoutLink,
} = require('./paymentUi');

function initialState() {
  return {
    phase: 'loading',
    methods: null,
    methodsFailure: null,
    selectedMethod: null,
    attempt: null,
    view: null,
    message: null,
    failure: null,
    awaitingReturn: false,
    webReturnHint: false,
    unauthorized: false,
  };
}

/**
 * api: { listMethods(), currentAttempt(appointmentId), startAttempt(appointmentId, method),
 *        verifyAttempt(appointmentId, paymentId), cancelAttempt(appointmentId, paymentId) }
 *        — already bound to the user's session.
 * openCheckout(url) resolves to { type }: success | cancel | dismiss | opened (web tab) | blocked | error.
 */
function createDepositPaymentFlow({
  api,
  openCheckout,
  apiBaseUrl,
  appointmentId,
  returnStore = null,
  canStart = () => true,
  onChange = () => {},
  onConfirmed = () => {},
  onAppointmentChanged = () => {},
}) {
  let state = initialState();
  let busy = false;
  let disposed = false;

  const set = (patch) => {
    state = { ...state, ...patch };
    if (!disposed) onChange(state);
  };

  const setAttempt = (attempt, extra = {}) => {
    const kept = withoutCheckoutLink(attempt);
    set({ attempt: kept, view: describeAttempt(kept), ...extra });
  };

  const exclusive = async (work) => {
    if (busy || disposed) return state;
    busy = true;
    try {
      await work();
    } finally {
      busy = false;
      if (state.phase !== 'ready' && !state.unauthorized) set({ phase: 'ready' });
    }
    return state;
  };

  const handleUnauthorized = (result) => {
    if (result?.unauthorized) {
      set({ unauthorized: true });
      return true;
    }
    return false;
  };

  async function loadMethods() {
    const result = await api.listMethods();
    if (handleUnauthorized(result)) return false;
    if (!result.ok) {
      // A server without this endpoint counts as "no online payment", the FR-063 behaviour.
      if (result.notFound) {
        set({ methods: pickPaymentMethods(null), methodsFailure: null });
        return true;
      }
      set({ methods: null, methodsFailure: describeRequestFailure(result) || { kind: 'danger', title: PAYMENT_MESSAGES.methodsFailed } });
      return false;
    }
    const methods = result.methods;
    const selected = methods.methods.some((item) => item.method === state.selectedMethod)
      ? state.selectedMethod
      : methods.methods[0]?.method ?? null;
    set({ methods, methodsFailure: null, selectedMethod: selected });
    return true;
  }

  async function loadCurrent() {
    const result = await api.currentAttempt(appointmentId);
    if (handleUnauthorized(result)) return;
    if (result.ok) {
      setAttempt(result.attempt);
      if (
        result.attempt?.method &&
        state.methods?.methods.some((item) => item.method === result.attempt.method)
      ) {
        set({ selectedMethod: result.attempt.method });
      }
      return;
    }
    if (result.notFound) {
      setAttempt(null);
      return;
    }
    // While online payment is off, attempt history is optional; otherwise say it could not be read.
    if (state.methods?.available) set({ failure: describeRequestFailure(result) });
  }

  async function verifyNow() {
    const attempt = state.attempt;
    if (!attempt?.paymentId) return;
    set({ phase: 'verifying', awaitingReturn: false, webReturnHint: false, message: { kind: 'warning', title: PAYMENT_MESSAGES.checking } });
    const result = await api.verifyAttempt(appointmentId, attempt.paymentId);
    if (handleUnauthorized(result)) return;
    if (!result.ok) {
      const failure = describeRequestFailure(result);
      set({ failure, message: null });
      if (result.notFound) await loadCurrent();
      return;
    }
    returnStore?.clearPendingPaymentReturn(appointmentId);
    const before = attempt.appointmentStatus;
    setAttempt(result.attempt, { message: null, failure: null });
    // Only the server's verified Succeeded status confirms the deposit.
    if (state.view?.confirmed) onConfirmed(state.attempt);
    else if (state.attempt?.appointmentStatus && state.attempt.appointmentStatus !== before) {
      onAppointmentChanged(state.attempt);
    }
  }

  async function openAndReturn(attempt) {
    const url = checkoutUrl(apiBaseUrl, attempt.checkoutPath);
    setAttempt(attempt, { message: null, failure: null });
    if (!url) {
      set({ failure: { kind: 'danger', title: PAYMENT_MESSAGES.checkoutLinkInvalid, retryable: true } });
      return;
    }
    returnStore?.setPendingPaymentReturn({ appointmentId, paymentId: attempt.paymentId });
    set({ phase: 'checkout', awaitingReturn: true });
    let outcome;
    try {
      outcome = await openCheckout(url);
    } catch {
      outcome = { type: 'error' };
    }
    const type = outcome?.type || 'error';
    if (type === 'opened') {
      // Expo Web: the checkout is in another tab. Verify when this tab is focused again.
      set({ phase: 'ready', webReturnHint: true, message: { kind: 'warning', title: PAYMENT_MESSAGES.webReturn } });
      return;
    }
    if (type === 'blocked') {
      returnStore?.clearPendingPaymentReturn(appointmentId);
      set({ awaitingReturn: false, failure: { kind: 'warning', title: PAYMENT_MESSAGES.popupBlocked, retryable: true } });
      return;
    }
    // success (return link), cancel or dismiss (browser closed), error: all are only "check now".
    await verifyNow();
  }

  const flow = {
    getState: () => state,
    isBusy: () => busy,

    /** Methods first, then the current attempt. A Pending attempt is verified once on open. */
    load: ({ verifyPending = true } = {}) =>
      exclusive(async () => {
        set({ phase: 'loading', message: null, failure: null });
        const ok = await loadMethods();
        if (!ok || state.unauthorized) return;
        await loadCurrent();
        if (verifyPending && state.methods?.available && state.attempt?.status === 'Pending') {
          await verifyNow();
        }
      }),

    select(method) {
      if (busy || !state.methods?.methods.some((item) => item.method === method)) return false;
      set({ selectedMethod: method });
      return true;
    },

    /** Starts (or, for the same method, resumes) the attempt and opens its checkout. */
    start: () =>
      exclusive(async () => {
        const method = state.selectedMethod;
        if (!state.methods?.available || !method || !canStart()) return;
        set({ phase: 'starting', message: null, failure: null, webReturnHint: false });
        // Only the method is sent. Amount and currency always come from the server.
        const result = await api.startAttempt(appointmentId, method);
        if (handleUnauthorized(result)) return;
        if (!result.ok) {
          const failure = describeRequestFailure(result);
          set({ failure });
          if (failure?.reloadMethods) await loadMethods();
          if (failure?.previousStillOpen || failure?.alreadyConfirmed) await loadCurrent();
          // The open attempt was paid before it could be replaced: confirmed by the server, never by the app.
          if (failure?.alreadyConfirmed && state.view?.confirmed) {
            set({ failure: null });
            onConfirmed(state.attempt);
            return;
          }
          if (failure?.reloadAppointment) onAppointmentChanged(state.attempt);
          return;
        }
        await openAndReturn(result.attempt);
      }),

    /**
     * BR-059: pay with another enabled method while an attempt is open. The server closes the open checkout
     * first (Superseded) and opens the new one; the hold is never extended. A paid open attempt is kept.
     */
    switchMethod(method) {
      if (busy || !canSwitchMethod(state.attempt, state.methods, method) || !canStart()) {
        return Promise.resolve(state);
      }
      set({ selectedMethod: method });
      return flow.start();
    },

    /** The user gives up the open attempt. The server's resulting status is shown; nothing is assumed. */
    cancelAttempt: () =>
      exclusive(async () => {
        const attempt = state.attempt;
        if (attempt?.status !== 'Pending' || !attempt.paymentId || typeof api.cancelAttempt !== 'function') return;
        set({ phase: 'cancelling', message: null, failure: null, webReturnHint: false });
        const result = await api.cancelAttempt(appointmentId, attempt.paymentId);
        if (handleUnauthorized(result)) return;
        if (!result.ok) {
          set({ failure: describeRequestFailure(result) });
          if (result.notFound) await loadCurrent();
          return;
        }
        returnStore?.clearPendingPaymentReturn(appointmentId);
        setAttempt(result.attempt, { awaitingReturn: false, message: null, failure: null });
        if (state.view?.confirmed) onConfirmed(state.attempt);
        else if (state.attempt?.appointmentStatus && state.attempt.appointmentStatus !== attempt.appointmentStatus) {
          onAppointmentChanged(state.attempt);
        }
      }),

    /** Opens the open attempt again: the same method resumes it with its original expiry. */
    resume() {
      const method = state.attempt?.method;
      if (busy || state.attempt?.status !== 'Pending' || !method) return Promise.resolve(state);
      if (!state.methods?.methods.some((item) => item.method === method)) return Promise.resolve(state);
      set({ selectedMethod: method });
      return flow.start();
    },

    /** "Check payment status", the browser's return, or the app coming back to the foreground. */
    verify: () =>
      exclusive(async () => {
        if (!state.attempt) {
          await loadCurrent();
          return;
        }
        await verifyNow();
      }),

    /** AppState became active. Verifies only if a checkout was opened and not yet checked. */
    onAppActive() {
      if (!state.awaitingReturn || busy) return Promise.resolve(state);
      return flow.verify();
    },

    dispose() {
      disposed = true;
    },
  };
  return flow;
}

module.exports = { createDepositPaymentFlow, initialState };
