using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Admin;

/// <summary>
/// FR-077 user directory (read-only). Each row holds only what administration needs: ID, display name, email,
/// stored role, account status and registration date. No profile, health, photo, payment or credential data is
/// read. Nothing is changed and nothing is audited (BR-114 records changes, not reads).
/// </summary>
public sealed class AdminUserListResponse
{
    public required IReadOnlyList<AdminUserSummary> Items { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

public sealed class AdminUserSummary
{
    public Guid UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string AccountStatus { get; init; } = string.Empty;
    public DateTime RegisteredAt { get; init; }
}

public sealed class AdminUserDirectoryService
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;
    public const int MaxPage = 10_000;
    public const int MaxSearchLength = 100;

    /// <summary>
    /// The displayed account status. Suspended: the stored Users.AccountStatus is Suspended (FR-077 Part 5); it takes
    /// precedence. DeletionRequested: not suspended, and the account has an open deletion request (FR-004:
    /// Unreviewed, Pending, Processing or Failed; FR-004 itself is unchanged). Otherwise Active.
    /// </summary>
    public static class AccountStatuses
    {
        public const string Active = "Active";
        public const string DeletionRequested = "DeletionRequested";
        public const string Suspended = "Suspended";
        public static readonly string[] All = [Active, DeletionRequested, Suspended];
    }

    internal static readonly string[] OpenDeletionStatuses =
    [
        DeletionRequestStatuses.Unreviewed,
        DeletionRequestStatuses.Pending,
        DeletionRequestStatuses.Processing,
        DeletionRequestStatuses.Failed,
    ];

    public static class Messages
    {
        public const string Forbidden = "Only a System Administrator can view platform users.";
        public const string Invalid = "The user search is not valid.";
        public const string Unavailable = "The user list is unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;

    public AdminUserDirectoryService(ITrustedDatabase trusted) => _trusted = trusted;

    /// <param name="adminId">From the validated access token only; the stored role is checked here.</param>
    public async Task<ClinicManagementResult<AdminUserListResponse>> ListAsync(
        Guid adminId,
        string? search,
        string? role,
        string? status,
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

            var errors = Validate(search, role, status, page, pageSize, out var term, out var pageNumber, out var size);
            if (errors.Count > 0)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var openDeletion = db.AccountDeletionRequests.AsNoTracking()
                .Where(request => request.UserID != null && OpenDeletionStatuses.Contains(request.Status));
            var query = db.Users.AsNoTracking().AsQueryable();
            if (term is not null)
            {
                // Case-insensitive substring of name or email; EF escapes the term (no wildcard injection).
                query = query.Where(user => user.FullName.ToLower().Contains(term) || user.Email.ToLower().Contains(term));
            }

            if (role is not null)
            {
                query = query.Where(user => user.Role == role);
            }

            const string suspended = DomainRules.AccountStatuses.Suspended;
            if (status == AccountStatuses.Suspended)
            {
                query = query.Where(user => user.AccountStatus == suspended);
            }
            else if (status == AccountStatuses.DeletionRequested)
            {
                query = query.Where(user => user.AccountStatus != suspended && openDeletion.Any(request => request.UserID == user.UserID));
            }
            else if (status == AccountStatuses.Active)
            {
                query = query.Where(user => user.AccountStatus != suspended && !openDeletion.Any(request => request.UserID == user.UserID));
            }

            var total = await query.CountAsync(cancellationToken);
            var rows = await query
                .OrderByDescending(user => user.CreatedAt)
                .ThenBy(user => user.UserID)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .Select(user => new
                {
                    user.UserID,
                    user.FullName,
                    user.Email,
                    user.Role,
                    user.CreatedAt,
                    Suspended = user.AccountStatus == suspended,
                    DeletionRequested = openDeletion.Any(request => request.UserID == user.UserID),
                })
                .ToListAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return ClinicManagementResult<AdminUserListResponse>.Ok(new AdminUserListResponse
            {
                Items = rows.Select(row => new AdminUserSummary
                {
                    UserId = row.UserID,
                    DisplayName = row.FullName,
                    Email = row.Email,
                    Role = row.Role,
                    AccountStatus = row.Suspended
                        ? AccountStatuses.Suspended
                        : row.DeletionRequested ? AccountStatuses.DeletionRequested : AccountStatuses.Active,
                    RegisteredAt = DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc),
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
        string? role,
        string? status,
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

        if (role is not null && !DomainRules.Roles.All.Contains(role, StringComparer.Ordinal))
        {
            errors["role"] = [$"Role must be one of {string.Join(", ", DomainRules.Roles.All)}."];
        }

        if (status is not null && !AccountStatuses.All.Contains(status, StringComparer.Ordinal))
        {
            errors["status"] = [$"Status must be one of {string.Join(", ", AccountStatuses.All)}."];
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

    private static ClinicManagementResult<AdminUserListResponse> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminUserListResponse>.Fail(outcome, message, errors);
}
