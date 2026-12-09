// One-line summaries for Profile's fold-out rows (2026-12-08 compact Profile).
// Pure helpers: they take already-resolved labels, so they can be unit tested.

function joinParts(parts, empty) {
  const text = parts.map((part) => String(part ?? '').trim()).filter(Boolean).join(' · ');
  return text || empty;
}

// "maria moussallem" -> "Maria Moussallem" for display; the saved name is unchanged.
function displayName(name) {
  return String(name ?? '')
    .trim()
    .split(/\s+/)
    .filter(Boolean)
    .map((word) => word.charAt(0).toLocaleUpperCase() + word.slice(1))
    .join(' ');
}

function summarizeActivity({ activity, workout, goal } = {}) {
  return joinParts([activity, workout, goal], 'Not set yet');
}

function summarizeFood({ allergies = [], preferences = [], cuisines = [], dislikes = [] } = {}) {
  const parts = [...preferences, ...cuisines];
  if (allergies.length) parts.unshift(`${allergies.length} allerg${allergies.length === 1 ? 'y' : 'ies'}`);
  if (dislikes.length) parts.push(`${dislikes.length} dislike${dislikes.length === 1 ? '' : 's'}`);
  return joinParts(parts.slice(0, 4), 'No preferences yet');
}

function summarizePlanning({ mealsPerDay, budget, timeZone } = {}) {
  return joinParts(
    [mealsPerDay ? `${mealsPerDay} meal${Number(mealsPerDay) === 1 ? '' : 's'} a day` : null, budget, timeZone],
    'Not set yet',
  );
}

function summarizeHealth(conditions = []) {
  if (!conditions.length) return 'No medical conditions';
  const waiting = conditions.filter((item) => item.reviewStatus !== 'Reviewed').length;
  const count = `${conditions.length} condition${conditions.length === 1 ? '' : 's'}`;
  return waiting ? `${count} · ${waiting} awaiting review` : `${count} · reviewed`;
}

function summarizeSignIn(identities = []) {
  const providers = identities.map((item) => item.provider).filter(Boolean);
  const google = providers.some((provider) => String(provider).toLowerCase() === 'google');
  return google ? 'Email · Google linked' : 'Email · Google not linked';
}

function summarizeTracking(tracking) {
  if (!tracking) return 'Synced with your login';
  return `${tracking.foodLogCount ?? 0} meals · ${tracking.waterLogCount ?? 0} water · ${tracking.activityLogCount ?? 0} activity`;
}

module.exports = {
  displayName,
  summarizeActivity,
  summarizeFood,
  summarizePlanning,
  summarizeHealth,
  summarizeSignIn,
  summarizeTracking,
};
