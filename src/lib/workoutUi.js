// Display helpers for the workouts screen (FR-048 UI). Pure: no I/O.
const { isoDateLocal, parseIsoDateLocal } = require('./workoutTracking');

const WEEK_LETTERS = ['M', 'T', 'W', 'T', 'F', 'S', 'S'];

function addDays(iso, days) {
  const date = parseIsoDateLocal(iso);
  if (!date) return iso;
  const next = new Date(date.getFullYear(), date.getMonth(), date.getDate() + days, 12, 0, 0, 0);
  return isoDateLocal(next);
}

// Monday to Sunday of the week holding today; a day is done when it has at least one workout.
function weekDots(todayIso, workouts = []) {
  const today = parseIsoDateLocal(todayIso) ?? new Date();
  const mondayOffset = (today.getDay() + 6) % 7;
  const monday = addDays(isoDateLocal(today), -mondayOffset);
  const dates = new Set(workouts.map((item) => item?.workoutDate).filter(Boolean));
  const days = WEEK_LETTERS.map((letter, index) => {
    const date = addDays(monday, index);
    return { date, letter, done: dates.has(date), isToday: date === isoDateLocal(today), future: index > mondayOffset };
  });
  const count = workouts.filter((item) => days.some((day) => day.date === item?.workoutDate)).length;
  return { days, count };
}

// "Today", "Yesterday", or "Mon 7 Dec".
function friendlyDate(iso, todayIso) {
  if (iso === todayIso) return 'Today';
  if (iso === addDays(todayIso, -1)) return 'Yesterday';
  const date = parseIsoDateLocal(iso);
  if (!date) return String(iso || '');
  const day = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'][date.getDay()];
  const month = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][date.getMonth()];
  return `${day} ${date.getDate()} ${month}`;
}

module.exports = { addDays, weekDots, friendlyDate };
