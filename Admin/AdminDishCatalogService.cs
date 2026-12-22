using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Admin;

/// <summary>Dish values a System Administrator sets on create and edit.</summary>
public abstract class AdminDishValues
{
    public string? Name { get; init; }
    public decimal? EstimatedCalories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }

    /// <summary>Optional; when present, Currency is required too (CK_RestaurantDishes_PriceCurrency).</summary>
    public decimal? Price { get; init; }

    /// <summary>Three upper-case letters (CK_RestaurantDishes_CurrencyCode), only together with Price.</summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Create: required, possibly empty, so allergens are always declared deliberately (recommendations filter dishes
    /// by them). Edit: null keeps the current allergens; a list replaces them.
    /// </summary>
    public IReadOnlyList<Guid>? AllergenIds { get; init; }
}

/// <summary>A new dish and the restaurant it belongs to. Unknown members (status, actor, timestamps) are refused.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminDishCreateRequest : AdminDishValues
{
    public Guid? RestaurantId { get; init; }
}

/// <summary>An edit. The restaurant cannot be changed, so it is not a member (and is refused like any unknown member).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminDishRequest : AdminDishValues
{
}

public sealed class AdminDishSummary
{
    public Guid DishId { get; init; }
    public Guid RestaurantId { get; init; }
    public string RestaurantName { get; init; } = string.Empty;
    public string RestaurantCatalogStatus { get; init; } = DomainRules.CatalogStatuses.Active;
    public string Name { get; init; } = string.Empty;
    public decimal? EstimatedCalories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public decimal? Price { get; init; }
    public string? Currency { get; init; }
    public DateTime LastUpdatedAt { get; init; }
    public string CatalogStatus { get; init; } = DomainRules.CatalogStatuses.Active;

    /// <summary>Set by the database when the dish is retired; never taken from a client.</summary>
    public DateTime? RetiredAt { get; init; }

    public IReadOnlyList<AdminFoodAllergen> Allergens { get; init; } = [];
}

