using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Admin;

/// <summary>
/// Restaurant values a System Administrator sets. Unknown members are refused, so the catalog status, retirement time,
/// actor and ExternalReference (the catalog import's matching key) can never be supplied by a client.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminRestaurantRequest
{
    public string? Name { get; init; }

    /// <summary>Optional; blank clears it.</summary>
    public string? Location { get; init; }
}

public sealed class AdminRestaurantSummary
{
    public Guid RestaurantId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Location { get; init; }

    /// <summary>Set by the catalog import only; shown, never edited here.</summary>
    public string? ExternalReference { get; init; }

    public string CatalogStatus { get; init; } = DomainRules.CatalogStatuses.Active;

    /// <summary>Set by the database when the restaurant is retired; never taken from a client.</summary>
    public DateTime? RetiredAt { get; init; }

    /// <summary>All dishes of the restaurant, whatever their status. Retiring the restaurant keeps every one.</summary>
    public int DishCount { get; init; }
}

public sealed class AdminRestaurantListResponse
{
    public required IReadOnlyList<AdminRestaurantSummary> Items { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>
/// FR-077 Part 9E: System Administrator management of restaurants. Only an active System Administrator (stored role
/// Admin, account Active) may list, create, edit, retire or reactivate restaurants. Restaurants are never deleted and
/// their dishes are never changed here: retiring sets CatalogStatus = Retired and the database
/// (Scripts/ApplyCatalogRetirement.sql) sets RetiredAt itself; a retired restaurant's dishes stop being offered
/// (CatalogAvailability.OfferableDishes) but keep every historical reference. A retired restaurant is not editable,
/// so only reactivation makes it available again. Every change and its AdminAuditLog entry are saved in one
/// SaveChanges inside one transaction; if the audit entry cannot be written, nothing is kept.
/// </summary>
public sealed class AdminRestaurantCatalogService
{
    // Only the Restaurants schema rules: Name varchar(160) NOT NULL, Location text NULL. Names need not be unique
    // (the schema has only a non-unique index).
    public const int MaxNameLength = 160;

    public static class Actions
    {
        public const string Create = "catalog.restaurant.create";
        public const string Update = "catalog.restaurant.update";
        public const string Retire = "catalog.restaurant.retire";
        public const string Reactivate = "catalog.restaurant.reactivate";
    }

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can manage restaurants.";
        public const string Invalid = "Check the restaurant details.";
        public const string InvalidSearch = "The restaurant search is not valid.";
        public const string NotFound = "This restaurant was not found.";
        public const string RetiredEdit = "Reactivate this restaurant before editing it.";
        public const string AlreadyRetired = "This restaurant is already retired.";
        public const string AlreadyActive = "This restaurant is already active.";
        public const string Unavailable = "Restaurants could not be changed right now. Nothing was changed. Try again shortly.";
        public const string ListUnavailable = "Restaurants are unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;

    public AdminRestaurantCatalogService(ITrustedDatabase trusted, AdminAuditService audit)
    {
        _trusted = trusted;
        _audit = audit;
    }

    public async Task<ClinicManagementResult<AdminRestaurantListResponse>> ListAsync(
        Guid adminId,
        string? search,
        string? status,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<AdminRestaurantListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;

            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminRestaurantListResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            var errors = AdminClinicDirectoryService.Validate(search, page, pageSize, out var term, out var pageNumber, out var size);
            string? statusFilter = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                statusFilter = DomainRules.CatalogStatuses.All.SingleOrDefault(
                    value => string.Equals(value, status.Trim(), StringComparison.OrdinalIgnoreCase));
                if (statusFilter is null)
                {
                    errors["status"] = ["Status must be Active or Retired."];
                }
            }

            if (errors.Count > 0)
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminRestaurantListResponse>.Fail(ClinicManagementOutcome.Invalid, Messages.InvalidSearch, errors);
            }

            var query = db.Restaurants.AsNoTracking().AsQueryable();
            if (term is not null)
            {
                // Case-insensitive substring of the name or location; EF passes the term as a parameter (no wildcards).
                query = query.Where(restaurant => restaurant.Name.ToLower().Contains(term)
                    || (restaurant.Location != null && restaurant.Location.ToLower().Contains(term)));
            }

            if (statusFilter is not null)
            {
                query = query.Where(restaurant => restaurant.CatalogStatus == statusFilter);
            }

            var total = await query.CountAsync(cancellationToken);
            var restaurants = await query
                .OrderBy(restaurant => restaurant.Name)
                .ThenBy(restaurant => restaurant.RestaurantID)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .ToListAsync(cancellationToken);
            var dishes = await DishCountsAsync(db, restaurants.Select(restaurant => restaurant.RestaurantID).ToList(), cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return ClinicManagementResult<AdminRestaurantListResponse>.Ok(new AdminRestaurantListResponse
            {
                Items = restaurants.Select(restaurant => Summary(restaurant, dishes.GetValueOrDefault(restaurant.RestaurantID))).ToList(),
                Page = pageNumber,
                PageSize = size,
                TotalCount = total,
                TotalPages = (total + size - 1) / size,
            });
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException { InnerException: NpgsqlException })
        {
            return ClinicManagementResult<AdminRestaurantListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }
    }

