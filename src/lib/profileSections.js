// Edit one part of an existing profile on a single page (2026-12-08), instead of walking
// through all eleven steps. Each section lists the Edit profile step keys it shows.
const PROFILE_SECTIONS = Object.freeze({
  you: {
    title: 'About you',
    description: 'Your name, birthday and body measurements.',
    icon: '👋',
    steps: ['you', 'body'],
  },
  activity: {
    title: 'Activity and goal',
    description: 'How active you are and what you are working towards.',
    icon: '🏃',
    steps: ['activity', 'goal'],
  },
  food: {
    title: 'Food preferences',
    description: 'Allergies, diet, favourite cuisines and foods you skip.',
    icon: '🍽️',
    steps: ['allergies', 'diet', 'cuisines', 'dislikes'],
  },
  planning: {
    title: 'Planning',
    description: 'Meals per day, budget and notes for your plan.',
    icon: '🗓️',
    steps: ['planning', 'notes'],
  },
  health: {
    title: 'Health',
    description: 'If you add a condition, a dietitian reviews it before automatic meal plans are created.',
    icon: '🩺',
    steps: ['health'],
  },
});

// Short sub-headings when several steps share one page.
const PART_TITLES = Object.freeze({
  you: 'Name and birthday',
  body: 'Body',
  activity: 'Activity level',
  goal: 'Goal and workouts',
  allergies: 'Allergies',
  diet: 'Dietary preferences',
  cuisines: 'Cuisines you love',
  dislikes: "Foods you'd rather skip",
  planning: 'Meals and budget',
  notes: 'Notes for your plan',
  health: 'Medical conditions',
});

// The section to edit, or null for the full step-by-step editor (always for a new profile).
function resolveProfileSection(sectionParam, { hasExistingProfile = false } = {}) {
  if (!hasExistingProfile) return null;
  const raw = Array.isArray(sectionParam) ? sectionParam[0] : sectionParam;
  if (typeof raw !== 'string') return null;
  return Object.prototype.hasOwnProperty.call(PROFILE_SECTIONS, raw) ? raw : null;
}

// returnTo (optional) brings the user back to that screen after saving, e.g. 'nutrition-assessment'.
function profileSectionHref(section, { returnTo } = {}) {
  const base = `/profile/edit?section=${encodeURIComponent(section)}`;
  return returnTo ? `${base}&returnTo=${encodeURIComponent(returnTo)}` : base;
}

// Which section holds each field the nutrition assessment can report as missing (2026-12-15).
const MISSING_FIELD_SECTIONS = Object.freeze({
  dateOfBirth: 'you',
  gender: 'you',
  heightCm: 'you',
  weightKg: 'you',
  activityLevel: 'activity',
  goal: 'activity',
});

// The one section that holds every missing field, or null when they span several sections
// (or the profile does not exist yet): then the full step-by-step editor is the better fit.
function sectionForMissingFields(fields) {
  const sections = new Set(
    (Array.isArray(fields) ? fields : []).map((item) => MISSING_FIELD_SECTIONS[item?.field] ?? null),
  );
  if (sections.size !== 1 || sections.has(null)) return null;
  return [...sections][0];
}

module.exports = { PROFILE_SECTIONS, PART_TITLES, resolveProfileSection, profileSectionHref, sectionForMissingFields };
