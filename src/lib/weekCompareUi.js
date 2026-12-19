// Compare tab: this period against the one before it, from the progress API's recorded days.
// The page loads twice the period (14 or 60 days) and this file splits it in half. Pure: no I/O.

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

function parseIso(iso) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(iso || ''));
  return match ? new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3]))) : null;
}

function toIso(date) {
  return date.toISOString().slice(0, 10);
}

function addDays(iso, days) {
  const date = parseIso(iso);
  return date ? toIso(new Date(date.getTime() + days * 86400000)) : iso;
}

// The two periods: [previousStart, previousEnd] and [currentStart, end].
function periods(endIso, days) {
  const currentStart = addDays(endIso, -(days - 1));
  const previousEnd = addDays(currentStart, -1);
  const previousStart = addDays(previousEnd, -(days - 1));
  return { previous: { start: previousStart, end: previousEnd }, current: { start: currentStart, end: endIso } };
}

const inside = (iso, period) => Boolean(iso) && iso >= period.start && iso <= period.end;

function shortDate(iso) {
  const date = parseIso(iso);
  return date ? `${MONTHS[date.getUTCMonth()]} ${date.getUTCDate()}` : '';
}

// "Dec 9 – 15 vs Dec 2 – 8" (month repeated only when it changes).
function periodLabel(range) {
  const a = parseIso(range.start);
  const b = parseIso(range.end);
  if (!a || !b) return '';
  return a.getUTCMonth() === b.getUTCMonth()
    ? `${MONTHS[a.getUTCMonth()]} ${a.getUTCDate()} – ${b.getUTCDate()}`
    : `${shortDate(range.start)} – ${shortDate(range.end)}`;
}

function average(values) {
  return values.length ? values.reduce((sum, v) => sum + v, 0) / values.length : null;
}

function latestWeight(rows, period) {
  const list = rows
    .filter((row) => inside(String(row?.recordedOn || '').slice(0, 10), period) && Number.isFinite(Number(row.weightKg)))
    .sort((a, b) => String(a.recordedOn).localeCompare(String(b.recordedOn)));
  return list.length ? Number(list[list.length - 1].weightKg) : null;
}

function averageOf(rows, period, dateKey, valueKey, keep = (v) => Number.isFinite(v)) {
  return average(
    rows
      .filter((row) => inside(String(row?.[dateKey] || '').slice(0, 10), period))
      .map((row) => Number(row[valueKey]))
      .filter(keep),
  );
}

function mealsDonePercent(rows, period) {
  const list = rows.filter((row) => inside(String(row?.planDate || '').slice(0, 10), period));
  const done = list.reduce((sum, row) => sum + (Number(row.completedSlots) || 0), 0);
  const total = list.reduce(
    (sum, row) => sum + (Number(row.completedSlots) || 0) + (Number(row.skippedSlots) || 0) + (Number(row.plannedSlots) || 0),
    0,
  );
  return total ? (done / total) * 100 : null;
}

const round1 = (value) => Math.round(value * 10) / 10;
const thousands = (value) => Math.round(value).toLocaleString('en-US');

function signed(value, text) {
  if (value > 0) return `+${text}`;
  if (value < 0) return `−${text}`;
  return text;
}

// Which direction counts as good for weight follows the goal; otherwise the change is neutral.
function weightDirection(goalLabel) {
  const goal = String(goalLabel || '').toLowerCase();
  if (goal.includes('lose')) return -1;
  if (goal.includes('gain')) return 1;
  return 0;
}

function build({ key, label, icon, tone, before, after, unit, format, changeText, goodDirection }) {
  const both = before != null && after != null;
  const diff = both ? after - before : null;
  const max = Math.max(before ?? 0, after ?? 0);
  // Weight bars use a scale around the two values, so a small change is still visible.
  const low = key === 'weight' && both ? Math.min(before, after) * 0.98 : 0;
  const span = max - low || 1;
  return {
    key,
    label,
    icon,
    tone,
    unit,
    before: before == null ? '—' : format(before),
    after: after == null ? '—' : format(after),
    beforeFraction: before == null ? 0 : Math.max(0.06, (before - low) / span),
    afterFraction: after == null ? 0 : Math.max(0.06, (after - low) / span),
    change: diff == null ? null : signed(diff, changeText(Math.abs(diff))),
    direction: diff == null || diff === 0 ? 0 : Math.sign(diff),
    good: diff == null || diff === 0 || goodDirection === 0 ? null : Math.sign(diff) === goodDirection,
  };
}

// The four rows of the Compare tab. Missing data shows a dash and no change, never a made-up value.
function weekComparison(analytics, days) {
  const tracking = analytics?.tracking ?? {};
  const end = String(analytics?.windowEnd || '').slice(0, 10) || toIso(new Date());
  const range = periods(end, days);
  const pick = (fn) => [fn(range.previous), fn(range.current)];

  const [weightBefore, weightAfter] = pick((p) => latestWeight(tracking.weightHistory ?? [], p));
  const [waterBefore, waterAfter] = pick((p) => averageOf(tracking.waterByDay ?? [], p, 'date', 'consumedMl', (v) => Number.isFinite(v) && v > 0));
  const [kcalBefore, kcalAfter] = pick((p) => averageOf(tracking.nutritionByDay ?? [], p, 'date', 'calories'));
  const [mealsBefore, mealsAfter] = pick((p) => mealsDonePercent(tracking.mealAdherenceByDay ?? [], p));

  return {
    title: `${periodLabel(range.current)} vs ${periodLabel(range.previous)}`,
    rows: [
      build({
        key: 'weight', label: 'Weight', icon: 'scale-outline', tone: 'sage', unit: 'kg',
        before: weightBefore, after: weightAfter, format: (v) => String(round1(v)),
        changeText: (v) => `${round1(v)} kg`, goodDirection: weightDirection(analytics?.goalLabel),
      }),
      build({
        key: 'water', label: 'Water', icon: 'water-outline', tone: 'mist', unit: 'L a day',
        before: waterBefore == null ? null : waterBefore / 1000, after: waterAfter == null ? null : waterAfter / 1000,
        format: (v) => String(round1(v)), changeText: (v) => `${round1(v)} L`, goodDirection: 1,
      }),
      build({
        key: 'calories', label: 'Calories', icon: 'flame-outline', tone: 'blush', unit: 'a day',
        before: kcalBefore, after: kcalAfter, format: thousands, changeText: (v) => `${thousands(v)} kcal`, goodDirection: 0,
      }),
      build({
        key: 'meals', label: 'Meals done', icon: 'restaurant-outline', tone: 'sand', unit: '%',
        before: mealsBefore, after: mealsAfter, format: (v) => String(Math.round(v)),
        changeText: (v) => `${Math.round(v)}%`, goodDirection: 1,
      }),
    ],
  };
}

module.exports = { periods, periodLabel, weekComparison };
