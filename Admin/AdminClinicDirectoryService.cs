using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Admin;

/// <summary>
/// FR-077 Part 8A platform clinic directory (read-only). Each row holds only what administration needs: the clinic ID
/// and name, and the current manager's ID, display name and email (from <c>Clinics.ManagerUserID</c>, FR-071). A
/// manager is shown only when that account's stored role is ClinicAdmin; otherwise the clinic is Unassigned (for
/// example a clinic created by a System Administrator, Part 8B, whose ManagerUserID is a placeholder until Part 8C). No
/// address, billing, fee, payment, profile or health data is read. Nothing is changed and nothing is audited
/// (BR-114 records changes, not reads). Clinic ownership and the FR-071 to FR-076 rules are untouched.
/// </summary>
public sealed class AdminClinicListResponse
{
    public required IReadOnlyList<AdminClinicSummary> Items { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

public sealed class AdminClinicSummary
{
    public Guid ClinicId { get; init; }
    public string Name { get; init; } = string.Empty;

    /// <summary>Null when the clinic is <see cref="AdminClinicManagerStatuses.Unassigned"/>.</summary>
    public AdminClinicManager? Manager { get; init; }

    /// <summary><see cref="AdminClinicManagerStatuses.Assigned"/> or <see cref="AdminClinicManagerStatuses.Unassigned"/>.</summary>
    public string ManagerStatus { get; init; } = AdminClinicManagerStatuses.Unassigned;
}

/// <summary>Assigned: ManagerUserID is an account with the stored role ClinicAdmin. Unassigned: anything else (a
/// System Administrator placeholder, or an account that cannot be read).</summary>
public static class AdminClinicManagerStatuses
{
    public const string Assigned = "Assigned";
    public const string Unassigned = "Unassigned";
}

public sealed class AdminClinicManager
{
    public Guid UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
}

public sealed class AdminClinicDirectoryService
{
    // The same paging and search limits as the user directory.
    public const int DefaultPageSize = AdminUserDirectoryService.DefaultPageSize;
    public const int MaxPageSize = AdminUserDirectoryService.MaxPageSize;
    public const int MaxPage = AdminUserDirectoryService.MaxPage;
    public const int MaxSearchLength = AdminUserDirectoryService.MaxSearchLength;

    public static class Messages
    {
        public const string Forbidden = "Only a System Administrator can view platform clinics.";
        public const string Invalid = "The clinic search is not valid.";
        public const string Unavailable = "The clinic list is unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;

    public AdminClinicDirectoryService(ITrustedDatabase trusted) => _trusted = trusted;

    /// <param name="adminId">From the validated access token only; the stored role is checked here.</param>
    public async Task<ClinicManagementResult<AdminClinicListResponse>> ListAsync(
        Guid adminId,
        string? search,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await PlatformFeeService.IsSystemAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            var errors = Validate(search, page, pageSize, out var term, out var pageNumber, out var size);
            if (errors.Count > 0)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var query = db.Clinics.AsNoTracking().AsQueryable();
            if (term is not null)
            {
                // Case-insensitive substring of the clinic name; EF passes the term as a parameter (no wildcards).
                query = query.Where(clinic => clinic.ClinicName.ToLower().Contains(term));
            }

            var total = await query.CountAsync(cancellationToken);
            var rows = await query
                .OrderBy(clinic => clinic.ClinicName)
                .ThenBy(clinic => clinic.ClinicID)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .Select(clinic => new
                {
                    clinic.ClinicID,
                    clinic.ClinicName,
                    Manager = db.Users.AsNoTracking()
                        .Where(user => user.UserID == clinic.ManagerUserID && user.Role == DomainRules.Roles.ClinicAdmin)
                        .Select(user => new { user.UserID, user.FullName, user.Email })
                        .FirstOrDefault(),
                })
                .ToListAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return ClinicManagementResult<AdminClinicListResponse>.Ok(new AdminClinicListResponse
            {
                Items = rows.Select(row => new AdminClinicSummary
                {
                    ClinicId = row.ClinicID,
                    Name = row.ClinicName,
                    Manager = row.Manager is null
                        ? null
                        : new AdminClinicManager { UserId = row.Manager.UserID, DisplayName = row.Manager.FullName, Email = row.Manager.Email },
                    ManagerStatus = row.Manager is null ? AdminClinicManagerStatuses.Unassigned : AdminClinicManagerStatuses.Assigned,
                }).ToList(),
                Page = pageNumber,
                PageSize = size,
                TotalCount = total,
                TotalPages = (total + size - 1) / size,
            });
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException { InnerException: NpgsqlException })
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    internal static Dictionary<string, string[]> Validate(
        string? search,
        int? page,
        int? pageSize,
        out string? term,
        out int pageNumber,
        out int size)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        term = null;
        if (search is not null)
        {
            var trimmed = search.Trim();
            if (trimmed.Length > MaxSearchLength || trimmed.Any(char.IsControl))
            {
                errors["search"] = [$"Search with up to {MaxSearchLength} characters."];
            }
            else if (trimmed.Length > 0)
            {
                term = trimmed.ToLower(CultureInfo.InvariantCulture);
            }
        }

        pageNumber = page ?? 1;
        if (pageNumber < 1 || pageNumber > MaxPage)
        {
            errors["page"] = [$"Page must be between 1 and {MaxPage}."];
        }

        size = pageSize ?? DefaultPageSize;
        if (size < 1 || size > MaxPageSize)
        {
            errors["pageSize"] = [$"Page size must be between 1 and {MaxPageSize}."];
        }

        return errors;
    }

    private static ClinicManagementResult<AdminClinicListResponse> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminClinicListResponse>.Fail(outcome, message, errors);
}
