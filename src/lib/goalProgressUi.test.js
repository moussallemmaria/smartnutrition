// FR-081 Goal Progress: parsing, period text and the Progress screen's Goal tab.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { pickGoalProgress, periodRange, weightLine, goalTitle } = require('./goalProgressUi');
const { pickAnalytics } = require('./progressUi');

const raw = {
  current: { goal: 'LoseWeight', goalLabel: 'Lose weight', startedOn: '2026-11-21', endedOn: null, isCurrent: true, startWeightKg: 69.5, latestWeightKg: 70, weightChangeKg: 0.5, weightRecordCount: 2, interpretation: 'Recorded weight is up 0.5 kg.', hasEnoughData: true },
  history: [{ goal: 'GainWeight', goalLabel: 'Gain weight', startedOn: null, endedOn: '2026-11-20', isCurrent: false, startWeightKg: 68, latestWeightKg: 69.5, weightChangeKg: 1.5, weightRecordCount: 2, hasEnoughData: true }, null],
};

test('current goal progress and history are parsed for every tier', () => {
  const parsed = pickGoalProgress(raw);
  assert.equal(parsed.current.goal, 'LoseWeight');
  assert.equal(parsed.current.isCurrent, true);
  assert.equal(parsed.history.length, 1);
  assert.equal(parsed.history[0].goal, 'GainWeight');
  // Free payload (no detailed section) still carries goal progress.
  const analytics = pickAnalytics({ access: { accessMode: 'Basic' }, basic: {}, detailed: null, goalProgress: raw });
  assert.equal(analytics.detailed, null);
  assert.equal(analytics.goalProgress.current.weightChangeKg, 0.5);
  assert.equal(pickAnalytics({ basic: {} }).goalProgress, null);
});

test('period text shows the dates, the weight change and the no-data cases', () => {
  const parsed = pickGoalProgress(raw);
  assert.match(periodRange(parsed.current, 'en-GB'), /^Since 21 Nov 2026$/);
  assert.match(periodRange(parsed.history[0], 'en-GB'), /^Until 20 Nov 2026$/);
  assert.equal(periodRange({ isCurrent: true }), 'Since you started');
  assert.equal(weightLine(parsed.current), '69.5 kg → 70 kg (+0.5 kg)');
  assert.equal(weightLine({ startWeightKg: 74, latestWeightKg: 71.5, weightChangeKg: -2.5 }), '74 kg → 71.5 kg (−2.5 kg)');
  assert.match(weightLine({ latestWeightKg: 70 }), /Record another weight/);
  assert.equal(weightLine({}), 'No progress weights recorded in this period.');
  assert.equal(goalTitle({}), 'No goal set');
});

test('the Progress screen has a Goal tab showing current and earlier goals', () => {
  const screen = fs.readFileSync(path.join(__dirname, '..', 'app', 'progress', 'index.js'), 'utf8');
  assert.match(screen, /\{ value: 'goal', label: 'Goal' \}/);
  assert.match(screen, /panel === 'goal'/);
  assert.match(screen, /analytics\.goalProgress\.current/);
  assert.match(screen, /analytics\.goalProgress\.history/);
  assert.match(screen, /No earlier goals/);
});
