// FR-069 Phase 6. Opens the simulated checkout and reports only how the browser closed.
// The result never says whether a payment succeeded: the caller always verifies with the backend.
//
// Native: WebBrowser.openAuthSessionAsync with the fixed return address, the same convention as
// Google sign-in. The returned URL is discarded; it carries nothing the app trusts.
// Web: a new tab (the page's own "return to SmartNutrition" text is the fallback). The app
// verifies when its tab is focused again.

const { PAYMENT_RETURN_URL } = require('./paymentUi');

async function openCheckoutUrl(url, { platform, webBrowser = null, openWindow = null } = {}) {
  if (!url) return { type: 'error' };
  if (platform === 'web') {
    let opened = null;
    try {
      opened = openWindow ? openWindow(url, '_blank') : null;
    } catch {
      opened = null;
    }
    if (!opened) return { type: 'blocked' };
    try {
      // The checkout tab gets no handle back to the app.
      opened.opener = null;
    } catch {
      // Some browsers refuse; the page never uses window.opener.
    }
    return { type: 'opened' };
  }
  if (!webBrowser?.openAuthSessionAsync) return { type: 'error' };
  try {
    const result = await webBrowser.openAuthSessionAsync(url, PAYMENT_RETURN_URL);
    const type = ['success', 'cancel', 'dismiss', 'locked'].includes(result?.type) ? result.type : 'error';
    return { type };
  } catch {
    return { type: 'error' };
  }
}

module.exports = { openCheckoutUrl };
