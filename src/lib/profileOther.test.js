const test = require('node:test');
const assert = require('node:assert/strict');
const { addAvoidFood, addOtherNote, otherNotes, removeOtherNote } = require('./profileOther');

test('other diets and cuisines are lines in the plan notes', () => {
  let { notes } = addOtherNote('Prefer quick dinners', 'diet', '  Keto ');
  assert.equal(notes, 'Prefer quick dinners\nOther diet: Keto');
  ({ notes } = addOtherNote(notes, 'cuisine', 'Ethiopian'));
  assert.deepEqual(otherNotes(notes, 'diet'), ['Keto']);
  assert.deepEqual(otherNotes(notes, 'cuisine'), ['Ethiopian']);
  // Same answer twice is ignored; removing leaves the rest.
  assert.equal(addOtherNote(notes, 'diet', 'keto').notes, notes);
  assert.equal(removeOtherNote(notes, 'diet', 'Keto'), 'Prefer quick dinners\nOther cuisine: Ethiopian');
});

test('notes that would grow past the limit are refused with a message', () => {
  const full = 'x'.repeat(495);
  const result = addOtherNote(full, 'diet', 'Keto', 500);
  assert.equal(result.notes, full);
  assert.match(result.error, /full/);
});

test('another allergy joins the foods to avoid', () => {
  assert.deepEqual(addAvoidFood(['olives'], ' Kiwi ').foods, ['olives', 'Kiwi']);
  assert.deepEqual(addAvoidFood(['kiwi'], 'Kiwi').foods, ['kiwi']);
  assert.deepEqual(addAvoidFood([], '   ').foods, []);
  assert.match(addAvoidFood(['a', 'b'], 'c', { maxCount: 2 }).error, /up to 2/);
});
