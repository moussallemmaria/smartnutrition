// FR-060 Dietitian Search and Profiles. Pure helpers for the dietitian screens.

const MODE_FILTERS = Object.freeze([
  { value: 'Online', label: '💻 Online' },
  { value: 'InPerson', label: '🏥 In person' },
]);

const AVAILABILITY_FILTERS = Object.freeze([
  { value: 7, label: 'Available this week' },
  { value: 14, label: 'Next 2 weeks' },
]);

function list(value) {
  return Array.isArray(value) ? value.filter(Boolean) : [];
}

function number(value) {
  if (value == null || value === '') return null;
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}

function pickSummary(raw) {
  if (!raw?.dietitianId) return null;
  return {
    dietitianId: raw.dietitianId,
    name: typeof raw.name === 'string' && raw.name.trim() ? raw.name.trim() : null,
    specialization: raw.specialization ?? null,
    languages: list(raw.languages),
    consultationPrice: number(raw.consultationPrice),
    consultationCurrency: raw.consultationCurrency ?? null,
    clinicId: raw.clinicId ?? null,
    clinicName: raw.clinicName ?? null,
    offersOnline: raw.offersOnline === true,
    offersInPerson: raw.offersInPerson === true,
    nextAvailableAt: raw.nextAvailableAt ?? null,
    openSlotsNextTwoWeeks: Number(raw.openSlotsNextTwoWeeks ?? 0),
  };
}

function pickSearch(raw) {
  const filters = raw?.filters ?? {};
  return {
    dietitians: list(raw?.dietitians).map(pickSummary).filter(Boolean),
    totalVerified: Number(raw?.totalVerified ?? 0),
    filters: {
      specialties: list(filters.specialties),
      languages: list(filters.languages),
      currencies: list(filters.currencies),
      clinics: list(filters.clinics).filter((item) => item?.clinicId && item?.name),
    },
    notes: list(raw?.notes),
  };
}

function pickProfile(raw) {
  const dietitian = pickSummary(raw?.dietitian);
  if (!dietitian) return null;
  return {
    dietitian,
    clinicAddress: raw?.clinicAddress ?? null,
    upcomingAvailability: list(raw?.upcomingAvailability).filter((slot) => slot?.availabilityId && slot?.startsAt),
    notes: list(raw?.notes),
  };
}

// Names come from a verified-names lookup; until it exists, show the specialty instead.
function displayName(dietitian) {
  if (dietitian?.name) return dietitian.name;
  return dietitian?.specialization ? `${dietitian.specialization} dietitian` : 'Dietitian';
}

function formatPrice(dietitian) {
  if (dietitian?.consultationPrice == null || !dietitian?.consultationCurrency) return 'Price not published';
  const amount = dietitian.consultationPrice;
  const text = Number.isInteger(amount) ? amount.toLocaleString('en-US') : amount.toFixed(2);
  return `${text} ${dietitian.consultationCurrency} per consultation`;
}

function formatModes(dietitian) {
  const modes = [];
  if (dietitian?.offersOnline) modes.push('Online');
  if (dietitian?.offersInPerson) modes.push('In person');
  return modes.length ? modes.join(' · ') : 'Visit type not set';
}

function formatSlot(iso, now = new Date()) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return null;
  const sameDay = date.toDateString() === now.toDateString();
  const tomorrow = new Date(now);
  tomorrow.setDate(now.getDate() + 1);
  const day = sameDay
    ? 'Today'
    : date.toDateString() === tomorrow.toDateString()
      ? 'Tomorrow'
      : date.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' });
  const time = date.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
  return `${day}, ${time}`;
}

function describeAvailability(dietitian, now = new Date()) {
  if (!dietitian?.nextAvailableAt) return 'No free open times in the next 2 weeks';
  const next = formatSlot(dietitian.nextAvailableAt, now);
  const count = dietitian.openSlotsNextTwoWeeks;
  return `Next: ${next} · ${count} open time${count === 1 ? '' : 's'} in 2 weeks`;
}

function formatSlotMode(mode) {
  if (mode === 'Online') return 'Online';
  if (mode === 'InPerson') return 'In person';
  return 'Online or in person';
}

// Query string for GET /api/account/dietitian-directory. Empty filters are left out.
function buildQuery(filters = {}) {
  const params = [];
  const add = (key, value) => {
    if (value == null || value === '') return;
    params.push(`${encodeURIComponent(key)}=${encodeURIComponent(String(value))}`);
  };
  add('specialty', filters.specialty);
  add('language', filters.language);
  add('mode', filters.mode);
  add('clinicId', filters.clinicId);
  add('availableWithinDays', filters.availableWithinDays);
  if (filters.maxPrice != null && filters.currency) {
    add('maxPrice', filters.maxPrice);
    add('currency', filters.currency);
  }
  return params.length ? `?${params.join('&')}` : '';
}

function activeFilterCount(filters = {}) {
  return ['specialty', 'language', 'mode', 'clinicId', 'availableWithinDays', 'maxPrice']
    .filter((key) => filters[key] != null && filters[key] !== '').length;
}

// Compact labels for the redesigned list (2026-12-20).
// Initials for the avatar circle; the server has no dietitian photos.
function initialsOf(dietitian) {
  const name = displayName(dietitian);
  const letters = name.split(/\s+/).filter(Boolean).map((part) => part[0].toUpperCase());
  return (letters.length > 1 ? letters[0] + letters[letters.length - 1] : letters[0] ?? 'D');
}

// "40 USD", or null when no price is published.
function shortPrice(dietitian) {
  if (dietitian?.consultationPrice == null || !dietitian?.consultationCurrency) return null;
  const amount = dietitian.consultationPrice;
  const text = Number.isInteger(amount) ? amount.toLocaleString('en-US') : amount.toFixed(2);
  return `${text} ${dietitian.consultationCurrency}`;
}

// "Tomorrow" / "Today" / "Tue, 22 Dec" without the time, or null when nothing is open.
function nextDay(dietitian, now = new Date()) {
  if (!dietitian?.nextAvailableAt) return null;
  const slot = formatSlot(dietitian.nextAvailableAt, now);
  return slot ? slot.slice(0, slot.lastIndexOf(',')) : null;
}

module.exports = {
  initialsOf,
  shortPrice,
  nextDay,
  MODE_FILTERS,
  AVAILABILITY_FILTERS,
  pickSummary,
  pickSearch,
  pickProfile,
  displayName,
  formatPrice,
  formatModes,
  formatSlot,
  formatSlotMode,
  describeAvailability,
  buildQuery,
  activeFilterCount,
};