public sealed class AdminDishListResponse
{
    public required IReadOnlyList<AdminDishSummary> Items { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>
/// FR-077 Part 9E: System Administrator management of restaurant dishes. Only an active System Administrator (stored
/// role Admin, account Active) may list, create, edit, retire or reactivate dishes. Dishes are never deleted and never
/// move to another restaurant. Retiring sets CatalogStatus = Retired and the database
/// (Scripts/ApplyCatalogRetirement.sql) sets RetiredAt itself. A dish cannot be created, edited or reactivated while its
/// restaurant is retired: the restaurant row is locked FOR SHARE first, so a concurrent restaurant retirement (which
/// locks it FOR UPDATE) either finishes before the check or waits for this change; the database trigger
/// protect_catalog_dish_restaurant enforces the same rule for every login. A dish's name cannot be changed (the
/// catalog import matches dishes by name). Every change and its AdminAuditLog
/// entry are saved in one SaveChanges inside one transaction; if the audit entry cannot be written, nothing is kept.
/// </summary>
public sealed class AdminDishCatalogService
{
    // Only the RestaurantDishes schema rules: Name varchar(160) NOT NULL; nutrients numeric(8,2) NULL or >= 0;
    // Price numeric(10,2) NULL or >= 0; Currency char(3) ^[A-Z]{3}$, present exactly when Price is. Names need not be
    // unique (no unique index). MaxAllergens only bounds the request size, as for foods.
    public const int MaxNameLength = 160;
    public const decimal MaxPrice = 99999999.99m;
    public const int MaxAllergens = AdminFoodCatalogService.MaxAllergens;

    public static class Actions
    {
        public const string Create = "catalog.dish.create";
        public const string Update = "catalog.dish.update";
        public const string Retire = "catalog.dish.retire";
        public const string Reactivate = "catalog.dish.reactivate";
    }

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can manage restaurant dishes.";
        public const string Invalid = "Check the dish details.";
        public const string InvalidSearch = "The dish search is not valid.";
        public const string NotFound = "This dish was not found.";
        public const string RestaurantNotFound = "This restaurant was not found.";
        public const string RestaurantRetired = "This restaurant is retired. Reactivate the restaurant first.";
        public const string RetiredEdit = "Reactivate this dish before editing it.";
        public const string RenameBlocked =
            "A dish's name can't be changed: the restaurant catalog import recognises dishes by their name. Retire this dish and create a new one instead.";
        public const string AlreadyRetired = "This dish is already retired.";
        public const string AlreadyActive = "This dish is already active.";
        public const string Unavailable = "Restaurant dishes could not be changed right now. Nothing was changed. Try again shortly.";
        public const string ListUnavailable = "Restaurant dishes are unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;
    private readonly TimeProvider _clock;

    public AdminDishCatalogService(ITrustedDatabase trusted, AdminAuditService audit, TimeProvider clock)
    {
        _trusted = trusted;
        _audit = audit;
        _clock = clock;
    }

    public async Task<ClinicManagementResult<AdminDishListResponse>> ListAsync(
        Guid adminId,
        string? search,
        Guid? restaurantId,
        string? status,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<AdminDishListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;

            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminDishListResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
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

            if (restaurantId == Guid.Empty)
            {
                errors["restaurantId"] = ["Choose a restaurant."];
            }

            if (errors.Count > 0)
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminDishListResponse>.Fail(ClinicManagementOutcome.Invalid, Messages.InvalidSearch, errors);
            }

            var query = db.RestaurantDishes.AsNoTracking().AsQueryable();
            if (term is not null)
            {
                // Case-insensitive substring of the dish name; EF passes the term as a parameter (no wildcards).
                query = query.Where(dish => dish.Name.ToLower().Contains(term));
            }

            if (restaurantId is { } restaurantFilter)
            {
                query = query.Where(dish => dish.RestaurantID == restaurantFilter);
            }

            if (statusFilter is not null)
            {
                query = query.Where(dish => dish.CatalogStatus == statusFilter);
            }

            var total = await query.CountAsync(cancellationToken);
            var dishes = await query
                .OrderBy(dish => dish.Name)
                .ThenBy(dish => dish.DishID)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .ToListAsync(cancellationToken);
            var summaries = await SummariesAsync(db, dishes, cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return ClinicManagementResult<AdminDishListResponse>.Ok(new AdminDishListResponse
            {
                Items = summaries,
                Page = pageNumber,
                PageSize = size,
                TotalCount = total,
                TotalPages = (total + size - 1) / size,
            });
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException { InnerException: NpgsqlException })
        {
            return ClinicManagementResult<AdminDishListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }
    }

    public Task<ClinicManagementResult<AdminDishSummary>> CreateAsync(
        AdminActor actor,
        AdminDishCreateRequest? request,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, null, request?.RestaurantId, async (db, dish, restaurant, ct) =>
        {
            var errors = Validate(request, creating: true, out var values);
            if (request?.RestaurantId is null || request.RestaurantId == Guid.Empty)
            {
                errors["restaurantId"] = ["Choose a restaurant."];
            }

            await ValidateAllergensAsync(db, values.AllergenIds, errors, ct);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            if (restaurant is null)
            {
                return Fail(ClinicManagementOutcome.NotFound, Messages.RestaurantNotFound);
            }

            if (restaurant.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.RestaurantRetired);
            }

            var created = new RestaurantDish
            {
                DishID = Guid.NewGuid(),
                RestaurantID = restaurant.RestaurantID,
                CatalogStatus = DomainRules.CatalogStatuses.Active,
            };
            Apply(created, values);
            db.RestaurantDishes.Add(created);
            foreach (var allergenId in values.AllergenIds!)
            {
                db.DishAllergens.Add(new DishAllergen { DishID = created.DishID, AllergenID = allergenId });
            }

            return new Change(created, Actions.Create, null, Snapshot(created, values.AllergenIds));
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminDishSummary>> UpdateAsync(
        AdminActor actor,
        Guid dishId,
        AdminDishRequest? request,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, dishId, null, async (db, dish, restaurant, ct) =>
        {
            if (dish!.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.RetiredEdit);
            }

            if (restaurant!.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.RestaurantRetired);
            }

            var errors = Validate(request, creating: false, out var values);
            await ValidateAllergensAsync(db, values.AllergenIds, errors, ct);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            // FR-077 Part 9E decision: the catalog import matches a dish by its ID or else by restaurant and exact name,
            // so renaming could make a later import create a duplicate. Until a stable external dish key exists the
            // name is fixed; every other value stays editable.
            if (!string.Equals(values.Name, dish.Name, StringComparison.Ordinal))
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.RenameBlocked);
            }

