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

function toIsoLocalInput(value) {
  if (!value) return '';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  const pad = (n) => String(n).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

function fromLocalInputToIso(value) {
  if (!value || !String(value).trim()) return null;
  const date = new Date(String(value).trim());
  if (Number.isNaN(date.getTime())) return null;
  return date.toISOString();
}

module.exports = {
  pickAvailabilitySlot,
  pickAvailabilityList,
  describeAvailabilityListState,
  availabilityModes,
  validateAvailabilityForm,
  modeLabel,
  formatWhen,
  toIsoLocalInput,
  fromLocalInputToIso,
};
