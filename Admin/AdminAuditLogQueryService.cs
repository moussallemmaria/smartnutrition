using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Admin;

/// <summary>One audit entry as a System Administrator sees it. The stored before/after values are never returned.</summary>
public sealed class AdminAuditLogItem
{
    public Guid AuditEntryId { get; init; }
    public DateTime OccurredAt { get; init; }
    public string Action { get; init; } = string.Empty;
    public string ResourceType { get; init; } = string.Empty;
    public string? ResourceId { get; init; }
    public Guid ActorUserId { get; init; }

    /// <summary>The acting administrator's name only (no email or other contact details).</summary>
    public string ActorName { get; init; } = string.Empty;

    /// <summary>
    /// The top-level field names in the entry's before/after values (no values). Names that look sensitive or
    /// personal are left out even though the writer already refuses them.
    /// </summary>
    public IReadOnlyList<string> ChangedFields { get; init; } = [];
}

public sealed class AdminAuditLogResponse
{
    public required IReadOnlyList<AdminAuditLogItem> Items { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>The filters of GET api/admin/audit-log. Dates are UTC calendar days (yyyy-MM-dd); "to" is inclusive.</summary>
public sealed record AdminAuditLogFilter(
    string? Action = null,
    string? ResourceType = null,
    string? ResourceId = null,
    Guid? ActorUserId = null,
    string? From = null,
    string? To = null,
    int? Page = null,
    int? PageSize = null);

/// <summary>
/// FR-077 Part 13: read-only System Administrator view of the permanent AdminAuditLog (BR-114). Only an active System
/// Administrator (stored role Admin, account Active) may read it, through the trusted backend
/// (Scripts/ApplyAdminAuditLog.sql grants smartnutrition_trusted SELECT; no client role can read the table). Newest
/// first, paged, filtered by exact action, resource type, exact resource id, actor and a UTC date range. Nothing here
/// writes, updates or deletes; the stored before/after values are reduced to their safe field names.
/// </summary>
public sealed class AdminAuditLogQueryService
{
    public const int MaxResourceIdLength = DomainRules.AdminAudit.MaxResourceIdLength;
    public const int MaxChangedFields = 30;
    public const int MaxRangeDays = 366;

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can view the audit log.";
        public const string InvalidFilter = "The audit log filter is not valid.";
        public const string Unavailable = "The audit log is unavailable. Try again shortly.";
    }

    private static readonly Regex ActionFilter = new(DomainRules.AdminAudit.ActionPattern, RegexOptions.CultureInvariant);
    private static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant);
    private static readonly Regex SensitiveKey =
        new(DomainRules.AdminAudit.SensitiveKeyPattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex PersonalKey =
        new(AdminAuditValidator.PersonalKeyPattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly ITrustedDatabase _trusted;

    public AdminAuditLogQueryService(ITrustedDatabase trusted)
    {
        _trusted = trusted;
    }

    public async Task<ClinicManagementResult<AdminAuditLogResponse>> ListAsync(
        Guid adminId,
        AdminAuditLogFilter filter,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<AdminAuditLogResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;

            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminAuditLogResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            var errors = Validate(filter, out var values);
            if (errors.Count > 0)
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminAuditLogResponse>.Fail(ClinicManagementOutcome.Invalid, Messages.InvalidFilter, errors);
            }

            var query = Filtered(db.AdminAuditLog.AsNoTracking(), values);
            var total = await query.CountAsync(cancellationToken);
            var entries = await Page(query, values).ToListAsync(cancellationToken);
            var actorIds = entries.Select(entry => entry.ActorUserID).Distinct().ToList();
            var names = await db.Users.AsNoTracking()
                .Where(user => actorIds.Contains(user.UserID))
                .Select(user => new { user.UserID, user.FullName })
                .ToDictionaryAsync(user => user.UserID, user => user.FullName, cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return ClinicManagementResult<AdminAuditLogResponse>.Ok(new AdminAuditLogResponse
            {
                Items = entries.Select(entry => new AdminAuditLogItem
                {
                    AuditEntryId = entry.AuditEntryID,
                    OccurredAt = DateTime.SpecifyKind(entry.OccurredAt, DateTimeKind.Utc),
                    Action = entry.Action,
                    ResourceType = entry.ResourceType,
                    ResourceId = entry.ResourceID,
                    ActorUserId = entry.ActorUserID,
                    ActorName = names.GetValueOrDefault(entry.ActorUserID) is { Length: > 0 } name ? name : "Unknown administrator",
                    ChangedFields = ChangedFields(entry.BeforeValues, entry.AfterValues),
                }).ToList(),
                Page = values.Page,
                PageSize = values.PageSize,
                TotalCount = total,
                TotalPages = (total + values.PageSize - 1) / values.PageSize,
            });
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException { InnerException: NpgsqlException })
        {
            return ClinicManagementResult<AdminAuditLogResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    /// <summary>The filters as SQL predicates (equality and range only; no pattern matching).</summary>
    internal static IQueryable<AdminAuditEntry> Filtered(IQueryable<AdminAuditEntry> query, Values values)
    {
        if (values.Action is { } action) query = query.Where(entry => entry.Action == action);
        if (values.ResourceType is { } type) query = query.Where(entry => entry.ResourceType == type);
        if (values.ResourceId is { } resource) query = query.Where(entry => entry.ResourceID == resource);
        if (values.ActorUserId is { } actor) query = query.Where(entry => entry.ActorUserID == actor);
        if (values.FromUtc is { } from) query = query.Where(entry => entry.OccurredAt >= from);
        if (values.ToUtcExclusive is { } to) query = query.Where(entry => entry.OccurredAt < to);
        return query;
    }

    /// <summary>Newest first, with the id as a stable tie-breaker, then one page.</summary>
    internal static IQueryable<AdminAuditEntry> Page(IQueryable<AdminAuditEntry> query, Values values) =>
        query
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.AuditEntryID)
            .Skip((values.Page - 1) * values.PageSize)
            .Take(values.PageSize);

    internal sealed record Values(
        string? Action, string? ResourceType, string? ResourceId, Guid? ActorUserId,
        DateTime? FromUtc, DateTime? ToUtcExclusive, int Page, int PageSize);

    internal static Dictionary<string, string[]> Validate(AdminAuditLogFilter filter, out Values values)
    {
        // Paging uses the same rules as every admin directory (page 1-1000, size 1-100, default 25).
        var errors = AdminClinicDirectoryService.Validate(null, filter.Page, filter.PageSize, out _, out var page, out var size);

        string? action = null;
        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            action = filter.Action.Trim();
            if (action.Length > DomainRules.AdminAudit.MaxActionLength || !ActionFilter.IsMatch(action))
            {
                errors["action"] = ["Use an action name such as catalog.food.retire."];
                action = null;
            }
        }

        string? type = null;
        if (!string.IsNullOrWhiteSpace(filter.ResourceType))
        {
            type = DomainRules.AdminAudit.ResourceTypes.SingleOrDefault(
                value => string.Equals(value, filter.ResourceType.Trim(), StringComparison.OrdinalIgnoreCase));
            if (type is null)
            {
                errors["resourceType"] = [$"Choose one of: {string.Join(", ", DomainRules.AdminAudit.ResourceTypes)}."];
            }
        }

        string? resource = null;
        if (!string.IsNullOrWhiteSpace(filter.ResourceId))
        {
            resource = filter.ResourceId.Trim();
            if (resource.Length > MaxResourceIdLength || resource.Any(char.IsControl))
            {
                errors["resourceId"] = [$"Use up to {MaxResourceIdLength} characters for the resource id."];
                resource = null;
            }
        }

        if (filter.ActorUserId == Guid.Empty)
        {
            errors["actorUserId"] = ["The administrator id is not valid."];
        }

        var from = Day(filter.From, "from", errors);
        var to = Day(filter.To, "to", errors);
        if (from is not null && to is not null && !errors.ContainsKey("from") && !errors.ContainsKey("to"))
        {
            if (to < from) errors["to"] = ["The end date must be on or after the start date."];
            else if ((to.Value - from.Value).TotalDays >= MaxRangeDays) errors["to"] = [$"Choose a range of up to {MaxRangeDays} days."];
        }

        values = new Values(action, type, resource, filter.ActorUserId == Guid.Empty ? null : filter.ActorUserId,
            from, to?.AddDays(1), page, size);
        return errors;
    }

    private static DateTime? Day(string? raw, string key, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateOnly.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            && day.Year >= 2000 && day.Year <= 2100)
        {
            return day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        }

        errors[key] = ["Use a date such as 2026-12-21."];
        return null;
    }

    /// <summary>Safe top-level field names from the stored values; never the values themselves.</summary>
    internal static IReadOnlyList<string> ChangedFields(string? before, string? after)
    {
        var fields = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var raw in new[] { before, after })
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                if (JsonNode.Parse(raw) is not JsonObject values) continue;
                foreach (var (key, _) in values)
                {
                    if (FieldName.IsMatch(key) && !SensitiveKey.IsMatch(key) && !PersonalKey.IsMatch(key)) fields.Add(key);
                }
            }
            catch (JsonException)
            {
                // A malformed value cannot be stored (jsonb); ignore it rather than fail the page.
            }
        }

        return fields.Take(MaxChangedFields).ToList();
    }
}
