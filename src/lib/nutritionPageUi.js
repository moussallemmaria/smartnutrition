// Display helpers for the one-screen Nutrition page (FR-005 UI). Pure: no I/O.

// The first sentence of the server's direction text, shortened with "…" past max characters.
function firstSentence(text, max = 90) {
  const clean = String(text || '').replace(/\s+/g, ' ').trim();
  if (!clean) return '';
  const match = /^(.+?[.!?])(\s|$)/.exec(clean);
  const sentence = match ? match[1] : clean;
  if (sentence.length <= max) return sentence;
  const cut = sentence.slice(0, max - 1);
  const lastSpace = cut.lastIndexOf(' ');
  return `${(lastSpace > max * 0.6 ? cut.slice(0, lastSpace) : cut).replace(/[\s,;:]+$/, '')}…`;
}

// Allergies, preferences, dislikes and medical conditions as short chips.
function profileChips(assessment) {
  if (!assessment) return [];
  return [
    ...(assessment.allergyNames ?? []).map((name) => `${name} allergy`),
    ...(assessment.dietaryPreferenceNames ?? []),
    ...(assessment.foodDislikes ?? []).map((name) => `Dislikes ${name}`),
    ...(assessment.medicalConditionNames ?? []),
  ].filter(Boolean);
}

// "3 of 4" for the plan checklist row.
function checklistProgress(steps) {
  const list = Array.isArray(steps) ? steps : [];
  return { done: list.filter((step) => step.done).length, total: list.length };
}

module.exports = { firstSentence, profileChips, checklistProgress };
