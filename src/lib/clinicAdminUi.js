// FR-071 Clinic Management: pure helpers for the clinic administrator screens (CommonJS, unit tested).
// Every value shown comes from the server; nothing here invents a count, a statistic or an amount.

const { moneyLabel } = require('./appointmentBookingUi');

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
  // FR-074
  statisticsFailed: 'The clinic statistics could not be loaded.',
  statisticsEmpty: 'No appointments booked with this clinic start in this period.',
  statisticsScope:
    'Figures cover appointments booked with this clinic only. Appointments booked before clinic records began are not included.',
  statisticsMismatch: 'These statistics belong to a different clinic. Reload to see the selected clinic.',
  statisticsRangeInvalid: 'Enter a start and an end date as YYYY-MM-DD (2000–2100), with the end on or after the start.',
  statisticsNotCollected: 'This is the price of booked consultations, not money received.',
  statisticsUnexpectedCurrency: 'Not USD or LBP. Shown separately as recorded; never converted.',
});

// Dashboard entry points. `available` is true only where the feature exists in this app; the others show
// which requirement will deliver them and never open a placeholder screen.
const CLINIC_SECTIONS = Object.freeze([
  { key: 'information', title: 'Clinic information', fr: 'FR-071', available: true, route: '/clinic/edit', iconName: 'business-outline', tone: 'sage', body: 'View and edit the clinic name and address.' },
  { key: 'clients', title: 'Clients', fr: 'FR-071', available: true, route: '/clinic/clients', iconName: 'people-outline', tone: 'mist', body: 'People with appointments booked with this clinic, or an active assignment with its dietitians.' },
  { key: 'payments', title: 'Payments', fr: 'FR-070', available: true, route: '/payments', iconName: 'receipt-outline', tone: 'lavender', body: 'Deposit payments and receipts for appointments booked with this clinic, and platform fee payments.' },
  { key: 'dietitians', title: 'Dietitians', fr: 'FR-072', available: true, route: '/clinic/dietitians', iconName: 'medkit-outline', tone: 'sand', body: 'View, add and remove the clinic’s dietitians.' },
  { key: 'appointments', title: 'Appointments & availability', fr: 'FR-073', available: true, route: '/clinic/appointments', iconName: 'calendar-outline', tone: 'white', body: 'View clinic appointments and manage your dietitians’ availability.' },
  { key: 'statistics', title: 'Statistics & finances', fr: 'FR-074', available: true, route: '/clinic/statistics', iconName: 'stats-chart-outline', tone: 'mist', body: 'Appointment statistics and deposit totals for this clinic, by period.' },
  { key: 'fee', title: 'Platform fee', fr: 'FR-075', available: true, route: '/clinic/fees', iconName: 'card-outline', tone: 'sand', body: 'The clinic’s monthly platform fee: status, test payment and history.' },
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

// ---- FR-074 Clinic Statistics and Financial Information (BR-064 to BR-076) ----
// Every count and amount is the server's (ClinicStatisticsService). Nothing here adds, converts or recomputes a
// total; the helpers only check the payload's shape and turn it into rows with the approved wording.

const STATISTICS_PERIODS = Object.freeze(['month', 'range', 'all']);
const EXPECTED_CURRENCIES = Object.freeze(['USD', 'LBP']);
const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const STATUS_COUNT_KEYS = Object.freeze(['total', 'pendingDeposit', 'upcomingBooked', 'pastBooked', 'completed', 'cancelled', 'rescheduled', 'other']);

const isMonth = (value) => typeof value === 'string' && /^\d{4}-(0[1-9]|1[0-2])$/.test(value);
const isDay = (value) => typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value);
const decimal = (value) => (typeof value === 'number' && Number.isFinite(value) ? value : null);

// A calendar day as YYYY-MM-DD, checked for a real date between 2000 and 2100 (the server checks again).
function validDay(value) {
  const trimmed = typeof value === 'string' ? value.trim() : '';
  if (!isDay(trimmed)) return null;
  const [year, month, day] = trimmed.split('-').map(Number);
  if (year < 2000 || year > 2100) return null;
  const date = new Date(Date.UTC(year, month - 1, day));
  return date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day ? trimmed : null;
}

// Mirrors ClinicStatisticsService's range rules so a mistake is shown before the request.
function validateStatisticsRange({ from, to } = {}) {
  const start = validDay(from);
  const end = validDay(to);
  if (!start || !end || end < start) return { ok: false, error: CLINIC_ADMIN_MESSAGES.statisticsRangeInvalid };
  return { ok: true, from: start, to: end };
}

// The query string for GET …/statistics. A month of null asks the server for its current month (Asia/Beirut).
function statisticsQuery(selection) {
  const kind = STATISTICS_PERIODS.includes(selection?.kind) ? selection.kind : 'month';
  if (kind === 'all') return 'period=all';
  if (kind === 'range') return `period=range&from=${encodeURIComponent(selection.from)}&to=${encodeURIComponent(selection.to)}`;
  return isMonth(selection?.month) ? `period=month&month=${encodeURIComponent(selection.month)}` : 'period=month';
}

// Moves a yyyy-MM month by whole months (no time zone involved: the server named the current month).
function shiftMonth(month, delta) {
  if (!isMonth(month) || !Number.isInteger(delta)) return null;
  const [year, number] = month.split('-').map(Number);
  const index = year * 12 + (number - 1) + delta;
  const next = `${String(Math.floor(index / 12)).padStart(4, '0')}-${String((index % 12) + 1).padStart(2, '0')}`;
  return next >= '2000-01' && next <= '2100-12' ? next : null;
}

function monthTitle(month) {
  if (!isMonth(month)) return null;
  const [year, number] = month.split('-').map(Number);
  return `${MONTH_NAMES[number - 1]} ${year}`;
}

function dayTitle(day) {
  if (!isDay(day)) return null;
  const [year, month, date] = day.split('-').map(Number);
  return `${date} ${MONTH_NAMES[month - 1].slice(0, 3)} ${year}`;
}

function pickStatusCounts(raw) {
  if (!raw) return null;
  const counts = {};
  for (const key of STATUS_COUNT_KEYS) {
    counts[key] = count(raw[key]);
    if (counts[key] === null) return null;
  }
  return counts;
}

function pickMoney(raw) {
  const amount = decimal(raw?.amount);
  const n = count(raw?.count);
  return amount === null || n === null ? null : { amount, count: n };
}

function pickCurrencyTotals(raw) {
  if (!raw || typeof raw.currency !== 'string') return null;
  const consultation = pickMoney(raw.bookedConsultationValue);
  const received = pickMoney(raw.receivedDeposits);
  const refunded = pickMoney(raw.refundedDeposits);
  const returning = pickMoney(raw.beingReturned);
  const excluded = raw.notReceived;
  const reversed = count(excluded?.reversed);
  const failed = count(excluded?.failed);
  const pending = count(excluded?.pending);
  const other = count(excluded?.other);
  const tests = count(raw.testPaymentCount);
  if (!consultation || !received || !refunded || !returning || [reversed, failed, pending, other, tests].includes(null)) return null;
  return {
    currency: raw.currency,
    isExpectedCurrency: raw.isExpectedCurrency === true,
    bookedConsultationValue: consultation,
    receivedDeposits: received,
    refundedDeposits: refunded,
    beingReturned: returning,
    notReceived: { reversed, failed, pending, other },
    testPaymentCount: tests,
  };
}

const LABEL_KEYS = Object.freeze(['pastBooked', 'bookedConsultationValue', 'dateBasis', 'testPayments', 'formerDietitian']);

// Accepts only a complete payload; a missing count or amount rejects it rather than showing a guess.
function pickClinicStatistics(raw) {
  if (!raw || !isGuid(raw.clinicId) || !text(raw.clinicName)) return null;
  const period = raw.period;
  if (!period || !STATISTICS_PERIODS.includes(period.kind) || period.timeZone !== 'Asia/Beirut') return null;
  if (period.kind === 'month' && !isMonth(period.month)) return null;
  if (period.kind !== 'all' && (!isDay(period.from) || !isDay(period.to))) return null;
  const labels = {};
  for (const key of LABEL_KEYS) {
    labels[key] = text(raw.labels?.[key]);
    if (!labels[key]) return null;
  }
  const appointments = pickStatusCounts(raw.appointments);
  const clients = count(raw.distinctClientCount);
  if (!appointments || clients === null || !Array.isArray(raw.dietitians) || !Array.isArray(raw.currencies)) return null;
  const dietitians = [];
  for (const item of raw.dietitians) {
    const counts = pickStatusCounts(item?.appointments);
    const itemClients = count(item?.distinctClientCount);
    if (!item || !isGuid(item.dietitianId) || !counts || itemClients === null) return null;
    dietitians.push({
      dietitianId: item.dietitianId,
      name: text(item.name) ?? 'Dietitian',
      isFormer: item.isFormer === true,
      appointments: counts,
      distinctClientCount: itemClients,
    });
  }
  const currencies = [];
  for (const item of raw.currencies) {
    const totals = pickCurrencyTotals(item);
    if (!totals) return null;
    currencies.push(totals);
  }
  return {
    clinicId: raw.clinicId,
    clinicName: text(raw.clinicName),
    period: {
      kind: period.kind,
      month: period.kind === 'month' ? period.month : null,
      from: period.kind === 'all' ? null : period.from,
      to: period.kind === 'all' ? null : period.to,
      timeZone: period.timeZone,
    },
    asOf: text(raw.asOf),
    labels,
    appointments,
    distinctClientCount: clients,
    dietitians,
    currencies,
    unexpectedCurrencies: Array.isArray(raw.unexpectedCurrencies) ? raw.unexpectedCurrencies.filter((code) => typeof code === 'string') : [],
    includesTestPayments: raw.includesTestPayments === true,
  };
}

// "December 2026", "1 Dec 2026 – 9 Dec 2026" or "All time", with the calendar the boundaries use.
function statisticsPeriodTitle(period) {
  if (!period) return null;
  const when =
    period.kind === 'all'
      ? 'All time'
      : period.kind === 'month'
        ? monthTitle(period.month)
        : period.from === period.to
          ? dayTitle(period.from)
          : `${dayTitle(period.from)} – ${dayTitle(period.to)}`;
  return { title: when, detail: `By appointment start time · calendar days in Beirut (${period.timeZone})` };
}

// Status rows in a fixed order. Past Booked uses the server's approved label (BR-067); Completed is only the stored status.
function appointmentStatusRows(counts, labels) {
  if (!counts) return [];
  const rows = [
    { key: 'upcomingBooked', label: 'Upcoming Booked', value: counts.upcomingBooked },
    { key: 'pastBooked', label: labels?.pastBooked ?? 'Past Booked — completion not confirmed', value: counts.pastBooked },
    { key: 'completed', label: 'Completed', value: counts.completed },
    { key: 'pendingDeposit', label: 'Awaiting deposit', value: counts.pendingDeposit },
    { key: 'cancelled', label: 'Cancelled', value: counts.cancelled },
    { key: 'rescheduled', label: 'Rescheduled (original replaced)', value: counts.rescheduled },
  ];
  if (counts.other > 0) rows.push({ key: 'other', label: 'Other status', value: counts.other });
  return rows.map((row) => ({ ...row, value: String(row.value) }));
}

function dietitianStatisticsRow(item, labels) {
  const counts = item.appointments;
  const parts = [];
  if (counts.upcomingBooked) parts.push(`${counts.upcomingBooked} upcoming`);
  if (counts.pastBooked) parts.push(`${counts.pastBooked} past booked`);
  if (counts.completed) parts.push(`${counts.completed} completed`);
  if (counts.pendingDeposit) parts.push(`${counts.pendingDeposit} awaiting deposit`);
  if (counts.cancelled) parts.push(`${counts.cancelled} cancelled`);
  if (counts.rescheduled) parts.push(`${counts.rescheduled} rescheduled`);
  if (counts.other) parts.push(`${counts.other} other`);
  return {
    key: item.dietitianId,
    title: item.name,
    tag: item.isFormer ? labels?.formerDietitian ?? 'Former' : null,
    former: item.isFormer,
    summary: `${plural(counts.total, 'appointment', 'appointments')} · ${plural(item.distinctClientCount, 'client', 'clients')}`,
    breakdown: parts.length ? parts.join(' · ') : 'No appointments in this period',
  };
}

const moneyText = (money, currency) => moneyLabel(money.amount, currency) ?? `${money.amount} ${currency}`;

// One card per currency, exactly as the server grouped it (BR-068, BR-069, BR-071). Reversed, Failed and Pending
// payments are counts only, with no amount.
function currencyCard(totals, labels) {
  const code = totals.currency || 'Unknown currency';
  return {
    key: code,
    title: code,
    unexpected: !totals.isExpectedCurrency,
    unexpectedNote: totals.isExpectedCurrency ? null : CLINIC_ADMIN_MESSAGES.statisticsUnexpectedCurrency,
    consultation: {
      label: labels?.bookedConsultationValue ?? 'Booked Consultation Value — Not Amount Collected',
      value: moneyText(totals.bookedConsultationValue, code),
      detail: `${plural(totals.bookedConsultationValue.count, 'booked appointment', 'booked appointments')} · ${CLINIC_ADMIN_MESSAGES.statisticsNotCollected}`,
    },
    rows: [
      { key: 'received', label: 'Received deposits', value: moneyText(totals.receivedDeposits, code), detail: `${plural(totals.receivedDeposits.count, 'payment', 'payments')} · includes deposits kept after a client cancelled` },
      { key: 'refunded', label: 'Refunded deposits', value: moneyText(totals.refundedDeposits, code), detail: `${plural(totals.refundedDeposits.count, 'payment', 'payments')} · shown separately, not subtracted` },
      { key: 'returning', label: 'Being returned (refund pending)', value: moneyText(totals.beingReturned, code), detail: plural(totals.beingReturned.count, 'payment', 'payments') },
    ],
    notReceived: [
      { key: 'reversed', label: 'Reversed', value: String(totals.notReceived.reversed) },
      { key: 'failed', label: 'Failed', value: String(totals.notReceived.failed) },
      { key: 'pending', label: 'Pending', value: String(totals.notReceived.pending) },
      ...(totals.notReceived.other ? [{ key: 'other', label: 'Other status', value: String(totals.notReceived.other) }] : []),
    ],
    tests: totals.testPaymentCount > 0 ? `${plural(totals.testPaymentCount, 'test payment', 'test payments')} included` : null,
  };
}

function describeStatisticsState({ loading, error, statistics, clinicId }) {
  if (loading && !statistics) return { kind: 'loading' };
  if (error) return { kind: 'error', message: error };
  if (!statistics) return { kind: 'loading' };
  // Never show one clinic's figures under another clinic.
  if (clinicId && statistics.clinicId !== clinicId) return { kind: 'error', message: { title: CLINIC_ADMIN_MESSAGES.statisticsMismatch } };
  return { kind: 'ready', empty: statistics.appointments.total === 0 && statistics.currencies.length === 0 };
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
  EXPECTED_CURRENCIES,
  STATISTICS_PERIODS,
  accountKindFrom,
  appointmentStatusRows,
  currencyCard,
  describeStatisticsState,
  dietitianStatisticsRow,
  monthTitle,
  pickClinicStatistics,
  shiftMonth,
  statisticsPeriodTitle,
  statisticsQuery,
  validateStatisticsRange,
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
