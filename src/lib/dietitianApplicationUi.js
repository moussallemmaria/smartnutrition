// FR-076 Independent Dietitian Accounts: pure helpers for the "Register as a Dietitian" flow, the application
// status screen, the System Administrator review and the dietitian's own profile. No network, no storage.
// Limits match Professional/DietitianApplicationService.cs; the server re-checks everything.

const LIMITS = Object.freeze({
  nameMin: 2,
  nameMax: 120,
  specializationMin: 2,
  specializationMax: 120,
  languageMin: 2,
  languageMax: 40,
  languagesMax: 10,
  descriptionMax: 1000,
  reasonMin: 3,
  reasonMax: 500,
});

const MESSAGES = Object.freeze({
  name: 'Enter your full name (2 to 120 characters).',
  specialization: 'Enter your specialization (2 to 120 characters).',
  languages: 'Add at least one language you consult in (up to 10), separated by commas.',
  languageInvalid: 'Use letters, spaces, hyphens or apostrophes for each language (2 to 40 characters).',
  modes: 'Choose online, in-person or both.',
  description: 'Keep the professional description to 1,000 characters.',
  control: 'Remove special control characters.',
  reason: 'Enter the reason for the rejection (3 to 500 characters).',
  loadFailed: 'Dietitian applications could not be loaded. Try again.',
  submitFailed: 'Your application could not be sent. Try again.',
  forbiddenAdmin: 'Dietitian applications are reviewed by the System Administrator.',
  notFound: 'This application was not found. Refresh the list.',
  profileLoadFailed: 'Your dietitian profile could not be loaded. Try again.',
  profileSaveFailed: 'Your dietitian profile could not be saved. Try again.',
  separateAccount:
    'Use a new e-mail address that is not already registered with SmartNutrition. A dietitian account is separate from a personal account.',
});

