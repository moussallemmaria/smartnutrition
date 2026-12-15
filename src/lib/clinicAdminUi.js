// FR-071 Clinic Management: pure helpers for the clinic administrator screens (CommonJS, unit tested).
// Every value shown comes from the server; nothing here invents a count, a statistic or an amount.

const CLINIC_NAME_MIN = 2;
const CLINIC_NAME_MAX = 160;
const CLINIC_ADDRESS_MAX = 300;

const CLINIC_ADMIN_MESSAGES = Object.freeze({
  loadFailed: 'Your clinic could not be loaded. Check your connection and try again.',
  forbidden: 'Clinic management is available to clinic administrators.',
  notFound: 'This clinic was not found, or it is not managed by your account.',
  noClinicTitle: 'No clinic is linked to your account',
  noClinicBody:
    'Your account is a clinic administrator account, but no clinic lists you as its manager yet. Ask the SmartNutrition team to link your clinic. You can still open Payments and Profile.',
  saved: 'Clinic information saved.',
  saveFailed: 'The clinic information could not be saved.',
  clientsFailed: 'The clinic clients could not be loaded.',
  dietitiansFailed: 'The clinic dietitians could not be loaded.',
  candidatesFailed: 'Dietitians could not be searched. Try again.',
  addFailed: 'The dietitian could not be added.',
  removeFailed: 'The dietitian could not be removed.',
  noDietitians: 'No dietitians are part of this clinic yet. Use Add a dietitian to add one.',
  noCandidates: 'No verified dietitian without a clinic matches. Only verified dietitians who are not part of a clinic can be added.',
  searchLength: 'Search with 2 to 80 characters.',
  noClients: 'No clients yet. Clients appear here after they book an appointment with this clinic, or are assigned to one of its dietitians.',
  // FR-073
  appointmentsFailed: 'The clinic appointments could not be loaded.',
  noUpcomingAppointments: 'No upcoming appointments for this clinic.',
  noPastAppointments: 'No past appointments for this clinic.',
  unresolvedNotice: 'Appointments booked before clinic records began are not shown here.',
  availabilityFailed: 'Clinic availability could not be loaded.',
  availabilitySaveFailed: 'The availability could not be saved.',
  availabilityRemoveFailed: 'The availability could not be removed.',
  noAvailabilityDietitians: 'No dietitians are part of this clinic yet. Add a dietitian first.',
  noAvailability: 'No upcoming availability. Use Add availability to open a time.',
});

// Dashboard entry points. `available` is true only where the feature exists in this app; the others show
// which requirement will deliver them and never open a placeholder screen.
const CLINIC_SECTIONS = Object.freeze([
  { key: 'information', title: 'Clinic information', fr: 'FR-071', available: true, route: '/clinic/edit', iconName: 'business-outline', tone: 'sage', body: 'View and edit the clinic name and address.' },
  { key: 'clients', title: 'Clients', fr: 'FR-071', available: true, route: '/clinic/clients', iconName: 'people-outline', tone: 'mist', body: 'People with appointments booked with this clinic, or an active assignment with its dietitians.' },
  { key: 'payments', title: 'Payments', fr: 'FR-070', available: true, route: '/payments', iconName: 'receipt-outline', tone: 'lavender', body: 'Deposit payments and receipts for appointments booked with this clinic.' },
  { key: 'dietitians', title: 'Dietitians', fr: 'FR-072', available: true, route: '/clinic/dietitians', iconName: 'medkit-outline', tone: 'sand', body: 'View, add and remove the clinic’s dietitians.' },
  { key: 'appointments', title: 'Appointments & availability', fr: 'FR-073', available: true, route: '/clinic/appointments', iconName: 'calendar-outline', tone: 'white', body: 'View clinic appointments and manage your dietitians’ availability.' },
  { key: 'statistics', title: 'Statistics, reports & finances', fr: 'FR-074', available: false, iconName: 'stats-chart-outline', tone: 'white', body: 'Clinic statistics, reports and financial information.' },
  { key: 'fee', title: 'Platform fee', fr: 'FR-075', available: false, iconName: 'card-outline', tone: 'white', body: 'The clinic’s monthly platform fee.' },
]);

function plannedLabel(section) {
  return section && !section.available ? `Not available yet · planned under ${section.fr}` : null;
}

const isGuid = (value) => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value);
const text = (value) => (typeof value === 'string' && value.trim() ? value.trim() : null);
const count = (value) => (Number.isInteger(value) && value >= 0 ? value : null);

