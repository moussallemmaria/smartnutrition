const test = require('node:test');
const assert = require('node:assert/strict');
const { POPPINS, poppinsFor, withPoppins } = require('./calmStyles');

test('font weights map to Poppins faces', () => {
  assert.equal(poppinsFor(undefined), POPPINS.regular);
  assert.equal(poppinsFor('normal'), POPPINS.regular);
  assert.equal(poppinsFor('400'), POPPINS.regular);
  assert.equal(poppinsFor('500'), POPPINS.medium);
  assert.equal(poppinsFor('600'), POPPINS.semibold);
  assert.equal(poppinsFor('bold'), POPPINS.bold);
  assert.equal(poppinsFor('700'), POPPINS.bold);
  assert.equal(poppinsFor('800'), POPPINS.heavy);
  assert.equal(poppinsFor('900'), POPPINS.heavy);
});

test('text styles get a face and lose fontWeight; other styles are untouched', () => {
  const out = withPoppins({
    title: { fontSize: 20, fontWeight: '800', color: 'red' },
    body: { fontSize: 14 },
    box: { padding: 4 },
    custom: { fontFamily: 'Other', fontWeight: '700' },
  });
  assert.deepEqual(out.title, { fontSize: 20, color: 'red', fontFamily: POPPINS.heavy });
  assert.deepEqual(out.body, { fontSize: 14, fontFamily: POPPINS.regular });
  assert.deepEqual(out.box, { padding: 4 });
  assert.deepEqual(out.custom, { fontFamily: 'Other', fontWeight: '700' });
});