const STATUSES = Object.freeze(['Pending', 'Approved', 'Rejected']);
// eslint-disable-next-line no-control-regex
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;
// eslint-disable-next-line no-control-regex
const CONTROL_EXCEPT_NEWLINE = /[\u0000-\u0009\u000b\u000c\u000e-\u001f\u007f-\u009f]/;
const LANGUAGE = /^\p{L}[\p{L}\p{M} '-]*\p{L}$/u;

function collapse(value) {
  return String(value ?? '').split(' ').filter(Boolean).join(' ').trim();
}

/** Comma-separated text (or an array) to trimmed, de-duplicated language names; error when invalid. */
function parseLanguages(input) {
  const raw = Array.isArray(input) ? input : String(input ?? '').split(',');
  const result = [];
  for (const item of raw) {
    const name = collapse(item);
    if (!name) continue;
    if (name.length < LIMITS.languageMin || name.length > LIMITS.languageMax || !LANGUAGE.test(name)) {
      return { languages: [], error: MESSAGES.languageInvalid };
    }
    if (!result.some((existing) => existing.toLowerCase() === name.toLowerCase())) result.push(name);
  }
  if (result.length === 0 || result.length > LIMITS.languagesMax) return { languages: [], error: MESSAGES.languages };
  return { languages: result, error: null };
}

function checkSpecialization(value) {
  const specialization = collapse(value);
  if (specialization.length < LIMITS.specializationMin || specialization.length > LIMITS.specializationMax) {
    return { specialization, error: MESSAGES.specialization };
  }
  return { specialization, error: CONTROL.test(specialization) ? MESSAGES.control : null };
}

/**
 * The professional details of an application. Returns { ok, payload, errors }. The payload carries only the fields
 * the server binds: never an e-mail (taken from the token), role, status or clinic.
 */
function validateApplication(values = {}) {
  const errors = {};
  const fullName = collapse(values.fullName);
  if (fullName.length < LIMITS.nameMin || fullName.length > LIMITS.nameMax) errors.fullName = MESSAGES.name;
  else if (CONTROL.test(fullName)) errors.fullName = MESSAGES.control;
  const { specialization, error: specializationError } = checkSpecialization(values.specialization);
  if (specializationError) errors.specialization = specializationError;
  const { languages, error: languageError } = parseLanguages(values.languages);
  if (languageError) errors.languages = languageError;
  const offersOnline = values.offersOnline === true;
  const offersInPerson = values.offersInPerson === true;
  if (!offersOnline && !offersInPerson) errors.modes = MESSAGES.modes;
  let description = String(values.professionalDescription ?? '').trim();
  if (description.length > LIMITS.descriptionMax) errors.professionalDescription = MESSAGES.description;
  else if (CONTROL_EXCEPT_NEWLINE.test(description)) errors.professionalDescription = MESSAGES.control;
  if (!description) description = null;
  if (Object.keys(errors).length > 0) return { ok: false, errors, payload: null };
  return {
    ok: true,
    errors: {},
    payload: { fullName, specialization, languages, offersOnline, offersInPerson, professionalDescription: description },
  };
}

/** The dietitian's own profile edit: specialization, languages and modes only. */
function validateProfileUpdate(values = {}) {
  const errors = {};
  const { specialization, error: specializationError } = checkSpecialization(values.specialization);
  if (specializationError) errors.specialization = specializationError;
  const { languages, error: languageError } = parseLanguages(values.languages);
  if (languageError) errors.languages = languageError;
  const offersOnline = values.offersOnline === true;
  const offersInPerson = values.offersInPerson === true;
  if (!offersOnline && !offersInPerson) errors.modes = MESSAGES.modes;
  if (Object.keys(errors).length > 0) return { ok: false, errors, payload: null };
  return { ok: true, errors: {}, payload: { specialization, languages, offersOnline, offersInPerson } };
}

function validateRejectionReason(value) {
  const reason = String(value ?? '').trim();
  if (reason.length < LIMITS.reasonMin || reason.length > LIMITS.reasonMax) return { ok: false, error: MESSAGES.reason };
  if (CONTROL.test(reason)) return { ok: false, error: MESSAGES.control };
  return { ok: true, reason };
}

function list(value) {
  return Array.isArray(value) ? value.filter((item) => typeof item === 'string') : [];
}

function pickApplication(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const id = raw.applicationId ?? raw.ApplicationId;
  const status = raw.status ?? raw.Status;
  if (!id || !STATUSES.includes(status)) return null;
  return {
    applicationId: String(id),
    fullName: raw.fullName ?? raw.FullName ?? '',
    email: raw.email ?? raw.Email ?? '',
    specialization: raw.specialization ?? raw.Specialization ?? '',
    languages: list(raw.languages ?? raw.Languages),
    offersOnline: (raw.offersOnline ?? raw.OffersOnline) === true,
    offersInPerson: (raw.offersInPerson ?? raw.OffersInPerson) === true,
    professionalDescription: raw.professionalDescription ?? raw.ProfessionalDescription ?? null,
    status,
    submittedAt: raw.submittedAt ?? raw.SubmittedAt ?? null,
    reviewedAt: raw.reviewedAt ?? raw.ReviewedAt ?? null,
    reviewedByName: raw.reviewedByName ?? raw.ReviewedByName ?? null,
    rejectionReason: raw.rejectionReason ?? raw.RejectionReason ?? null,
  };
}

function pickStatus(body) {
  if (!body || typeof body !== 'object') return null;
  const accountState = body.accountState ?? body.AccountState;
  if (!['None', 'Application', 'RegularAccount', 'DietitianAccount'].includes(accountState)) return null;
  return {
    accountState,
    application: pickApplication(body.application ?? body.Application),
    canApply: (body.canApply ?? body.CanApply) === true,
  };
}

function pickAdminList(body) {
  if (!body || typeof body !== 'object') return null;
  const items = body.applications ?? body.Applications;
  if (!Array.isArray(items)) return null;
  return {
    applications: items.map(pickApplication).filter(Boolean),
    pendingCount: Number(body.pendingCount ?? body.PendingCount ?? 0) || 0,
  };
}

function pickProfile(body) {
  if (!body || typeof body !== 'object') return null;
  const id = body.dietitianId ?? body.DietitianId;
  if (!id) return null;
  const affiliation = body.affiliation ?? body.Affiliation;
  const clinicName = body.clinicName ?? body.ClinicName ?? null;
  return {
    dietitianId: String(id),
    fullName: body.fullName ?? body.FullName ?? '',
    verificationStatus: body.verificationStatus ?? body.VerificationStatus ?? 'Pending',
    affiliation: affiliation === 'ClinicMember' ? 'ClinicMember' : 'Independent',
    clinicName,
    affiliationLabel: body.affiliationLabel ?? body.AffiliationLabel ?? affiliationLabel(clinicName),
    specialization: body.specialization ?? body.Specialization ?? '',
    languages: list(body.languages ?? body.Languages),
    offersOnline: (body.offersOnline ?? body.OffersOnline) === true,
    offersInPerson: (body.offersInPerson ?? body.OffersInPerson) === true,
    canEdit: (body.canEdit ?? body.CanEdit) === true,
  };
}

/** "Independent dietitian" or "Member of {clinic}". */
function affiliationLabel(clinicName) {
  return clinicName ? `Member of ${clinicName}` : 'Independent dietitian';
}

/** Directory label: affiliated dietitians keep their clinic name, others are "Independent". */
function directoryAffiliation(clinicName) {
  return clinicName ? `Clinic: ${clinicName}` : 'Independent';
}

function modesLabel(item) {
  if (item?.offersOnline && item?.offersInPerson) return 'Online and in person';
  if (item?.offersOnline) return 'Online';
  if (item?.offersInPerson) return 'In person';
  return 'Not set';
}

function formatDate(value) {
  if (!value) return null;
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? null : date.toLocaleString();
}

/** What the applicant sees for their account state. */
function statusView(status) {
  if (!status) return { key: 'unknown', tone: 'warning', title: 'Your application status could not be read.', body: null };
  if (status.accountState === 'DietitianAccount') {
    return {
      key: 'approved',
      tone: 'success',
      title: 'Approved — your dietitian account is ready',
      body: 'You are a verified independent dietitian. Open Home to manage availability, price and clients.',
    };
  }
  if (status.accountState === 'RegularAccount') {
    return { key: 'regular', tone: 'warning', title: 'This is a personal SmartNutrition account', body: MESSAGES.separateAccount };
  }
  const application = status.application;
  if (!application) {
    return { key: 'none', tone: 'info', title: 'Register as a Dietitian', body: 'Send your professional details for review.' };
  }
  if (application.status === 'Pending') {
    return {
      key: 'pending',
      tone: 'info',
      title: 'Pending review',
      body: 'A SmartNutrition System Administrator will review your application. Dietitian tools stay locked until it is approved.',
    };
  }
  if (application.status === 'Rejected') {
    return {
      key: 'rejected',
      tone: 'warning',
      title: 'Application not approved',
      body: application.rejectionReason ? `Reason: ${application.rejectionReason}` : null,
    };
  }
  return {
    key: 'approved',
    tone: 'success',
    title: 'Approved',
    body: 'Sign out and sign in again to open your dietitian workspace.',
  };
}

/** Label/value rows for an application card (admin and applicant). */
function applicationRows(item, { admin = false } = {}) {
  if (!item) return [];
  const rows = [
    ['Name', item.fullName],
    ['E-mail', item.email],
    ['Specialization', item.specialization],
    ['Languages', item.languages.join(', ') || 'None'],
    ['Visit modes', modesLabel(item)],
    ['Submitted', formatDate(item.submittedAt)],
  ];
  if (item.professionalDescription) rows.push(['Description', item.professionalDescription]);
  if (item.status !== 'Pending') {
    rows.push(['Decision', item.status]);
    if (admin) rows.push(['Reviewed by', item.reviewedByName || 'A System Administrator']);
    rows.push(['Reviewed', formatDate(item.reviewedAt)]);
    if (item.rejectionReason) rows.push(['Reason', item.rejectionReason]);
  }
  return rows.filter(([, value]) => value != null && value !== '');
}

function statusTone(status) {
  if (status === 'Approved') return 'success';
  if (status === 'Rejected') return 'failed';
  return 'pending';
}

function approveConfirmText(item) {
  return `Approve ${item?.fullName || 'this applicant'} and verify them as an independent dietitian? This creates their dietitian account and cannot be undone here.`;
}

function rejectConfirmText(item) {
  return `Reject the application from ${item?.fullName || 'this applicant'}? They will see your reason. No account is created.`;
}

/** Draft kept on the device between sign-up and the first sign-in. Only the professional details. */
function serializeDraft(values) {
  const checked = validateApplication(values);
  if (!checked.ok) return null;
  return JSON.stringify({ v: 1, ...checked.payload });
}

function parseDraft(text) {
  if (!text) return null;
  try {
    const raw = JSON.parse(text);
    if (raw?.v !== 1) return null;
    const checked = validateApplication(raw);
    return checked.ok ? checked.payload : null;
  } catch {
    return null;
  }
}

module.exports = {
  LIMITS,
  MESSAGES,
  STATUSES,
  affiliationLabel,
  applicationRows,
  approveConfirmText,
  directoryAffiliation,
  formatDate,
  modesLabel,
  parseDraft,
  parseLanguages,
  pickAdminList,
  pickApplication,
  pickProfile,
  pickStatus,
  rejectConfirmText,
  serializeDraft,
  statusTone,
  statusView,
  validateApplication,
  validateProfileUpdate,
  validateRejectionReason,
};
