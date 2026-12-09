const test = require('node:test');
const assert = require('node:assert/strict');
const { connectionLine, formatNumber, weekBars, weekStats } = require('./activityUi');

test('activity UI: seven days ending today, missing days stay empty (not zero)', () => {
  const bars = weekBars('2026-12-09', [
    { activityDate: '2026-12-09', steps: 5240 },
    { activityDate: '2026-12-07', steps: 8000 },
    { activityDate: '2026-12-07', steps: 6000 },
    { activityDate: '2026-12-01', steps: 9999 },
  ]);
  assert.deepEqual(bars.map((b) => b.label), ['Thu', 'Fri', 'Sat', 'Sun', 'Mon', 'Tue', 'Wed']);
  assert.equal(bars[6].isToday, true);
  assert.equal(bars[6].steps, 5240);
  assert.equal(bars[4].steps, 8000);
  assert.equal(bars[0].steps, null);
  assert.equal(bars[4].fraction, 1);
  assert.equal(bars[0].fraction, 0);
});

test('activity UI: week total and the average over days with steps', () => {
  const stats = weekStats(weekBars('2026-12-09', [
    { activityDate: '2026-12-09', steps: 5000 },
    { activityDate: '2026-12-08', steps: 7000 },
  ]));
  assert.deepEqual(stats, { total: 12000, daysWithSteps: 2, average: 6000 });
  assert.equal(weekStats(weekBars('2026-12-09', [])).average, null);
});

test('activity UI: numbers and the connection line', () => {
  assert.equal(formatNumber(43415), '43,415');
  assert.equal(formatNumber(null), '—');
  assert.equal(connectionLine({ connected: true, availability: 'available', permissionStatus: 'granted' }), 'Connected · motion access allowed');
  assert.equal(connectionLine({ connected: false, availability: 'unavailable', permissionStatus: 'granted' }), 'Step sensor not available on this device');
  assert.equal(connectionLine({ connected: false, availability: 'available', permissionStatus: 'denied' }), 'Motion access is blocked');
  assert.equal(connectionLine({ connected: false, availability: 'available', permissionStatus: 'undetermined' }), 'Not connected');
});
