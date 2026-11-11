const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  sanitizeText,
  describeThrownError,
  describeRequestUrl,
  describeFormDataFile,
} = require('./uploadErrorDiag.js');

test('sanitizeText redacts bearer tokens and file paths', () => {
  const text = sanitizeText(
    'Bearer abc.def.ghi failed file:///var/mobile/Containers/Data/tmp/ImagePicker/x.jpg',
  );
  assert.match(text, /Bearer \[redacted\]/);
  assert.match(text, /file:\/\/\[path\]\.jpg/);
  assert.doesNotMatch(text, /abc\.def\.ghi/);
  assert.doesNotMatch(text, /\/var\/mobile/);
});

test('describeThrownError captures name message string and cause safely', () => {
  const err = new Error('Network request failed');
  err.name = 'TypeError';
  err.cause = new Error('socket hang up');
  const described = describeThrownError(err);
  assert.equal(described.name, 'TypeError');
  assert.equal(described.message, 'Network request failed');
  assert.match(described.string, /Network request failed/);
  assert.equal(described.causeName, 'Error');
  assert.equal(described.causeMessage, 'socket hang up');
});

test('describeRequestUrl never embeds the assessment id value', () => {
  const described = describeRequestUrl(
    'http://192.168.0.110:5228',
    'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
  );
  assert.equal(described.host, '192.168.0.110:5228');
  assert.equal(described.assessmentIdFormat, 'uuid');
  assert.equal(described.pathTemplate, '/api/account/body-assessments/{id}/photos');
  assert.doesNotMatch(JSON.stringify(described), /aaaaaaaa/);
});

test('describeFormDataFile reports structure without absolute paths', () => {
  const described = describeFormDataFile({
    uri: 'file:///private/var/mobile/secret/photo.jpg',
    name: 'photo.jpg',
    type: 'image/jpeg',
  });
  assert.deepEqual(described.fields, ['view', 'file']);
  assert.equal(described.file.scheme, 'file');
  assert.equal(described.file.hasExtension, true);
  assert.equal(described.file.name, 'photo.jpg');
  assert.doesNotMatch(JSON.stringify(described), /private\/var/);
});