function pickClinicInfo(raw) {
  if (!raw || !isGuid(raw.clinicId) || !text(raw.name)) return null;
  return { clinicId: raw.clinicId, name: text(raw.name), address: text(raw.address) };
}

function pickManagedClinics(raw) {
  if (!raw || !Array.isArray(raw.clinics)) return null;
  return raw.clinics.map(pickClinicInfo).filter(Boolean);
}

function pickClinicDashboard(raw) {
  const clinic = pickClinicInfo(raw?.clinic);
  const overview = raw?.overview;
  if (!clinic || !overview) return null;
  const dietitians = count(overview.dietitianCount);
  const verified = count(overview.verifiedDietitianCount);
  const upcoming = count(overview.upcomingBookedAppointmentCount);
  if (dietitians === null || verified === null || upcoming === null) return null;
  return {
    clinic,
    overview: { dietitianCount: dietitians, verifiedDietitianCount: verified, upcomingBookedAppointmentCount: upcoming, asOf: text(overview.asOf) },
  };
}

function pickClinicClients(raw) {
  if (!raw || !isGuid(raw.clinicId) || !Array.isArray(raw.items)) return null;
  const items = raw.items
    .map((item) => {
      if (!item || !isGuid(item.clientId) || !text(item.name)) return null;
      return {
        clientId: item.clientId,
        name: text(item.name),
        dietitianNames: Array.isArray(item.dietitianNames) ? item.dietitianNames.map(text).filter(Boolean) : [],
        appointmentCount: count(item.appointmentCount) ?? 0,
        upcomingBookedAppointmentCount: count(item.upcomingBookedAppointmentCount) ?? 0,
        nextAppointmentAt: text(item.nextAppointmentAt),
        lastAppointmentAt: text(item.lastAppointmentAt),
        // FR-073: a current relationship (active assignment with a dietitian in the clinic now), not history.
        hasCurrentAssignment: item.hasCurrentAssignment === true,
        assignedDietitianNames: Array.isArray(item.assignedDietitianNames) ? item.assignedDietitianNames.map(text).filter(Boolean) : [],
      };
    })
    .filter(Boolean);
  return { clinicId: raw.clinicId, items, truncated: raw.truncated === true };
}

const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;

// Overview tiles: only the counts the server computed, each with a plain description.
function overviewRows(overview) {
  if (!overview) return [];
  return [
    {
      key: 'dietitians',
      label: 'Dietitians',
      value: String(overview.dietitianCount),
      detail: overview.dietitianCount === 0 ? 'No dietitians linked yet' : `${overview.verifiedDietitianCount} verified`,
    },
    {
      key: 'upcoming',
      label: 'Upcoming appointments',
      value: String(overview.upcomingBookedAppointmentCount),
      detail: 'Booked, from now on',
    },
  ];
}

function formatDateTime(value) {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  return date.toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}

function clientRow(client) {
  const parts = [plural(client.appointmentCount, 'appointment', 'appointments')];
  if (client.upcomingBookedAppointmentCount > 0) parts.push(`${client.upcomingBookedAppointmentCount} upcoming`);
  const next = formatDateTime(client.nextAppointmentAt);
  const last = formatDateTime(client.lastAppointmentAt);
  const assigned = client.hasCurrentAssignment && client.assignedDietitianNames?.length
    ? `Current client of ${client.assignedDietitianNames.join(', ')}`
    : null;
  return {
    key: client.clientId,
    title: client.name,
    summary: parts.join(' · '),
    dietitians: client.dietitianNames.length ? `With ${client.dietitianNames.join(', ')}` : null,
    relationship: assigned,
    when: next ? `Next: ${next}` : last ? `Last: ${last}` : client.appointmentCount === 0 ? 'No clinic appointments yet' : 'No appointments yet',
  };
}

// The clinic shown on the dashboard: the remembered one if it is still managed, else the first.
function chooseClinic(clinics, preferredId) {
  if (!Array.isArray(clinics) || clinics.length === 0) return null;
  return clinics.find((clinic) => clinic.clinicId === preferredId) ?? clinics[0];
}

function describeHubState({ loading, error, clinics }) {
  if (loading) return { kind: 'loading' };
  if (error) return { kind: 'error', message: error };
  if (!Array.isArray(clinics)) return { kind: 'error', message: { title: CLINIC_ADMIN_MESSAGES.loadFailed } };
  if (clinics.length === 0) return { kind: 'noClinic', title: CLINIC_ADMIN_MESSAGES.noClinicTitle, body: CLINIC_ADMIN_MESSAGES.noClinicBody };
  return { kind: 'ready' };
}

