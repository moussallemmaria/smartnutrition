const test = require('node:test');
const assert = require('node:assert/strict');
const { PROFILE_SECTIONS, resolveProfileSection, profileSectionHref } = require('./profileSections');

const ALL_STEPS = ['you', 'body', 'activity', 'goal', 'allergies', 'diet', 'cuisines', 'dislikes', 'planning', 'notes', 'health'];

test('every Edit profile step belongs to exactly one section', () => {
  const steps = Object.values(PROFILE_SECTIONS).flatMap((section) => section.steps);
  assert.deepEqual([...steps].sort(), [...ALL_STEPS].sort());
  assert.equal(new Set(steps).size, steps.length);
});

test('a section is used only for an existing profile and a known key', () => {
  assert.equal(resolveProfileSection('food', { hasExistingProfile: true }), 'food');
  assert.equal(resolveProfileSection(['health'], { hasExistingProfile: true }), 'health');
  assert.equal(resolveProfileSection('food', { hasExistingProfile: false }), null);
  assert.equal(resolveProfileSection('unknown', { hasExistingProfile: true }), null);
  assert.equal(resolveProfileSection(undefined, { hasExistingProfile: true }), null);
});

test('section links open the editor for that section', () => {
  assert.equal(profileSectionHref('planning'), '/profile/edit?section=planning');
});

test('every step has a short sub-heading for section pages', () => {
  const { PART_TITLES } = require('./profileSections');
  for (const key of ALL_STEPS) assert.ok(PART_TITLES[key], key);
});

// 2026-12-15: section links can return to the screen that opened them, and missing details
// open just the section that holds them.
const { sectionForMissingFields } = require('./profileSections');

test('section links can bring the user back after saving', () => {
  assert.equal(
    profileSectionHref('food', { returnTo: 'nutrition-assessment' }),
    '/profile/edit?section=food&returnTo=nutrition-assessment',
  );
});

test('missing details open the one section that holds them', () => {
  assert.equal(sectionForMissingFields([{ field: 'heightCm' }, { field: 'weightKg' }]), 'you');
  assert.equal(sectionForMissingFields([{ field: 'goal' }]), 'activity');
  // Spread over two sections, or no profile yet: the full editor.
  assert.equal(sectionForMissingFields([{ field: 'heightCm' }, { field: 'goal' }]), null);
  assert.equal(sectionForMissingFields([{ field: 'profile' }]), null);
  assert.equal(sectionForMissingFields([]), null);
});
