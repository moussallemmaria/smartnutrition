/**
 * FR-062 pure shaping helpers for dietitian availability management UI.
 */

function asArray(value) {
  return Array.isArray(value) ? value : [];
}

function textOrNull(value) {
  if (value == null) return null;
  const text = String(value).trim();
  return text ? text : null;
}

function formatWhen(value) {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  try {
    return date.toLocaleString(undefined, {
      weekday: 'short',
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  } catch {
    return date.toISOString();
  }
}

function modeLabel(mode) {
  const value = textOrNull(mode);
  if (!value) return 'Online';
  if (value === 'InPerson') return 'In person';
  if (value === 'Either') return 'Online or in person';
  return value;
}

function pickAvailabilitySlot(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const availabilityId = raw.availabilityId ?? raw.AvailabilityId;
  const startsAt = raw.startsAt ?? raw.StartsAt;
  const endsAt = raw.endsAt ?? raw.EndsAt;
  if (!availabilityId || !startsAt || !endsAt) return null;
  const mode = textOrNull(raw.mode ?? raw.Mode) || 'Online';
  const status = textOrNull(raw.status ?? raw.Status) || 'Open';
  const hasBlocking =
    raw.hasBlockingAppointment === true || raw.HasBlockingAppointment === true;
  const canEdit = raw.canEdit === true || raw.CanEdit === true;
  const canRemove = raw.canRemove === true || raw.CanRemove === true;
  return {
    availabilityId: String(availabilityId),
    startsAt,
    endsAt,
    startsAtLabel: formatWhen(startsAt),
    endsAtLabel: formatWhen(endsAt),
    mode,
    modeLabel: modeLabel(mode),
    status,
    hasBlockingAppointment: hasBlocking,
    availabilityStateLabel: hasBlocking
      ? 'Unavailable — overlapping pending or booked appointment'
      : status === 'Open'
        ? 'Open'
        : status,
    canEdit,
    canRemove,
    clinicName: textOrNull(raw.clinicName ?? raw.ClinicName),
    clinicAddress: textOrNull(raw.clinicAddress ?? raw.ClinicAddress),
    windowLabel: `${formatWhen(startsAt) || startsAt} → ${formatWhen(endsAt) || endsAt}`,
  };
}

function pickAvailabilityList(body) {
  const items = asArray(body?.items ?? body?.Items)
    .map(pickAvailabilitySlot)
    .filter(Boolean);
  return { items };
}

function describeAvailabilityListState({ loading, forbidden, error, items }) {
  if (loading) {
    return { kind: 'loading', title: 'Loading availability…', items: [] };
  }
  if (forbidden) {
    return {
      kind: 'forbidden',
      title: forbidden.title || 'Availability management is for dietitian accounts.',
      items: [],
    };
  }
  if (error) {
    return {
      kind: 'error',
      title: error.title || 'Availability could not be loaded.',
      items: [],
    };
  }
  const list = asArray(items);
  if (list.length === 0) {
    return {
      kind: 'empty',
      title: 'No open availability yet.',
      hint: 'Add an open window so clients can see when you are free.',
      items: [],
    };
  }
  return { kind: 'ready', title: null, items: list };
}

function availabilityModes() {
  return [
    { value: 'Online', label: 'Online' },
    { value: 'InPerson', label: 'In person' },
    { value: 'Either', label: 'Online or in person' },
  ];
}

function validateAvailabilityForm({ startsAt, endsAt, mode }) {
  const errors = {};
  if (!startsAt) errors.startsAt = 'Start time is required.';
  if (!endsAt) errors.endsAt = 'End time is required.';
  const start = startsAt ? new Date(startsAt) : null;
  const end = endsAt ? new Date(endsAt) : null;
  if (start && Number.isNaN(start.getTime())) errors.startsAt = 'Start time is not valid.';
  if (end && Number.isNaN(end.getTime())) errors.endsAt = 'End time is not valid.';
  if (start && end && !errors.startsAt && !errors.endsAt && start >= end) {
    errors.endsAt = 'End time must be after start time.';
  }
  const normalized = textOrNull(mode);
  if (!normalized || !['Online', 'InPerson', 'Either'].includes(normalized)) {
    errors.mode = 'Choose Online, In person, or Either.';
  }
  return errors;
}

/*
 * Date/time selection (pickers). The selection is kept as local wall-clock parts
 * { year, month (1-12), day, hour (0-23), minute } in the DEVICE's time zone, and is converted to an
 * absolute instant exactly once, by the local Date constructor, in localPartsToIso(). Free-text
 * parsing (new Date('2026-12-12T9:51')) is engine-dependent and is no longer used.
 */

const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const DEFAULT_DURATION_MINUTES = 60;

function pad2(n) {
  return String(n).padStart(2, '0');
}

function isInt(value, min, max) {
  return Number.isInteger(value) && value >= min && value <= max;
}

function isValidParts(parts) {
  return Boolean(
    parts &&
      isInt(parts.year, 1970, 9999) &&
      isInt(parts.month, 1, 12) &&
      isInt(parts.day, 1, 31) &&
      isInt(parts.hour, 0, 23) &&
      isInt(parts.minute, 0, 59),
  );
}

/** Local wall-clock parts of a Date (device time zone). */
function partsFromDate(date) {
  if (!(date instanceof Date) || Number.isNaN(date.getTime())) return null;
  return {
    year: date.getFullYear(),
    month: date.getMonth() + 1,
    day: date.getDate(),
    hour: date.getHours(),
    minute: date.getMinutes(),
  };
}

/** Stored absolute instant (ISO with offset or Z) → local parts for editing. */
function partsFromInstant(value) {
  if (!value) return null;
  return partsFromDate(new Date(value));
}

/**
 * Local parts → Date, or null when the wall-clock time does not exist on this device
 * (an invalid day such as Feb 30, or a time skipped by a daylight-saving change).
 */
function partsToDate(parts) {
  if (!isValidParts(parts)) return null;
  const date = new Date(parts.year, parts.month - 1, parts.day, parts.hour, parts.minute, 0, 0);
  const back = partsFromDate(date);
  if (
    !back ||
    back.year !== parts.year ||
    back.month !== parts.month ||
    back.day !== parts.day ||
    back.hour !== parts.hour ||
    back.minute !== parts.minute
  ) {
    return null;
  }
  return date;
}

/** The single local → absolute conversion. Returns an ISO-8601 UTC string or null. */
function localPartsToIso(parts) {
  const date = partsToDate(parts);
  return date ? date.toISOString() : null;
}

/** Picker returned a Date: keep its calendar day, keep the selected time. */
function withDate(parts, picked) {
  const day = partsFromDate(picked);
  if (!day) return parts;
  return { ...parts, year: day.year, month: day.month, day: day.day };
}

/** Picker returned a Date: keep its hour and minute, keep the selected day. */
function withTime(parts, picked) {
  const time = partsFromDate(picked);
  if (!time) return parts;
  return { ...parts, hour: time.hour, minute: time.minute };
}

/** Value for the native picker: the selected wall-clock time on this device. */
function pickerValue(parts, fallback = new Date()) {
  if (!isValidParts(parts)) return fallback;
  return new Date(parts.year, parts.month - 1, parts.day, parts.hour, parts.minute, 0, 0);
}

function to12Hour(hour24) {
  const hour = ((Number(hour24) % 24) + 24) % 24;
  return { hour: hour % 12 === 0 ? 12 : hour % 12, meridiem: hour < 12 ? 'AM' : 'PM' };
}

function from12Hour(hour12, meridiem) {
  const hour = Number(hour12);
  if (!isInt(hour, 1, 12)) return null;
  const upper = String(meridiem || '').toUpperCase();
  if (upper !== 'AM' && upper !== 'PM') return null;
  if (upper === 'AM') return hour === 12 ? 0 : hour;
  return hour === 12 ? 12 : hour + 12;
}

/** "Sat, Dec 12, 2026" — independent of the phone's locale settings. */
function formatDateLabel(parts) {
  if (!isValidParts(parts)) return 'Choose a date';
  const weekday = WEEKDAYS[new Date(parts.year, parts.month - 1, parts.day).getDay()];
  return `${weekday}, ${MONTHS[parts.month - 1]} ${parts.day}, ${parts.year}`;
}

/** "9:30 PM" */
function formatTimeLabel(parts) {
  if (!isValidParts(parts)) return 'Choose a time';
  const { hour, meridiem } = to12Hour(parts.hour);
  return `${hour}:${pad2(parts.minute)} ${meridiem}`;
}

function formatDuration(minutes) {
  if (!Number.isFinite(minutes) || minutes <= 0) return null;
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  if (hours === 0) return `${rest} min`;
  return rest === 0 ? `${hours} h` : `${hours} h ${rest} min`;
}

/** First half-hour boundary at least 15 minutes from now, lasting one hour. */
function defaultAvailabilityWindow(now = new Date()) {
  const start = new Date(now.getTime() + 15 * 60 * 1000);
  start.setSeconds(0, 0);
  const minutes = start.getMinutes();
  if (minutes !== 0 && minutes !== 30) {
    start.setMinutes(minutes < 30 ? 30 : 60);
  }
  const end = new Date(start.getTime() + DEFAULT_DURATION_MINUTES * 60 * 1000);
  return { start: partsFromDate(start), end: partsFromDate(end) };
}

/**
 * When the start moves, move the end with it so the window keeps its length
 * (one hour when the previous window was not valid). Crossing midnight is handled by Date.
 */
function shiftEndWithStart(previousStart, nextStart, end) {
  const before = partsToDate(previousStart);
  const after = partsToDate(nextStart);
  const oldEnd = partsToDate(end);
  if (!after) return end;
  const duration =
    before && oldEnd && oldEnd > before ? oldEnd.getTime() - before.getTime() : DEFAULT_DURATION_MINUTES * 60 * 1000;
  return partsFromDate(new Date(after.getTime() + duration));
}

/** Local midnight of today, the earliest day the date picker offers. */
function startOfLocalDay(date = new Date()) {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate(), 0, 0, 0, 0);
}

/**
 * Picker form validation. Same rules as the API (DietitianAvailabilityService.ValidateWindow):
 * start and end required, end after start, start not in the past, valid mode.
 */
function validateAvailabilityWindow({ start, end, mode, now = new Date() }) {
  const errors = {};
  const startDate = partsToDate(start);
  const endDate = partsToDate(end);
  if (!isValidParts(start)) errors.startsAt = 'Choose a start date and time.';
  else if (!startDate) errors.startsAt = 'That start time does not exist on this date (clock change). Choose another time.';
  if (!isValidParts(end)) errors.endsAt = 'Choose an end date and time.';
  else if (!endDate) errors.endsAt = 'That end time does not exist on this date (clock change). Choose another time.';

  if (startDate && startDate.getTime() <= now.getTime()) {
    errors.startsAt = `${formatDateLabel(start)} at ${formatTimeLabel(start)} has already passed. Choose a later time.`;
  }
  if (startDate && endDate && endDate.getTime() <= startDate.getTime()) {
    errors.endsAt = 'The end must be after the start.';
  }
  const normalized = textOrNull(mode);
  if (!normalized || !['Online', 'InPerson', 'Either'].includes(normalized)) {
    errors.mode = 'Choose Online, In person, or Either.';
  }
  return errors;
}

/** Request body for POST/PUT /api/account/availability (contract unchanged: absolute instants). */
function buildAvailabilityPayload({ start, end, mode }) {
  return { startsAt: localPartsToIso(start), endsAt: localPartsToIso(end), mode };
}

/** Summary line under the pickers, e.g. "1 h · ends the next day". */
function describeAvailabilityWindow(start, end) {
  const startDate = partsToDate(start);
  const endDate = partsToDate(end);
  if (!startDate || !endDate || endDate <= startDate) return null;
  const duration = formatDuration(Math.round((endDate - startDate) / 60000));
  const sameDay = start.year === end.year && start.month === end.month && start.day === end.day;
  return sameDay ? duration : `${duration} · ends ${formatDateLabel(end)}`;
}

/** The device's IANA time zone when the engine exposes it (Hermes with Intl does). */
function deviceTimeZone() {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
  } catch {
    return null;
  }
}

module.exports = {
  pickAvailabilitySlot,
  pickAvailabilityList,
  describeAvailabilityListState,
  availabilityModes,
  validateAvailabilityForm,
  modeLabel,
  formatWhen,
  partsFromDate,
  partsFromInstant,
  partsToDate,
  localPartsToIso,
  withDate,
  withTime,
  pickerValue,
  to12Hour,
  from12Hour,
  formatDateLabel,
  formatTimeLabel,
  formatDuration,
  defaultAvailabilityWindow,
  shiftEndWithStart,
  startOfLocalDay,
  validateAvailabilityWindow,
  buildAvailabilityPayload,
  describeAvailabilityWindow,
  deviceTimeZone,
};
