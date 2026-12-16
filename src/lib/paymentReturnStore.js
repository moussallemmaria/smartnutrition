// FR-069 Phase 6. Which appointment's checkout is open in the browser, in memory only.
// Holds no checkout link, token, amount or payment result; it is lost when the app closes,
// and then the pay screen reads the current attempt from the server instead.

let pending = null;

function setPendingPaymentReturn({ appointmentId, paymentId }, now = Date.now()) {
  pending = appointmentId ? { appointmentId: String(appointmentId), paymentId: paymentId ? String(paymentId) : null, openedAt: now } : null;
}

// FR-075: a clinic platform fee checkout, opened from the fee screen. Same rules: ids only, memory only.
function setPendingFeeReturn({ clinicId, feeId, paymentId }, now = Date.now()) {
  pending = clinicId && feeId
    ? { kind: 'fee', clinicId: String(clinicId), feeId: String(feeId), paymentId: paymentId ? String(paymentId) : null, openedAt: now }
    : null;
}

function clearPendingFeeReturn(feeId = null) {
  if (pending?.kind === 'fee' && (!feeId || pending.feeId === String(feeId))) pending = null;
}

function getPendingPaymentReturn() {
  return pending;
}

function clearPendingPaymentReturn(appointmentId = null) {
  if (!appointmentId || pending?.appointmentId === String(appointmentId)) pending = null;
}

module.exports = {
  setPendingPaymentReturn,
  getPendingPaymentReturn,
  clearPendingPaymentReturn,
  setPendingFeeReturn,
  clearPendingFeeReturn,
};
