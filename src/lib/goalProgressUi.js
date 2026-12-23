// FR-081 Goal Progress. Pure helpers: parse the API's goalProgress block and describe each goal period.
// Values are recorded progress weights only; nothing is estimated here.

function num(value) {
  if (value === null || value === undefined || value === '') return null;
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}

function pickPeriod(raw, isCurrentFallback = false) {
  if (!raw || typeof raw !== 'object') return null;
  return {
    goal: raw.goal ?? null,
    goalLabel: raw.goalLabel ?? null,
    startedOn: raw.startedOn ?? null,
    endedOn: raw.endedOn ?? null,
    isCurrent: raw.isCurrent ?? isCurrentFallback,
    startWeightKg: num(raw.startWeightKg),
    latestWeightKg: num(raw.latestWeightKg),
    weightChangeKg: num(raw.weightChangeKg),
    weightRecordCount: Number(raw.weightRecordCount ?? 0) || 0,
    interpretation: raw.interpretation ?? null,
    hasEnoughData: raw.hasEnoughData === true,
  };
}

function pickGoalProgress(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const current = pickPeriod(raw.current, true);
  if (!current) return null;
  const history = Array.isArray(raw.history) ? raw.history.map((item) => pickPeriod(item)).filter(Boolean) : [];
  return { current, history };
}

function formatDay(value, locale) {
  if (!value) return null;
  const date = new Date(`${value}T12:00:00`);
  if (Number.isNaN(date.getTime())) return null;
  return date.toLocaleDateString(locale, { day: 'numeric', month: 'short', year: 'numeric' });
}

function kg(value) {
  return `${Math.round(value * 10) / 10} kg`;
}

// "Since 1 Dec 2026", "1 Nov 2026 – 30 Nov 2026", "Until 30 Nov 2026" or "Since you started".
function periodRange(period, locale) {
  const start = formatDay(period?.startedOn, locale);
  const end = formatDay(period?.endedOn, locale);
  if (period?.isCurrent) return start ? `Since ${start}` : 'Since you started';
  if (start && end) return `${start} – ${end}`;
  if (end) return `Until ${end}`;
  return start ? `From ${start}` : '';
}

// "74 kg → 71.5 kg (−2.5 kg)" or the reason there is no change yet.
function weightLine(period) {
  if (!period) return '';
  if (period.startWeightKg != null && period.latestWeightKg != null && period.weightChangeKg != null) {
    const change = period.weightChangeKg;
    const sign = change > 0 ? '+' : change < 0 ? '−' : '±';
    return `${kg(period.startWeightKg)} → ${kg(period.latestWeightKg)} (${sign}${kg(Math.abs(change))})`;
  }
  if (period.latestWeightKg != null) return `Latest ${kg(period.latestWeightKg)}. Record another weight to see the change.`;
  return 'No progress weights recorded in this period.';
}

function goalTitle(period) {
  return period?.goalLabel || (period?.goal ? period.goal : 'No goal set');
}

module.exports = { pickGoalProgress, periodRange, weightLine, goalTitle, formatDay };
