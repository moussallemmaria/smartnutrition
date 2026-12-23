using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Admin;

/// <summary>Food values a System Administrator sets. Unknown members are refused.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminFoodRequest
{
    public string? Name { get; init; }
    public decimal? CaloriesPer100g { get; init; }
    public decimal? ProteinPer100g { get; init; }
    public decimal? CarbsPer100g { get; init; }
    public decimal? FatPer100g { get; init; }

    /// <summary>
    /// Create: required, possibly empty, so allergens are always declared deliberately. Edit: null keeps the current
    /// allergens; a list replaces them.
    /// </summary>
    public IReadOnlyList<Guid>? AllergenIds { get; init; }
}

public sealed class AdminFoodAllergen
{
    public Guid AllergenId { get; init; }
    public string Name { get; init; } = string.Empty;
}

public sealed class AdminFoodSummary
{
    public Guid FoodId { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal? CaloriesPer100g { get; init; }
    public decimal? ProteinPer100g { get; init; }
    public decimal? CarbsPer100g { get; init; }
    public decimal? FatPer100g { get; init; }
    public string CatalogStatus { get; init; } = DomainRules.CatalogStatuses.Active;

    /// <summary>Set by the database when the food is retired; never taken from a client.</summary>
    public DateTime? RetiredAt { get; init; }

    public IReadOnlyList<AdminFoodAllergen> Allergens { get; init; } = [];
}

public sealed class AdminFoodListResponse
{
    public required IReadOnlyList<AdminFoodSummary> Items { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>
/// FR-077 Part 9B: System Administrator management of the food catalog. Only an active System Administrator (stored
/// role Admin, account Active) may list, create, edit, retire or reactivate foods. Foods are never deleted: retiring
/// sets CatalogStatus = Retired and the database (Scripts/ApplyCatalogRetirement.sql) sets RetiredAt itself, for the
/// trusted backend acting for a declared System Administrator only. Every change and its AdminAuditLog entry are saved
/// in one SaveChanges inside one transaction; if the audit entry cannot be written, nothing is kept.
/// </summary>
public sealed class AdminFoodCatalogService
{
    public const int DefaultPageSize = AdminUserDirectoryService.DefaultPageSize;
    public const int MaxPageSize = AdminUserDirectoryService.MaxPageSize;
    public const int MaxPage = AdminUserDirectoryService.MaxPage;
    public const int MaxSearchLength = AdminUserDirectoryService.MaxSearchLength;

    // Only the Foods schema rules (FR-077 sets no other limits): Name varchar(160) NOT NULL; nutrients numeric(8,2),
    // NULL or >= 0 (CK_Foods_*). Names need not be unique (the schema has no unique index). MaxAllergens only bounds
    // the request size.
    public const int MaxNameLength = 160;
    public const decimal MaxNutrient = 999999.99m;
    public const int MaxAllergens = 30;

    public static class Actions
    {
        public const string Create = "catalog.food.create";
        public const string Update = "catalog.food.update";
        public const string Retire = "catalog.food.retire";
        public const string Reactivate = "catalog.food.reactivate";
    }

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can manage the food catalog.";
        public const string Invalid = "Check the food details.";
        public const string InvalidSearch = "The food search is not valid.";
        public const string NotFound = "This food was not found.";
        public const string RetiredEdit = "Reactivate this food before editing it.";
        public const string AlreadyRetired = "This food is already retired.";
        public const string AlreadyActive = "This food is already active.";
        public const string Unavailable = "The food catalog could not be changed right now. Nothing was changed. Try again shortly.";
        public const string ListUnavailable = "The food catalog is unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;

    public AdminFoodCatalogService(ITrustedDatabase trusted, AdminAuditService audit)
    {
        _trusted = trusted;
        _audit = audit;
    }

    public async Task<ClinicManagementResult<AdminFoodListResponse>> ListAsync(
        Guid adminId,
        string? search,
        string? status,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<AdminFoodListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;

            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await IsActiveAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminFoodListResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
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
                return ClinicManagementResult<AdminFoodListResponse>.Fail(ClinicManagementOutcome.Invalid, Messages.InvalidSearch, errors);
            }

            var query = db.Foods.AsNoTracking().AsQueryable();
            if (term is not null)
            {
                // Case-insensitive substring of the name; EF passes the term as a parameter (no wildcards).
                query = query.Where(food => food.Name.ToLower().Contains(term));
            }

            if (statusFilter is not null)
            {
                query = query.Where(food => food.CatalogStatus == statusFilter);
            }

            var total = await query.CountAsync(cancellationToken);
            var foods = await query
                .OrderBy(food => food.Name)
                .ThenBy(food => food.FoodID)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .ToListAsync(cancellationToken);
            var allergens = await AllergensAsync(db, foods.Select(food => food.FoodID).ToList(), cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return ClinicManagementResult<AdminFoodListResponse>.Ok(new AdminFoodListResponse
            {
                Items = foods.Select(food => Summary(food, allergens.GetValueOrDefault(food.FoodID, []))).ToList(),
                Page = pageNumber,
                PageSize = size,
                TotalCount = total,
                TotalPages = (total + size - 1) / size,
            });
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException { InnerException: NpgsqlException })
        {
            return ClinicManagementResult<AdminFoodListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }
    }

    public Task<ClinicManagementResult<AdminFoodSummary>> CreateAsync(
        AdminActor actor,
        AdminFoodRequest? request,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, null, async (db, food, ct) =>
        {
            var errors = Validate(request, creating: true, out var values);
            var allergenIds = await ValidateAllergensAsync(db, values.AllergenIds, errors, ct);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var created = new Food
            {
                FoodID = Guid.NewGuid(),
                Name = values.Name,
                CaloriesPer100g = values.Calories,
                ProteinPer100g = values.Protein,
                CarbsPer100g = values.Carbs,
                FatPer100g = values.Fat,
                CatalogStatus = DomainRules.CatalogStatuses.Active,
            };
            db.Foods.Add(created);
            foreach (var allergenId in allergenIds!)
            {
                db.FoodAllergens.Add(new FoodAllergen { FoodID = created.FoodID, AllergenID = allergenId });
            }

            return new Change(created, Actions.Create, null, Snapshot(created, allergenIds));
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminFoodSummary>> UpdateAsync(
        AdminActor actor,
        Guid foodId,
        AdminFoodRequest? request,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, foodId, async (db, food, ct) =>
        {
            if (food!.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.RetiredEdit);
            }

            var errors = Validate(request, creating: false, out var values);
            var allergenIds = await ValidateAllergensAsync(db, values.AllergenIds, errors, ct);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var currentLinks = await db.FoodAllergens.Where(link => link.FoodID == food.FoodID).ToListAsync(ct);
            var currentIds = currentLinks.Select(link => link.AllergenID).Order().ToList();
            var before = Snapshot(food, currentIds);

            food.Name = values.Name;
            food.CaloriesPer100g = values.Calories;
            food.ProteinPer100g = values.Protein;
            food.CarbsPer100g = values.Carbs;
            food.FatPer100g = values.Fat;
            IReadOnlyList<Guid> nextIds = currentIds;
            if (allergenIds is not null)
            {
                // Replaces the allergen links only when a list is sent; the food row itself is never removed.
                db.FoodAllergens.RemoveRange(currentLinks.Where(link => !allergenIds.Contains(link.AllergenID)));
                foreach (var allergenId in allergenIds.Where(id => !currentIds.Contains(id)))
                {
                    db.FoodAllergens.Add(new FoodAllergen { FoodID = food.FoodID, AllergenID = allergenId });
                }

                nextIds = allergenIds;
            }

            return new Change(food, Actions.Update, before, Snapshot(food, nextIds));
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminFoodSummary>> RetireAsync(AdminActor actor, Guid foodId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, foodId, DomainRules.CatalogStatuses.Retired, cancellationToken);

    public Task<ClinicManagementResult<AdminFoodSummary>> ReactivateAsync(AdminActor actor, Guid foodId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, foodId, DomainRules.CatalogStatuses.Active, cancellationToken);

    private Task<ClinicManagementResult<AdminFoodSummary>> ChangeStatusAsync(
        AdminActor actor,
        Guid foodId,
        string target,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, foodId, (db, food, _) =>
        {
            if (food!.CatalogStatus == target)
            {
                return Task.FromResult<object>(Fail(
                    ClinicManagementOutcome.Conflict,
                    target == DomainRules.CatalogStatuses.Retired ? Messages.AlreadyRetired : Messages.AlreadyActive));
            }

            var before = new JsonObject { ["CatalogStatus"] = food.CatalogStatus };

            // Only the status is sent. The database sets or clears RetiredAt (no client or server clock is trusted here).
            food.CatalogStatus = target;
            return Task.FromResult<object>(new Change(
                food,
                target == DomainRules.CatalogStatuses.Retired ? Actions.Retire : Actions.Reactivate,
                before,
                new JsonObject { ["CatalogStatus"] = target }));
        }, cancellationToken);

    private sealed record Change(Food Food, string Action, JsonObject? Before, JsonObject After);

    internal sealed record Values(string Name, decimal? Calories, decimal? Protein, decimal? Carbs, decimal? Fat, IReadOnlyList<Guid>? AllergenIds);

    /// <summary>
    /// One transaction: active-admin check, the change, then the audit entry, saved together. The step returns either
    /// a failed result or a <see cref="Change"/>.
    /// </summary>
    private async Task<ClinicManagementResult<AdminFoodSummary>> MutateAsync(
        AdminActor actor,
        Guid? foodId,
        Func<ApplicationDbContext, Food?, CancellationToken, Task<object>> step,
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
            if (!await IsActiveAdminAsync(db, actor.UserId, cancellationToken))
            {
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            Food? food = null;
            if (foodId is { } id)
            {
                if (id == Guid.Empty)
                {
                    return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
                }

                food = relational
                    ? await db.Foods.FromSqlInterpolated($"SELECT * FROM public.\"Foods\" WHERE \"FoodID\" = {id} FOR UPDATE")
                        .SingleOrDefaultAsync(cancellationToken)
                    : await db.Foods.SingleOrDefaultAsync(item => item.FoodID == id, cancellationToken);
                if (food is null)
                {
                    return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
                }
            }

            var outcome = await step(db, food, cancellationToken);
            if (outcome is ClinicManagementResult<AdminFoodSummary> failed)
            {
                return failed;
            }

            var change = (Change)outcome;
            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(change.Action, DomainRules.AdminAudit.Food, change.Food.FoodID.ToString("D"), change.Before, change.After),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted.
                return audit.Outcome == ClinicManagementOutcome.Forbidden
                    ? Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden)
                    : Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
            }

            // Read back what the database stored (RetiredAt is set by its trigger), still inside the transaction.
            var stored = await db.Foods.AsNoTracking().SingleAsync(item => item.FoodID == change.Food.FoodID, cancellationToken);
            var allergens = await AllergensAsync(db, [stored.FoodID], cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminFoodSummary>.Ok(Summary(stored, allergens.GetValueOrDefault(stored.FoodID, [])));
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    internal static Dictionary<string, string[]> Validate(AdminFoodRequest? request, bool creating, out Values values)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var name = request?.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            errors["name"] = ["Enter the food name."];
        }
        else if (name.Length > MaxNameLength)
        {
            errors["name"] = [$"Use up to {MaxNameLength} characters for the food name."];
        }
        else if (name.Any(char.IsControl))
        {
            errors["name"] = ["Remove control characters from the food name."];
        }

        Nutrient(request?.CaloriesPer100g, "caloriesPer100g", errors);
        Nutrient(request?.ProteinPer100g, "proteinPer100g", errors);
        Nutrient(request?.CarbsPer100g, "carbsPer100g", errors);
        Nutrient(request?.FatPer100g, "fatPer100g", errors);

        if (creating && request?.AllergenIds is null)
        {
            errors["allergenIds"] = ["Declare the food's allergens (an empty list when it has none)."];
        }
        else if (request?.AllergenIds is { } ids && (ids.Count > MaxAllergens || ids.Any(id => id == Guid.Empty)))
        {
            errors["allergenIds"] = [$"Choose up to {MaxAllergens} known allergens."];
        }

        values = new Values(name, request?.CaloriesPer100g, request?.ProteinPer100g, request?.CarbsPer100g, request?.FatPer100g,
            request?.AllergenIds?.Distinct().Order().ToList());
        return errors;
    }

    /// <summary>The numeric(8,2) NULL-or-non-negative schema rule shared by catalog nutrients.</summary>
    internal static void Nutrient(decimal? value, string key, Dictionary<string, string[]> errors)
    {
        if (value is not { } amount)
        {
            return;
        }

        if (amount < 0 || amount > MaxNutrient || decimal.Round(amount, 2) != amount)
        {
            errors[key] = ["Use a number from 0 with up to 2 decimals."];
        }
    }

    private static async Task<IReadOnlyList<Guid>?> ValidateAllergensAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid>? ids,
        Dictionary<string, string[]> errors,
        CancellationToken cancellationToken)
    {
        if (ids is null || errors.ContainsKey("allergenIds"))
        {
            return ids;
        }

        var known = await db.Allergens.AsNoTracking().CountAsync(allergen => ids.Contains(allergen.AllergenID), cancellationToken);
        if (known != ids.Count)
        {
            errors["allergenIds"] = [$"Choose up to {MaxAllergens} known allergens."];
        }

        return ids;
    }

    internal static Task<bool> IsActiveAdminAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().AnyAsync(
            user => user.UserID == userId
                && user.Role == DomainRules.Roles.Admin
                && user.AccountStatus == DomainRules.AccountStatuses.Active,
            cancellationToken);

    private static async Task<Dictionary<Guid, List<AdminFoodAllergen>>> AllergensAsync(
        ApplicationDbContext db,
        List<Guid> foodIds,
        CancellationToken cancellationToken)
    {
        var rows = await (
            from link in db.FoodAllergens.AsNoTracking()
            join allergen in db.Allergens.AsNoTracking() on link.AllergenID equals allergen.AllergenID
            where foodIds.Contains(link.FoodID)
            select new { link.FoodID, allergen.AllergenID, allergen.Name })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(row => row.FoodID)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(row => row.Name, StringComparer.Ordinal)
                    .Select(row => new AdminFoodAllergen { AllergenId = row.AllergenID, Name = row.Name })
                    .ToList());
    }

    private static JsonObject Snapshot(Food food, IEnumerable<Guid> allergenIds) => new()
    {
        ["Name"] = food.Name,
        ["CaloriesPer100g"] = food.CaloriesPer100g,
        ["ProteinPer100g"] = food.ProteinPer100g,
        ["CarbsPer100g"] = food.CarbsPer100g,
        ["FatPer100g"] = food.FatPer100g,
        ["AllergenIds"] = new JsonArray(allergenIds.Order().Select(id => (JsonNode?)JsonValue.Create(id.ToString("D"))).ToArray()),
    };

    private static AdminFoodSummary Summary(Food food, IReadOnlyList<AdminFoodAllergen> allergens) => new()
    {
        FoodId = food.FoodID,
        Name = food.Name,
        CaloriesPer100g = food.CaloriesPer100g,
        ProteinPer100g = food.ProteinPer100g,
        CarbsPer100g = food.CarbsPer100g,
        FatPer100g = food.FatPer100g,
        CatalogStatus = food.CatalogStatus,
        RetiredAt = food.RetiredAt,
        Allergens = allergens,
    };

    private static ClinicManagementResult<AdminFoodSummary> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminFoodSummary>.Fail(outcome, message, errors);
}
