/**
 * FR-060 temporary dietitian selection for the current browsing flow.
 * In-memory only — never written to the API or durable client storage.
 */

let selected = null;
const listeners = new Set();

function notify() {
  for (const listener of listeners) {
    try {
      listener(selected);
    } catch {
      // Listeners must not break selection updates.
    }
  }
}

function normalizeSelection(value) {
  if (!value || typeof value !== 'object') return null;
  const dietitianId = value.dietitianId || value.DietitianId;
  if (!dietitianId) return null;
  return {
    dietitianId: String(dietitianId),
    fullName: value.fullName ?? value.FullName ?? null,
    specialization: value.specialization ?? value.Specialization ?? null,
    clinicName: value.clinicName ?? value.ClinicName ?? null,
  };
}

function getSelectedDietitian() {
  return selected;
}

function setSelectedDietitian(value) {
  selected = normalizeSelection(value);
  notify();
  return selected;
}

function clearSelectedDietitian() {
  selected = null;
  notify();
}

function subscribeSelectedDietitian(listener) {
  if (typeof listener !== 'function') return () => {};
  listeners.add(listener);
  return () => listeners.delete(listener);
}

module.exports = {
  getSelectedDietitian,
  setSelectedDietitian,
  clearSelectedDietitian,
  subscribeSelectedDietitian,
  normalizeSelection,
};