function hasControlCharacters(value) {
  return /[\u0000-\u001f\u007f-\u009f]/.test(value);
}

// Mirrors ClinicManagementService.Validate (the server checks again).
function validateClinicForm({ name, address } = {}) {
  const errors = {};
  const trimmedName = typeof name === 'string' ? name.trim() : '';
  const trimmedAddress = typeof address === 'string' ? address.trim() : '';
  if (!trimmedName) errors.name = 'Enter the clinic name.';
  else if (trimmedName.length < CLINIC_NAME_MIN || trimmedName.length > CLINIC_NAME_MAX) errors.name = 'The clinic name must be 2 to 160 characters.';
  else if (hasControlCharacters(trimmedName)) errors.name = 'Remove line breaks and special control characters.';
  if (trimmedAddress.length > CLINIC_ADDRESS_MAX) errors.address = 'The address can be at most 300 characters.';
  else if (trimmedAddress && hasControlCharacters(trimmedAddress)) errors.address = 'Remove line breaks and special control characters.';
  return { ok: Object.keys(errors).length === 0, errors, payload: { name: trimmedName, address: trimmedAddress || null } };
}

function formChanged(clinic, form) {
  if (!clinic) return false;
  const name = typeof form?.name === 'string' ? form.name.trim() : '';
  const address = typeof form?.address === 'string' ? form.address.trim() : '';
  return name !== clinic.name || (address || null) !== (clinic.address || null);
}

// ---- FR-072 Dietitian Management Within Clinic ----

function pickStrings(value) {
  return Array.isArray(value) ? value.map(text).filter(Boolean) : [];
}

function pickDietitian(item) {
  if (!item || !isGuid(item.dietitianId) || !text(item.name)) return null;
  return {
    dietitianId: item.dietitianId,
    name: text(item.name),
    specialization: text(item.specialization),
    verificationStatus: text(item.verificationStatus),
    languages: pickStrings(item.languages),
    offersOnline: item.offersOnline === true,
    offersInPerson: item.offersInPerson === true,
    upcomingAppointmentCount: count(item.upcomingAppointmentCount) ?? 0,
  };
}

function pickDietitianRoster(raw) {
  if (!raw || !isGuid(raw.clinicId) || !Array.isArray(raw.items)) return null;
  return { clinicId: raw.clinicId, items: raw.items.map(pickDietitian).filter(Boolean) };
}

function pickDietitianCandidates(raw) {
  if (!raw || !isGuid(raw.clinicId) || !Array.isArray(raw.items)) return null;
  return { clinicId: raw.clinicId, items: raw.items.map(pickDietitian).filter(Boolean), hasMore: raw.hasMore === true };
}

function pickDietitianChange(raw) {
  const roster = pickDietitianRoster(raw);
  if (!roster || !isGuid(raw.dietitianId)) return null;
  return { ...roster, dietitianId: raw.dietitianId, message: text(raw.message) };
}

function visitModes(item) {
  const modes = [item.offersOnline ? 'Online' : null, item.offersInPerson ? 'In person' : null].filter(Boolean);
  return modes.length ? modes.join(' & ') : null;
}

function dietitianRow(item) {
  return {
    key: item.dietitianId,
    title: item.name,
    details: [item.specialization, visitModes(item), item.languages.length ? item.languages.join(', ') : null].filter(Boolean).join(' · ') || null,
    status: !item.verificationStatus ? null : item.verificationStatus === 'Verified' ? 'Verified' : `Verification: ${item.verificationStatus}`,
    upcoming:
      item.upcomingAppointmentCount > 0
        ? plural(item.upcomingAppointmentCount, 'upcoming appointment', 'upcoming appointments')
        : 'No upcoming appointments',
  };
}

// The text of the remove confirmation. With upcoming appointments the server refuses, so the app says so first.
function describeRemoval(item) {
  if (!item) return null;
  if (item.upcomingAppointmentCount > 0) {
    return {
      blocked: true,
      title: `${item.name} has ${plural(item.upcomingAppointmentCount, 'upcoming appointment', 'upcoming appointments')}`,
      body: 'Those appointments stay booked and are not moved or cancelled, so this dietitian can be removed only after they have taken place or been cancelled.',
    };
  }
  return {
    blocked: false,
    title: `Remove ${item.name} from your clinic?`,
    body: 'Their account and history are kept. Appointments booked with your clinic stay in its appointments, clients and payments, marked as a former dietitian. You can add them again later.',
  };
}

