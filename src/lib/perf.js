// Lightweight timing helpers for Development performance checks.

function nowMs() {
  return typeof performance !== 'undefined' && typeof performance.now === 'function'
    ? performance.now()
    : Date.now();
}

function startTimer(label) {
  const startedAt = nowMs();
  return {
    label,
    end(extra) {
      const ms = Math.round((nowMs() - startedAt) * 10) / 10;
      if (typeof __DEV__ !== 'undefined' && __DEV__) {
        // eslint-disable-next-line no-console
        console.log(`[perf] ${label}: ${ms}ms`, extra ?? '');
      }
      return ms;
    },
  };
}

module.exports = { nowMs, startTimer };
