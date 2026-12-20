// "Other" answers on the profile's food choices (2026-12-18). The server stores allergies,
// diets and cuisines as fixed lookup ids, so typed answers go into existing free-text fields:
// - another allergy joins the foods to avoid (the meal planner leaves those foods out);
// - another diet or cuisine becomes a line in the plan notes ("Other diet: Keto"), saved for
//   the user and a dietitian but not applied automatically.

const NOTE_PREFIX = { diet: 'Other diet: ', cuisine: 'Other cuisine: ' };

const clean = (value) => String(value ?? '').replace(/\s+/g, ' ').trim();

// The typed answers of one kind, in the order they were added.
function otherNotes(notes, kind) {
  const prefix = NOTE_PREFIX[kind];
  return String(notes ?? '')
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line.startsWith(prefix))
    .map((line) => line.slice(prefix.length).trim())
    .filter(Boolean);
}

// The notes with one more line; unchanged when the answer is empty, already there, or too long.
function addOtherNote(notes, kind, value, maxLength = 500) {
  const answer = clean(value);
  const current = String(notes ?? '');
  if (!answer) return { notes: current, error: null };
  if (otherNotes(current, kind).some((item) => item.toLowerCase() === answer.toLowerCase())) {
    return { notes: current, error: null };
  }
  const line = `${NOTE_PREFIX[kind]}${answer}`;
  const next = current.trim() ? `${current.replace(/\s+$/, '')}\n${line}` : line;
  if (next.length > maxLength) return { notes: current, error: 'Your notes are full. Remove something first.' };
  return { notes: next, error: null };
}

function removeOtherNote(notes, kind, value) {
  const prefix = NOTE_PREFIX[kind];
  const target = clean(value).toLowerCase();
  return String(notes ?? '')
    .split('\n')
    .filter((line) => !(line.trim().startsWith(prefix) && line.trim().slice(prefix.length).trim().toLowerCase() === target))
    .join('\n')
    .trim();
}

// Another allergy as a food to avoid; unchanged when empty, already listed, or the list is full.
function addAvoidFood(foods, value, { maxCount = 50, maxLength = 160 } = {}) {
  const list = Array.isArray(foods) ? foods : [];
  const answer = clean(value).slice(0, maxLength);
  if (!answer) return { foods: list, error: null };
  if (list.some((item) => String(item).toLowerCase() === answer.toLowerCase())) return { foods: list, error: null };
  if (list.length >= maxCount) return { foods: list, error: `You can list up to ${maxCount} foods to skip.` };
  return { foods: [...list, answer], error: null };
}

module.exports = { otherNotes, addOtherNote, removeOtherNote, addAvoidFood };
