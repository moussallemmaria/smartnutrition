const { test } = require('node:test');
const assert = require('node:assert/strict');
const {
  bumpAssessmentEpoch,
  shouldAcceptAssessmentRefresh,
} = require('./assessmentStateGate.js');

test('refresh that started before a mutation is rejected after the epoch bumps', () => {
  let epoch = 0;
  const refreshStartedAt = epoch;

  // Replace opens the picker; when it closes, focus triggers refresh while upload runs.
  epoch = bumpAssessmentEpoch(epoch);
  assert.equal(epoch, 1);
  assert.equal(shouldAcceptAssessmentRefresh(refreshStartedAt, epoch), false);
});

test('refresh that starts after mutations still applies', () => {
  let epoch = 0;
  epoch = bumpAssessmentEpoch(epoch);
  epoch = bumpAssessmentEpoch(epoch);
  const refreshStartedAt = epoch;
  assert.equal(shouldAcceptAssessmentRefresh(refreshStartedAt, epoch), true);
});

test('successful upload epoch bump does not block a later focus refresh', () => {
  let epoch = 0;
  epoch = bumpAssessmentEpoch(epoch); // mutation
  const laterRefresh = epoch;
  assert.equal(shouldAcceptAssessmentRefresh(laterRefresh, epoch), true);
});
