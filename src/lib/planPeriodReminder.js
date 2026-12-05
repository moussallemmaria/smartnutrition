// FR-052 Period Completion. When the reminder fires: the morning after the plan's
// last day, in the device's local time. Pure; scheduling is in planPeriodReminderScheduler.js.

const REMINDER_HOUR = 9;
const IDENTIFIER = 'sn-plan-period-end';

// endDate is the plan's last day as "YYYY-MM-DD". Returns null when the date is invalid
// or the reminder moment has already passed.
function periodEndReminderDate(endDate, now = new Date(), hour = REMINDER_HOUR) {
  if (typeof endDate !== 'string') return null;
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(endDate.trim());
  if (!match) return null;
  const [, year, month, day] = match.map(Number);
  const fire = new Date(year, month - 1, day + 1, hour, 0, 0, 0);
  if (Number.isNaN(fire.getTime())) return null;
  return fire.getTime() > now.getTime() ? fire : null;
}

const REMINDER_CONTENT = Object.freeze({
  title: 'Your planning period is complete',
  body: 'Open SmartNutrition to answer a few questions and generate your next plan.',
});

module.exports = { IDENTIFIER, REMINDER_CONTENT, REMINDER_HOUR, periodEndReminderDate };
