// Display helpers for the activity screen (FR-047 UI). Pure: no I/O.
const DAY_NAMES = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

function parseIsoDate(iso) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(iso || ''));
  if (!match) return null;
  return new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])));
}

function toIso(date) {
  return date.toISOString().slice(0, 10);
}

/**
 * The 7 days ending today, oldest first. A day with no saved steps has steps null
 * (shown as an empty bar, never as zero). Several sources on one day: the highest total.
 */
function weekBars(todayIso, recentDays = []) {
  const today = parseIsoDate(todayIso) ?? parseIsoDate(new Date().toISOString());
  const byDate = new Map();
  for (const day of recentDays) {
    const steps = Number(day?.steps);
    if (!day?.activityDate || !Number.isFinite(steps)) continue;
    const key = String(day.activityDate).slice(0, 10);
    byDate.set(key, Math.max(byDate.get(key) ?? 0, steps));
  }
  const bars = [];
  for (let offset = 6; offset >= 0; offset -= 1) {
    const date = new Date(today.getTime() - offset * 86400000);
    const iso = toIso(date);
    bars.push({
      date: iso,
      label: DAY_NAMES[date.getUTCDay()],
      steps: byDate.has(iso) ? byDate.get(iso) : null,
      isToday: offset === 0,
    });
  }
  const max = Math.max(0, ...bars.map((bar) => bar.steps ?? 0));
  return bars.map((bar) => ({ ...bar, fraction: bar.steps == null || max === 0 ? 0 : bar.steps / max }));
}

// Week total and the average over the days that have steps (missing days are not zeros).
function weekStats(bars) {
  const days = bars.filter((bar) => bar.steps != null);
  const total = days.reduce((sum, bar) => sum + bar.steps, 0);
  return {
    total,
    daysWithSteps: days.length,
    average: days.length ? Math.round(total / days.length) : null,
  };
}

function formatNumber(value) {
  if (value == null || !Number.isFinite(Number(value))) return '—';
  return Number(value).toLocaleString('en-US');
}

// One line about the phone connection.
function connectionLine({ connected, availability, permissionStatus }) {
  if (availability === 'unavailable') return 'Step sensor not available on this device';
  if (permissionStatus === 'denied') return 'Motion access is blocked';
  if (connected) return 'Connected · motion access allowed';
  return 'Not connected';
}

module.exports = { weekBars, weekStats, formatNumber, connectionLine };