            var currentLinks = await db.DishAllergens.Where(link => link.DishID == dish.DishID).ToListAsync(ct);
            var currentIds = currentLinks.Select(link => link.AllergenID).Order().ToList();
            var before = Snapshot(dish, currentIds);

            // RestaurantID and DishID (the import's matching keys) are never changed here.
            Apply(dish, values);
            IReadOnlyList<Guid> nextIds = currentIds;
            if (values.AllergenIds is { } allergenIds)
            {
                // Replaces the allergen links only when a list is sent; the dish row itself is never removed.
                db.DishAllergens.RemoveRange(currentLinks.Where(link => !allergenIds.Contains(link.AllergenID)));
                foreach (var allergenId in allergenIds.Where(id => !currentIds.Contains(id)))
                {
                    db.DishAllergens.Add(new DishAllergen { DishID = dish.DishID, AllergenID = allergenId });
                }

                nextIds = allergenIds;
            }

            return new Change(dish, Actions.Update, before, Snapshot(dish, nextIds));
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminDishSummary>> RetireAsync(AdminActor actor, Guid dishId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, dishId, DomainRules.CatalogStatuses.Retired, cancellationToken);

    public Task<ClinicManagementResult<AdminDishSummary>> ReactivateAsync(AdminActor actor, Guid dishId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, dishId, DomainRules.CatalogStatuses.Active, cancellationToken);

    private Task<ClinicManagementResult<AdminDishSummary>> ChangeStatusAsync(
        AdminActor actor,
        Guid dishId,
        string target,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, dishId, null, (db, dish, restaurant, _) =>
        {
            if (dish!.CatalogStatus == target)
            {
                return Task.FromResult<object>(Fail(
                    ClinicManagementOutcome.Conflict,
                    target == DomainRules.CatalogStatuses.Retired ? Messages.AlreadyRetired : Messages.AlreadyActive));
            }

            // A dish of a retired restaurant can still be retired, but never reactivated until the restaurant is.
            if (target == DomainRules.CatalogStatuses.Active && restaurant!.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                return Task.FromResult<object>(Fail(ClinicManagementOutcome.Conflict, Messages.RestaurantRetired));
            }

            var before = new JsonObject { ["CatalogStatus"] = dish.CatalogStatus };

            // Only the status is sent (menu values and LastUpdatedAt are unchanged). The database sets or clears RetiredAt.
            dish.CatalogStatus = target;
            return Task.FromResult<object>(new Change(
                dish,
                target == DomainRules.CatalogStatuses.Retired ? Actions.Retire : Actions.Reactivate,
                before,
                new JsonObject { ["CatalogStatus"] = target }));
        }, cancellationToken);

    private sealed record Change(RestaurantDish Dish, string Action, JsonObject? Before, JsonObject After);

    internal sealed record Values(
        string Name,
        decimal? Calories,
        decimal? Protein,
        decimal? Carbs,
        decimal? Fat,
        decimal? Price,
        string? Currency,
        IReadOnlyList<Guid>? AllergenIds,
        DateTime Now);