function validateDietitianSearch(value) {
  const trimmed = typeof value === 'string' ? value.trim() : '';
  if (!trimmed) return { ok: true, query: '' };
  if (trimmed.length < 2 || trimmed.length > 80) return { ok: false, error: CLINIC_ADMIN_MESSAGES.searchLength };
  return { ok: true, query: trimmed };
}

// ---- FR-073 Clinic Appointments and Availability ----

const APPOINTMENT_STATUS_LABELS = Object.freeze({
  PendingDeposit: 'Awaiting deposit',
  Booked: 'Booked',
  Cancelled: 'Cancelled',
  Completed: 'Completed',
  Rescheduled: 'Rescheduled',
});
const MODE_LABELS = Object.freeze({ Online: 'Online', InPerson: 'In person', Either: 'Online or in person' });
const APPOINTMENT_SCOPES = Object.freeze(['upcoming', 'past']);

const isInstant = (value) => typeof value === 'string' && !Number.isNaN(new Date(value).getTime());

function pickClinicAppointment(item) {
  if (!item || !isGuid(item.appointmentId) || !isGuid(item.dietitianId) || !isInstant(item.startsAt) || !isInstant(item.endsAt)) return null;
  return {
    appointmentId: item.appointmentId,
    startsAt: item.startsAt,
    endsAt: item.endsAt,
    mode: text(item.mode) ?? 'Online',
    status: text(item.status) ?? 'Booked',
    isPast: item.isPast === true,
    clientName: text(item.clientName) ?? 'Deleted account',
    dietitianId: item.dietitianId,
    dietitianName: text(item.dietitianName) ?? 'Dietitian',
    dietitianInClinic: item.dietitianInClinic !== false,
  };
}

function pickClinicAppointments(raw) {
  if (!raw || !isGuid(raw.clinicId) || !Array.isArray(raw.items) || !APPOINTMENT_SCOPES.includes(raw.scope)) return null;
  const dietitians = Array.isArray(raw.dietitians)
    ? raw.dietitians
        .filter((item) => item && isGuid(item.dietitianId) && text(item.name))
        .map((item) => ({ dietitianId: item.dietitianId, name: text(item.name), inClinic: item.inClinic !== false }))
    : [];
  return {
    clinicId: raw.clinicId,
    scope: raw.scope,
    items: raw.items.map(pickClinicAppointment).filter(Boolean),
    nextCursor: typeof raw.nextCursor === 'string' && /^\d+$/.test(raw.nextCursor) ? raw.nextCursor : null,
    dietitians,
  };
}

// Appends a further page; an appointment already shown is not repeated.
function mergeAppointmentPages(previous, next) {
  if (!previous) return next;
  if (!next) return previous;
  const seen = new Set(previous.items.map((item) => item.appointmentId));
  return { ...next, items: [...previous.items, ...next.items.filter((item) => !seen.has(item.appointmentId))] };
}

function formatTime(value) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  return date.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
}

function formatRange(startsAt, endsAt) {
  const start = formatDateTime(startsAt);
  const end = formatTime(endsAt);
  return start && end ? `${start} – ${end}` : start;
}

// Read-only row: time, client, dietitian, mode and status. No contact, price, deposit or payment data.
function appointmentRow(item) {
  return {
    key: item.appointmentId,
    title: formatRange(item.startsAt, item.endsAt),
    client: item.clientName,
    dietitian: item.dietitianInClinic ? `With ${item.dietitianName}` : `With ${item.dietitianName} (former dietitian)`,
    former: !item.dietitianInClinic,
    mode: MODE_LABELS[item.mode] ?? item.mode,
    status: APPOINTMENT_STATUS_LABELS[item.status] ?? item.status,
  };
}

function dietitianFilterOptions(dietitians) {
  const options = [{ key: 'all', dietitianId: null, label: 'All dietitians' }];
  for (const item of dietitians ?? []) {
    options.push({ key: item.dietitianId, dietitianId: item.dietitianId, label: item.inClinic ? item.name : `${item.name} (former)` });
  }
  return options;
}

