// FR-077 Part 13. Read-only System Administrator audit log (Controllers/AdminAuditLogController.cs):
// GET /api/admin/audit-log?action&resourceType&resourceId&actorUserId&from&to&page&pageSize, newest first. Pure logic
// for src/app/admin/audit-log.js. There is no create, edit or delete: the audit log is permanent. The server returns
// only safe fields (no stored values, no actor email); this module shows field names, never values.
const { LIMITS, classifyAdminResponse } = require('./adminUi.js');

// DomainRules.AdminAudit.ResourceTypes and the server's filter rules.
const RESOURCE_TYPES = Object.freeze(['User', 'Clinic', 'Food', 'Meal', 'Restaurant', 'RestaurantDish', 'PlatformSetting']);
const RESOURCE_LABELS = Object.freeze({
  User: 'User account', Clinic: 'Clinic', Food: 'Food', Meal: 'Meal', Restaurant: 'Restaurant', RestaurantDish: 'Restaurant dish', PlatformSetting: 'Platform setting',
});
const TYPE_FILTERS = Object.freeze([{ value: null, label: 'All types' }, ...RESOURCE_TYPES.map((value) => ({ value, label: RESOURCE_LABELS[value] }))]);
const AUDIT_LIMITS = Object.freeze({ actionMax: 80, resourceIdMax: 100, rangeDays: 366 });
const ACTION = /^[a-z]+(\.[a-z_]+){1,3}$/;
const DAY = /^\d{4}-\d{2}-\d{2}$/;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;

const AUDIT_MESSAGES = Object.freeze({
  forbidden: 'Only an active System Administrator can view the audit log.',
  listFailed: 'The audit log could not be loaded.',
  unavailable: 'The audit log is unavailable. Try again shortly.',
  invalid: 'The audit log filter is not valid.',
  sessionEnded: 'Your session has ended. Sign in again.',
  empty: 'No audit entries yet.',
  noMatches: 'No audit entries match these filters.',
  action: 'Use an action name such as catalog.food.retire.',
  resourceId: `Use up to ${AUDIT_LIMITS.resourceIdMax} characters for the item id.`,
  day: 'Use a date such as 2026-12-21.',
  order: 'The end date must be on or after the start date.',
  range: `Choose a range of up to ${AUDIT_LIMITS.rangeDays} days.`,
  readOnly: 'The audit log is permanent and read-only. Entries cannot be edited or deleted. Recorded values are not shown here.',
});

const isGuid = (value) => typeof value === 'string' && GUID.test(value);
const text = (value) => (typeof value === 'string' ? value : '');
const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);

function validDay(raw) {
  if (!DAY.test(raw)) return null;
  const date = new Date(`${raw}T00:00:00Z`);
  return Number.isNaN(date.getTime()) || date.toISOString().slice(0, 10) !== raw ? null : date;
}

/** Checks the filter form; returns the filter to load or field errors. */
function validateAuditFilters(form = {}) {
  const errors = {};
  const filters = { resourceType: RESOURCE_TYPES.includes(form.resourceType) ? form.resourceType : null };
  const action = text(form.action).trim();
  if (action && (action.length > AUDIT_LIMITS.actionMax || !ACTION.test(action))) errors.action = AUDIT_MESSAGES.action;
  filters.action = action || null;
  const resourceId = text(form.resourceId).trim();
  if (resourceId && (resourceId.length > AUDIT_LIMITS.resourceIdMax || CONTROL.test(resourceId))) errors.resourceId = AUDIT_MESSAGES.resourceId;
  filters.resourceId = resourceId || null;
  filters.actor = form.actor && isGuid(form.actor.userId) ? { userId: form.actor.userId, name: text(form.actor.name) } : null;
  const days = {};
  for (const key of ['from', 'to']) {
    const raw = text(form[key]).trim();
    filters[key] = raw || null;
    if (raw) {
      days[key] = validDay(raw);
      if (!days[key]) errors[key] = AUDIT_MESSAGES.day;
    }
  }
  if (days.from && days.to && !errors.from && !errors.to) {
    const span = (days.to - days.from) / 86400000;
    if (span < 0) errors.to = AUDIT_MESSAGES.order;
    else if (span >= AUDIT_LIMITS.rangeDays) errors.to = AUDIT_MESSAGES.range;
  }
  if (Object.keys(errors).length) return { ok: false, errors };
  return { ok: true, filters };
}