    public Task<ClinicManagementResult<AdminRestaurantSummary>> CreateAsync(
        AdminActor actor,
        AdminRestaurantRequest? request,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, null, restaurant =>
        {
            var errors = Validate(request, out var name, out var location);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var created = new Restaurant
            {
                RestaurantID = Guid.NewGuid(),
                Name = name,
                Location = location,
                ExternalReference = null,
                CatalogStatus = DomainRules.CatalogStatuses.Active,
            };
            return new Change(created, Actions.Create, null, Snapshot(created), Added: true);
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminRestaurantSummary>> UpdateAsync(
        AdminActor actor,
        Guid restaurantId,
        AdminRestaurantRequest? request,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, restaurantId, restaurant =>
        {
            // A retired restaurant cannot be edited, so no edit can make it available again; only reactivation can.
            if (restaurant!.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.RetiredEdit);
            }

            var errors = Validate(request, out var name, out var location);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var before = Snapshot(restaurant);
            restaurant.Name = name;
            restaurant.Location = location;
            return new Change(restaurant, Actions.Update, before, Snapshot(restaurant));
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminRestaurantSummary>> RetireAsync(AdminActor actor, Guid restaurantId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, restaurantId, DomainRules.CatalogStatuses.Retired, cancellationToken);

    public Task<ClinicManagementResult<AdminRestaurantSummary>> ReactivateAsync(AdminActor actor, Guid restaurantId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, restaurantId, DomainRules.CatalogStatuses.Active, cancellationToken);

    private Task<ClinicManagementResult<AdminRestaurantSummary>> ChangeStatusAsync(
        AdminActor actor,
        Guid restaurantId,
        string target,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, restaurantId, restaurant =>
        {
            if (restaurant!.CatalogStatus == target)
            {
                return Fail(
                    ClinicManagementOutcome.Conflict,
                    target == DomainRules.CatalogStatuses.Retired ? Messages.AlreadyRetired : Messages.AlreadyActive);
            }

            var before = new JsonObject { ["CatalogStatus"] = restaurant.CatalogStatus };

            // Only the restaurant's status is sent; its dishes are not touched. The database sets or clears RetiredAt.
            restaurant.CatalogStatus = target;
            return new Change(
                restaurant,
                target == DomainRules.CatalogStatuses.Retired ? Actions.Retire : Actions.Reactivate,
                before,
                new JsonObject { ["CatalogStatus"] = target });
        }, cancellationToken);

    private sealed record Change(Restaurant Restaurant, string Action, JsonObject? Before, JsonObject After, bool Added = false);

    /// <summary>
    /// One transaction: active-admin check, the change, then the audit entry, saved together. The step returns either
    /// a failed result or a <see cref="Change"/>.
    /// </summary>
    private async Task<ClinicManagementResult<AdminRestaurantSummary>> MutateAsync(
        AdminActor actor,
        Guid? restaurantId,
        Func<Restaurant?, object> step,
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
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(db, actor.UserId, cancellationToken))
            {
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            Restaurant? restaurant = null;
            if (restaurantId is { } id)
            {
                if (id == Guid.Empty)
                {
                    return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
                }

                restaurant = db.Database.IsRelational()
                    ? await db.Restaurants.FromSqlInterpolated($"SELECT * FROM public.\"Restaurants\" WHERE \"RestaurantID\" = {id} FOR UPDATE")
                        .SingleOrDefaultAsync(cancellationToken)
                    : await db.Restaurants.SingleOrDefaultAsync(item => item.RestaurantID == id, cancellationToken);
                if (restaurant is null)
                {
                    return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
                }
            }

            var outcome = step(restaurant);
            if (outcome is ClinicManagementResult<AdminRestaurantSummary> failed)
            {
                return failed;
            }

            var change = (Change)outcome;
            if (change.Added)
            {
                db.Restaurants.Add(change.Restaurant);
            }

            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(change.Action, DomainRules.AdminAudit.Restaurant, change.Restaurant.RestaurantID.ToString("D"), change.Before, change.After),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted.
                return audit.Outcome == ClinicManagementOutcome.Forbidden
                    ? Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden)
                    : Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
            }

            // Read back what the database stored (RetiredAt is set by its trigger), still inside the transaction.
            var stored = await db.Restaurants.AsNoTracking().SingleAsync(item => item.RestaurantID == change.Restaurant.RestaurantID, cancellationToken);
            var dishes = await DishCountsAsync(db, [stored.RestaurantID], cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminRestaurantSummary>.Ok(Summary(stored, dishes.GetValueOrDefault(stored.RestaurantID)));
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    internal static Dictionary<string, string[]> Validate(AdminRestaurantRequest? request, out string name, out string? location)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        name = request?.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            errors["name"] = ["Enter the restaurant name."];
        }
        else if (name.Length > MaxNameLength)
        {
            errors["name"] = [$"Use up to {MaxNameLength} characters for the restaurant name."];
        }
        else if (name.Any(char.IsControl))
        {
            errors["name"] = ["Remove control characters from the restaurant name."];
        }

        // Location is text in the schema (no length limit); control characters are refused as for other catalog text.
        location = string.IsNullOrWhiteSpace(request?.Location) ? null : request.Location.Trim();
        if (location is not null && location.Any(char.IsControl))
        {
            errors["location"] = ["Remove control characters from the location."];
        }

        return errors;
    }

    private static async Task<Dictionary<Guid, int>> DishCountsAsync(ApplicationDbContext db, List<Guid> restaurantIds, CancellationToken cancellationToken) =>
        await db.RestaurantDishes.AsNoTracking()
            .Where(dish => restaurantIds.Contains(dish.RestaurantID))
            .GroupBy(dish => dish.RestaurantID)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);

    /// <summary>Location (unbounded text) is recorded as length and SHA-256 so the audit entry stays within its size limit.</summary>
    private static JsonObject Snapshot(Restaurant restaurant) => new()
    {
        ["Name"] = restaurant.Name,
        ["LocationLength"] = restaurant.Location?.Length ?? 0,
        ["LocationSha256"] = restaurant.Location is null ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(restaurant.Location))),
    };

    private static AdminRestaurantSummary Summary(Restaurant restaurant, int dishCount) => new()
    {
        RestaurantId = restaurant.RestaurantID,
        Name = restaurant.Name,
        Location = restaurant.Location,
        ExternalReference = restaurant.ExternalReference,
        CatalogStatus = restaurant.CatalogStatus,
        RetiredAt = restaurant.RetiredAt,
        DishCount = dishCount,
    };

    private static ClinicManagementResult<AdminRestaurantSummary> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminRestaurantSummary>.Fail(outcome, message, errors);
}
