import { auditLogQuery, describeAuditResult } from '../lib/adminAuditLogUi';
import { request } from './http';

// FR-077 Part 13. Matches Controllers/AdminAuditLogController.cs. Read-only: this module only ever sends GET. The
// caller's id and role are never sent (the server takes the administrator from the access token).

/** One page of the audit log: filters { action, resourceType, resourceId, actor, from, to }. */
export async function listAdminAuditLog(token, filters, page) {
  const result = await request(`/api/admin/audit-log${auditLogQuery(filters, page)}`, { token });
  return describeAuditResult(result);
}