/** Query string for the list: only valid filters, a safe page. */
function auditLogQuery(filters = {}, page = 1, pageSize = LIMITS.pageSize) {
  const parts = [];
  if (filters.action && ACTION.test(filters.action)) parts.push(`action=${encodeURIComponent(filters.action)}`);
  if (RESOURCE_TYPES.includes(filters.resourceType)) parts.push(`resourceType=${filters.resourceType}`);
  if (filters.resourceId && filters.resourceId.length <= AUDIT_LIMITS.resourceIdMax) parts.push(`resourceId=${encodeURIComponent(filters.resourceId)}`);
  if (isGuid(filters.actor?.userId)) parts.push(`actorUserId=${filters.actor.userId}`);
  for (const key of ['from', 'to']) if (filters[key] && validDay(filters[key])) parts.push(`${key}=${filters[key]}`);
  const pageNumber = Number.isInteger(page) && page >= 1 && page <= LIMITS.pageMax ? page : 1;
  const size = Number.isInteger(pageSize) && pageSize >= 1 && pageSize <= 100 ? pageSize : LIMITS.pageSize;
  parts.push(`page=${pageNumber}`, `pageSize=${size}`);
  return `?${parts.join('&')}`;
}

function pickEntry(item) {
  if (!item || !isGuid(item.auditEntryId) || !isGuid(item.actorUserId) || typeof item.occurredAt !== 'string') return null;
  return {
    auditEntryId: item.auditEntryId,
    occurredAt: item.occurredAt,
    action: text(item.action),
    resourceType: text(item.resourceType),
    resourceId: text(item.resourceId) || null,
    actorUserId: item.actorUserId,
    actorName: text(item.actorName).trim() || 'Unknown administrator',
    changedFields: Array.isArray(item.changedFields) ? item.changedFields.filter((field) => typeof field === 'string' && field).slice(0, 30) : [],
  };
}

function pickAuditList(body) {
  if (!body || !Array.isArray(body.items)) return null;
  const page = Math.max(count(body.page), 1);
  const totalPages = count(body.totalPages);
  return {
    items: body.items.map(pickEntry).filter(Boolean),
    page,
    totalCount: count(body.totalCount),
    totalPages,
    hasPrevious: page > 1,
    hasNext: page < totalPages,
  };
}

/** "2026-12-01 09:05 UTC" (the server stores UTC; shown the same on every device). */
function formatTimestamp(iso) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return 'Unknown time';
  return `${date.toISOString().slice(0, 16).replace('T', ' ')} UTC`;
}

function entryRows(entry) {
  return [
    ['When', formatTimestamp(entry.occurredAt)],
    ['Administrator', entry.actorName],
    ['Item', `${RESOURCE_LABELS[entry.resourceType] || entry.resourceType}${entry.resourceId ? ` · ${entry.resourceId}` : ''}`],
    ['Fields recorded', entry.changedFields.length ? entry.changedFields.join(', ') : 'None listed'],
  ];
}

function auditPageLabel(list) {
  if (!list || list.totalCount === 0) return 'No entries';
  return `Page ${list.page} of ${Math.max(list.totalPages, 1)} · ${list.totalCount} ${list.totalCount === 1 ? 'entry' : 'entries'}`;
}

const hasFilters = (filters = {}) => Boolean(filters.action || filters.resourceType || filters.resourceId || filters.actor || filters.from || filters.to);

function fieldErrors(body) {
  const errors = {};
  const source = body && typeof body.errors === 'object' && body.errors ? body.errors : {};
  const known = { action: 'action', resourcetype: 'resourceType', resourceid: 'resourceId', actoruserid: 'actor', from: 'from', to: 'to', page: 'page', pagesize: 'page' };
  for (const [key, messages] of Object.entries(source)) {
    const field = known[key.toLowerCase()];
    if (field && Array.isArray(messages) && typeof messages[0] === 'string') errors[field] = messages[0].slice(0, 200);
  }
  return errors;
}

function describeAuditResult(result) {
  switch (classifyAdminResponse(result)) {
    case 'ok': {
      const value = pickAuditList(result?.body);
      return value ? { ok: true, value } : { ok: false, kind: 'danger', title: AUDIT_MESSAGES.listFailed };
    }
    case 'connection':
      return { ok: false, kind: 'warning', title: AUDIT_MESSAGES.listFailed, connection: true };
    case 'unauthorized':
      return { ok: false, kind: 'warning', title: AUDIT_MESSAGES.sessionEnded, unauthorized: true };
    case 'forbidden':
      return { ok: false, kind: 'warning', title: AUDIT_MESSAGES.forbidden, forbidden: true };
    case 'invalid':
      return { ok: false, kind: 'warning', title: AUDIT_MESSAGES.invalid, invalid: true, errors: fieldErrors(result.body) };
    case 'rateLimited':
    case 'unavailable':
      return { ok: false, kind: 'warning', title: AUDIT_MESSAGES.unavailable, unavailable: true };
    default:
      return { ok: false, kind: 'danger', title: AUDIT_MESSAGES.listFailed };
  }
}

module.exports = {
  AUDIT_LIMITS,
  AUDIT_MESSAGES,
  RESOURCE_LABELS,
  RESOURCE_TYPES,
  TYPE_FILTERS,
  auditLogQuery,
  auditPageLabel,
  describeAuditResult,
  entryRows,
  formatTimestamp,
  hasFilters,
  pickAuditList,
  validateAuditFilters,
};