    /// <summary>
    /// One transaction: active-admin check, the dish (FOR UPDATE) and its restaurant (FOR SHARE), the change, then the
    /// audit entry, saved together. For a new dish the restaurant comes from the request. The step returns either a
    /// failed result or a <see cref="Change"/>.
    /// </summary>
    private async Task<ClinicManagementResult<AdminDishSummary>> MutateAsync(
        AdminActor actor,
        Guid? dishId,
        Guid? newDishRestaurantId,
        Func<ApplicationDbContext, RestaurantDish?, Restaurant?, CancellationToken, Task<object>> step,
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
            var relational = db.Database.IsRelational();

            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(db, actor.UserId, cancellationToken))
            {
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            RestaurantDish? dish = null;
            var restaurantId = newDishRestaurantId;
            if (dishId is { } id)
            {
                if (id == Guid.Empty)
                {
                    return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
                }

                dish = relational
                    ? await db.RestaurantDishes.FromSqlInterpolated($"SELECT * FROM public.\"RestaurantDishes\" WHERE \"DishID\" = {id} FOR UPDATE")
                        .SingleOrDefaultAsync(cancellationToken)
                    : await db.RestaurantDishes.SingleOrDefaultAsync(item => item.DishID == id, cancellationToken);
                if (dish is null)
                {
                    return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
                }

                restaurantId = dish.RestaurantID;
            }

            Restaurant? restaurant = null;
            if (restaurantId is { } parent && parent != Guid.Empty)
            {
                // FOR SHARE: a concurrent restaurant retirement waits for this change, or this check sees it.
                restaurant = relational
                    ? await db.Restaurants.FromSqlInterpolated($"SELECT * FROM public.\"Restaurants\" WHERE \"RestaurantID\" = {parent} FOR SHARE")
                        .AsNoTracking()
                        .SingleOrDefaultAsync(cancellationToken)
                    : await db.Restaurants.AsNoTracking().SingleOrDefaultAsync(item => item.RestaurantID == parent, cancellationToken);
            }

            var outcome = await step(db, dish, restaurant, cancellationToken);
            if (outcome is ClinicManagementResult<AdminDishSummary> failed)
            {
                return failed;
            }

            var change = (Change)outcome;
            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(change.Action, DomainRules.AdminAudit.RestaurantDish, change.Dish.DishID.ToString("D"), change.Before, change.After),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted. Conflict: a database
                // trigger (protect_catalog_dish_restaurant) refused because the restaurant was retired meanwhile.
                return audit.Outcome switch
                {
                    ClinicManagementOutcome.Forbidden => Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden),
                    ClinicManagementOutcome.Conflict => Fail(ClinicManagementOutcome.Conflict, Messages.RestaurantRetired),
                    _ => Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable),
                };
            }

            // Read back what the database stored (RetiredAt is set by its trigger), still inside the transaction.
            var stored = await db.RestaurantDishes.AsNoTracking().SingleAsync(item => item.DishID == change.Dish.DishID, cancellationToken);
            var summary = (await SummariesAsync(db, [stored], cancellationToken)).Single();
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminDishSummary>.Ok(summary);
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    internal Dictionary<string, string[]> Validate(AdminDishValues? request, bool creating, out Values values)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var name = request?.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            errors["name"] = ["Enter the dish name."];
        }
        else if (name.Length > MaxNameLength)
        {
            errors["name"] = [$"Use up to {MaxNameLength} characters for the dish name."];
        }
        else if (name.Any(char.IsControl))
        {
            errors["name"] = ["Remove control characters from the dish name."];
        }

        AdminFoodCatalogService.Nutrient(request?.EstimatedCalories, "estimatedCalories", errors);
        AdminFoodCatalogService.Nutrient(request?.ProteinG, "proteinG", errors);
        AdminFoodCatalogService.Nutrient(request?.CarbsG, "carbsG", errors);
        AdminFoodCatalogService.Nutrient(request?.FatG, "fatG", errors);

        if (request?.Price is { } price && (price < 0 || price > MaxPrice || decimal.Round(price, 2) != price))
        {
            errors["price"] = ["Use a price from 0 with up to 2 decimals."];
        }

        var currency = string.IsNullOrWhiteSpace(request?.Currency) ? null : request.Currency.Trim();
        if (currency is not null && !(currency.Length == 3 && currency.All(c => c is >= 'A' and <= 'Z')))
        {
            errors["currency"] = ["Use a three-letter upper-case currency code, such as USD."];
        }
        else if ((request?.Price is null) != (currency is null))
        {
            errors["currency"] = ["Give a price and its currency together, or neither."];
        }

        if (creating && request?.AllergenIds is null)
        {
            errors["allergenIds"] = ["Declare the dish's allergens (an empty list when it has none)."];
        }
        else if (request?.AllergenIds is { } ids && (ids.Count > MaxAllergens || ids.Any(id => id == Guid.Empty)))
        {
            errors["allergenIds"] = [$"Choose up to {MaxAllergens} known allergens."];
        }

        values = new Values(name, request?.EstimatedCalories, request?.ProteinG, request?.CarbsG, request?.FatG, request?.Price, currency,
            request?.AllergenIds?.Distinct().Order().ToList(), _clock.GetUtcNow().UtcDateTime);
        return errors;
    }

    private static void Apply(RestaurantDish dish, Values values)
    {
        dish.Name = values.Name;
        dish.EstimatedCalories = values.Calories;
        dish.ProteinG = values.Protein;
        dish.CarbsG = values.Carbs;
        dish.FatG = values.Fat;
        dish.Price = values.Price;
        dish.Currency = values.Currency;
        // The menu values were last updated now (server clock; never taken from a client).
        dish.LastUpdatedAt = values.Now;
    }

    private static async Task ValidateAllergensAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid>? ids,
        Dictionary<string, string[]> errors,
        CancellationToken cancellationToken)
    {
        if (ids is null || errors.ContainsKey("allergenIds"))
        {
            return;
        }

        var known = await db.Allergens.AsNoTracking().CountAsync(allergen => ids.Contains(allergen.AllergenID), cancellationToken);
        if (known != ids.Count)
        {
            errors["allergenIds"] = [$"Choose up to {MaxAllergens} known allergens."];
        }
    }

    private static async Task<List<AdminDishSummary>> SummariesAsync(
        ApplicationDbContext db,
        List<RestaurantDish> dishes,
        CancellationToken cancellationToken)
    {
        var dishIds = dishes.Select(dish => dish.DishID).ToList();
        var restaurantIds = dishes.Select(dish => dish.RestaurantID).Distinct().ToList();
        var restaurants = await db.Restaurants.AsNoTracking()
            .Where(restaurant => restaurantIds.Contains(restaurant.RestaurantID))
            .ToDictionaryAsync(restaurant => restaurant.RestaurantID, cancellationToken);
        var rows = await (
            from link in db.DishAllergens.AsNoTracking()
            join allergen in db.Allergens.AsNoTracking() on link.AllergenID equals allergen.AllergenID
            where dishIds.Contains(link.DishID)
            select new { link.DishID, allergen.AllergenID, allergen.Name })
            .ToListAsync(cancellationToken);
        var allergens = rows
            .GroupBy(row => row.DishID)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(row => row.Name, StringComparer.Ordinal)
                    .Select(row => new AdminFoodAllergen { AllergenId = row.AllergenID, Name = row.Name })
                    .ToList());

        return dishes.Select(dish =>
        {
            var restaurant = restaurants.GetValueOrDefault(dish.RestaurantID);
            return new AdminDishSummary
            {
                DishId = dish.DishID,
                RestaurantId = dish.RestaurantID,
                RestaurantName = restaurant?.Name ?? string.Empty,
                RestaurantCatalogStatus = restaurant?.CatalogStatus ?? DomainRules.CatalogStatuses.Retired,
                Name = dish.Name,
                EstimatedCalories = dish.EstimatedCalories,
                ProteinG = dish.ProteinG,
                CarbsG = dish.CarbsG,
                FatG = dish.FatG,
                Price = dish.Price,
                Currency = dish.Currency,
                LastUpdatedAt = dish.LastUpdatedAt,
                CatalogStatus = dish.CatalogStatus,
                RetiredAt = dish.RetiredAt,
                Allergens = allergens.GetValueOrDefault(dish.DishID, []),
            };
        }).ToList();
    }

    private static JsonObject Snapshot(RestaurantDish dish, IEnumerable<Guid> allergenIds) => new()
    {
        ["RestaurantID"] = dish.RestaurantID.ToString("D"),
        ["Name"] = dish.Name,
        ["EstimatedCalories"] = dish.EstimatedCalories,
        ["ProteinG"] = dish.ProteinG,
        ["CarbsG"] = dish.CarbsG,
        ["FatG"] = dish.FatG,
        ["Price"] = dish.Price,
        ["Currency"] = dish.Currency,
        ["AllergenIds"] = new JsonArray(allergenIds.Order().Select(id => (JsonNode?)JsonValue.Create(id.ToString("D"))).ToArray()),
    };

    private static ClinicManagementResult<AdminDishSummary> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminDishSummary>.Fail(outcome, message, errors);
}