function emptyAppointmentsMessage(scope) {
  return scope === 'past' ? CLINIC_ADMIN_MESSAGES.noPastAppointments : CLINIC_ADMIN_MESSAGES.noUpcomingAppointments;
}

function pickAvailabilityWindow(item) {
  if (!item || !isGuid(item.availabilityId) || !isGuid(item.dietitianId) || !isInstant(item.startsAt) || !isInstant(item.endsAt)) return null;
  return {
    availabilityId: item.availabilityId,
    dietitianId: item.dietitianId,
    dietitianName: text(item.dietitianName) ?? 'Dietitian',
    startsAt: item.startsAt,
    endsAt: item.endsAt,
    mode: text(item.mode) ?? 'Online',
    status: text(item.status) ?? 'Open',
    hasBlockingAppointment: item.hasBlockingAppointment === true,
    canEdit: item.canEdit === true,
    canRemove: item.canRemove === true,
  };
}

function pickClinicAvailability(raw) {
  if (!raw || !isGuid(raw.clinicId) || !Array.isArray(raw.items) || !Array.isArray(raw.dietitians)) return null;
  return {
    clinicId: raw.clinicId,
    dietitians: raw.dietitians
      .filter((item) => item && isGuid(item.dietitianId) && text(item.name))
      .map((item) => ({ dietitianId: item.dietitianId, name: text(item.name), offersOnline: item.offersOnline === true, offersInPerson: item.offersInPerson === true })),
    items: raw.items.map(pickAvailabilityWindow).filter(Boolean),
    truncated: raw.truncated === true,
  };
}

function pickAvailabilityChange(raw) {
  const window = pickAvailabilityWindow(raw?.window);
  return window ? { window, message: text(raw.message) } : null;
}

function availabilityRow(item) {
  return {
    key: item.availabilityId,
    title: formatRange(item.startsAt, item.endsAt),
    dietitian: item.dietitianName,
    mode: MODE_LABELS[item.mode] ?? item.mode,
    status: item.status === 'Open' ? 'Open' : 'Removed',
    note: item.hasBlockingAppointment ? 'Has a pending or booked appointment, so it cannot be changed or removed.' : null,
    canEdit: item.canEdit,
    canRemove: item.canRemove,
  };
}

// The window exactly as the server last returned it. The server refuses an edit or removal (409) when the stored
// window differs, so two people cannot silently overwrite each other's change.
function expectedFromWindow(item) {
  return { startsAt: item.startsAt, endsAt: item.endsAt, mode: item.mode, status: item.status };
}

// Which visit types a dietitian can open windows for (the server checks again with the FR-062 messages).
function modesForDietitian(dietitian) {
  if (!dietitian) return [];
  const modes = [];
  if (dietitian.offersOnline) modes.push({ value: 'Online', label: 'Online' });
  if (dietitian.offersInPerson) modes.push({ value: 'InPerson', label: 'In person' });
  if (dietitian.offersOnline && dietitian.offersInPerson) modes.push({ value: 'Either', label: 'Either' });
  return modes;
}

// Which signed-in experience Home and Profile show. Regular Users succeed on sync; dietitians on the
// FR-061 clients API; clinic administrators on the FR-071 clinics API. Anything else keeps the error.
function accountKindFrom({ syncOk, dietitianOk, clinicAdminOk }) {
  if (syncOk) return 'user';
  if (dietitianOk) return 'dietitian';
  if (clinicAdminOk) return 'clinicAdmin';
  return 'unknown';
}

module.exports = {
  CLINIC_ADDRESS_MAX,
  CLINIC_ADMIN_MESSAGES,
  CLINIC_NAME_MAX,
  CLINIC_NAME_MIN,
  APPOINTMENT_STATUS_LABELS,
  CLINIC_SECTIONS,
  accountKindFrom,
  appointmentRow,
  availabilityRow,
  chooseClinic,
  clientRow,
  dietitianFilterOptions,
  emptyAppointmentsMessage,
  expectedFromWindow,
  mergeAppointmentPages,
  modesForDietitian,
  pickAvailabilityChange,
  pickClinicAppointments,
  pickClinicAvailability,
  describeHubState,
  describeRemoval,
  dietitianRow,
  formChanged,
  overviewRows,
  pickClinicClients,
  pickClinicDashboard,
  pickClinicInfo,
  pickDietitianCandidates,
  pickDietitianChange,
  pickDietitianRoster,
  pickManagedClinics,
  plannedLabel,
  validateClinicForm,
  validateDietitianSearch,
};
