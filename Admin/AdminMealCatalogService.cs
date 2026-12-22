using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Admin;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminMealIngredientRequest
{
    public Guid FoodId { get; init; }
    public decimal QuantityGrams { get; init; }
}

/// <summary>Meal (home-cooking recipe) values a System Administrator sets. Unknown members are refused.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminMealRequest
{
    public string? Name { get; init; }
    public string? MealType { get; init; }
    public decimal? Calories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public string? ServingSize { get; init; }
    public string? Instructions { get; init; }

    /// <summary>
    /// The lists below are required on create (dietary preferences and cuisines may be empty; ingredients may not,
    /// because a meal's allergens come from its ingredients only). On edit, null keeps the current list.
    /// </summary>
    public IReadOnlyList<AdminMealIngredientRequest>? Ingredients { get; init; }

    public IReadOnlyList<Guid>? DietaryPreferenceIds { get; init; }
    public IReadOnlyList<Guid>? CuisineIds { get; init; }
}

public sealed class AdminMealIngredient
{
    public Guid FoodId { get; init; }
    public string FoodName { get; init; } = string.Empty;
    public decimal QuantityGrams { get; init; }
    public string FoodCatalogStatus { get; init; } = DomainRules.CatalogStatuses.Active;
}

public sealed class AdminCatalogLabel
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
}

public sealed class AdminMealSummary
{
    public Guid MealId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string MealType { get; init; } = string.Empty;
    public decimal? Calories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public string? ServingSize { get; init; }
    public string? Instructions { get; init; }
    public string CatalogStatus { get; init; } = DomainRules.CatalogStatuses.Active;

    /// <summary>Set by the database when the meal is retired; never taken from a client.</summary>
    public DateTime? RetiredAt { get; init; }

    public IReadOnlyList<AdminMealIngredient> Ingredients { get; init; } = [];

    /// <summary>Derived from the ingredients' food allergens (the only source of a meal's allergens).</summary>
    public IReadOnlyList<AdminFoodAllergen> Allergens { get; init; } = [];

    public IReadOnlyList<AdminCatalogLabel> DietaryPreferences { get; init; } = [];
    public IReadOnlyList<AdminCatalogLabel> Cuisines { get; init; } = [];

    /// <summary>An ingredient food is retired (Part 9D keeps such meals out of new recommendations).</summary>
    public bool HasRetiredIngredients { get; init; }

    /// <summary>Used by a meal plan or food log: its content is fixed so that history stays unchanged.</summary>
    public bool UsedInHistory { get; init; }
}

public sealed class AdminMealListResponse
{
    public required IReadOnlyList<AdminMealSummary> Items { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>
/// FR-077 Part 9C: System Administrator management of meals and home-cooking recipes. Same rules as the food catalog
/// (Part 9B): only an active System Administrator; never deleted; CatalogStatus only, RetiredAt set by the database;
/// each change saved with its AdminAuditLog entry in one transaction. New or changed ingredients must name active
/// foods (also enforced by the meal_ingredients_food_active trigger). Plans and food logs reference meals directly
/// (no snapshot), so a meal they use cannot be edited (BR-115): it is retired and replaced, and history stays exactly
/// as it was. A new meal needs at least one ingredient (BR-116). Docs/requirements/business-rules-fr077-catalog.md.
/// </summary>
public sealed class AdminMealCatalogService
{
    // Only the Meals / MealIngredients schema rules: Name varchar(160); MealType in DomainRules.MealTypes; nutrients
    // numeric(8,2) NULL or >= 0; ServingSize varchar(80); QuantityGrams numeric(9,2) > 0. The list maximums only bound
    // the request size.
    public const int MaxNameLength = 160;
    public const int MaxServingSizeLength = 80;
    public const decimal MaxQuantityGrams = 9999999.99m;
    public const int MaxIngredients = 50;
    public const int MaxLinks = 30;

    public static class Actions
    {
        public const string Create = "catalog.meal.create";
        public const string Update = "catalog.meal.update";
        public const string Retire = "catalog.meal.retire";
        public const string Reactivate = "catalog.meal.reactivate";
    }

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can manage meals and recipes.";
        public const string Invalid = "Check the meal details.";
        public const string InvalidSearch = "The meal search is not valid.";
        public const string NotFound = "This meal was not found.";
        public const string RetiredEdit = "Reactivate this meal before editing it.";
        public const string UsedInHistory = "This meal is used in existing meal plans or food logs, so it cannot be changed. Retire it and create a new meal instead.";
        public const string AlreadyRetired = "This meal is already retired.";
        public const string AlreadyActive = "This meal is already active.";
        public const string RetiredIngredient = "Choose active foods for new or changed ingredients.";
        public const string Unavailable = "The meal catalog could not be changed right now. Nothing was changed. Try again shortly.";
        public const string ListUnavailable = "The meal catalog is unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;

    public AdminMealCatalogService(ITrustedDatabase trusted, AdminAuditService audit)
    {
        _trusted = trusted;
        _audit = audit;
    }

    public async Task<ClinicManagementResult<AdminMealListResponse>> ListAsync(
        Guid adminId,
        string? search,
        string? status,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<AdminMealListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminMealListResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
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
                return ClinicManagementResult<AdminMealListResponse>.Fail(ClinicManagementOutcome.Invalid, Messages.InvalidSearch, errors);
            }

            var query = db.Meals.AsNoTracking().AsQueryable();
            if (term is not null)
            {
                query = query.Where(meal => meal.Name.ToLower().Contains(term));
            }

            if (statusFilter is not null)
            {
                query = query.Where(meal => meal.CatalogStatus == statusFilter);
            }

            var total = await query.CountAsync(cancellationToken);
            var meals = await query.OrderBy(meal => meal.Name).ThenBy(meal => meal.MealID)
                .Skip((pageNumber - 1) * size).Take(size).ToListAsync(cancellationToken);
            var items = await SummariesAsync(db, meals, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminMealListResponse>.Ok(new AdminMealListResponse
            {
                Items = items,
                Page = pageNumber,
                PageSize = size,
                TotalCount = total,
                TotalPages = (total + size - 1) / size,
            });
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException { InnerException: NpgsqlException })
        {
            return ClinicManagementResult<AdminMealListResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ListUnavailable);
        }
    }

    public Task<ClinicManagementResult<AdminMealSummary>> CreateAsync(AdminActor actor, AdminMealRequest? request, CancellationToken cancellationToken) =>
        MutateAsync(actor, null, async (db, meal, ct) =>
        {
            var errors = Validate(request, creating: true, out var values);
            await ValidateReferencesAsync(db, values, [], errors, ct);
            if (errors.Count > 0)
            {
                return Fail(errors.ContainsKey(RetiredKey) ? ClinicManagementOutcome.Conflict : ClinicManagementOutcome.Invalid,
                    errors.ContainsKey(RetiredKey) ? Messages.RetiredIngredient : Messages.Invalid, Without(errors));
            }

            var created = new Meal { MealID = Guid.NewGuid(), CatalogStatus = DomainRules.CatalogStatuses.Active };
            Apply(created, values);
            db.Meals.Add(created);
            var state = new LinkState([], [], []);
            var next = ApplyLinks(db, created.MealID, state, values);
            return new Change(created, Actions.Create, null, Snapshot(created, next));
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminMealSummary>> UpdateAsync(
        AdminActor actor,
        Guid mealId,
        AdminMealRequest? request,
        CancellationToken cancellationToken) =>
        MutateAsync(actor, mealId, async (db, meal, ct) =>
        {
            if (meal!.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.RetiredEdit);
            }

            // BR-115.
            if (await UsedInHistoryAsync(db, [meal.MealID], ct) is { Count: > 0 })
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.UsedInHistory);
            }

            var errors = Validate(request, creating: false, out var values);
            var state = await LoadLinksAsync(db, meal.MealID, ct);
            await ValidateReferencesAsync(db, values, state.Ingredients, errors, ct);
            if (errors.Count > 0)
            {
                return Fail(errors.ContainsKey(RetiredKey) ? ClinicManagementOutcome.Conflict : ClinicManagementOutcome.Invalid,
                    errors.ContainsKey(RetiredKey) ? Messages.RetiredIngredient : Messages.Invalid, Without(errors));
            }

            var before = Snapshot(meal, state);
            Apply(meal, values);
            var next = ApplyLinks(db, meal.MealID, state, values);
            return new Change(meal, Actions.Update, before, Snapshot(meal, next));
        }, cancellationToken);

    public Task<ClinicManagementResult<AdminMealSummary>> RetireAsync(AdminActor actor, Guid mealId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, mealId, DomainRules.CatalogStatuses.Retired, cancellationToken);

    /// <summary>Reactivating never edits the meal; plans, logs and favorites that use it are untouched either way.</summary>
    public Task<ClinicManagementResult<AdminMealSummary>> ReactivateAsync(AdminActor actor, Guid mealId, CancellationToken cancellationToken) =>
        ChangeStatusAsync(actor, mealId, DomainRules.CatalogStatuses.Active, cancellationToken);

    private Task<ClinicManagementResult<AdminMealSummary>> ChangeStatusAsync(AdminActor actor, Guid mealId, string target, CancellationToken cancellationToken) =>
        MutateAsync(actor, mealId, (db, meal, _) =>
        {
            if (meal!.CatalogStatus == target)
            {
                return Task.FromResult<object>(Fail(
                    ClinicManagementOutcome.Conflict,
                    target == DomainRules.CatalogStatuses.Retired ? Messages.AlreadyRetired : Messages.AlreadyActive));
            }

            var before = new JsonObject { ["CatalogStatus"] = meal.CatalogStatus };
            meal.CatalogStatus = target; // The database sets or clears RetiredAt.
            return Task.FromResult<object>(new Change(
                meal,
                target == DomainRules.CatalogStatuses.Retired ? Actions.Retire : Actions.Reactivate,
                before,
                new JsonObject { ["CatalogStatus"] = target }));
        }, cancellationToken);

    private const string RetiredKey = "__retiredIngredient";

    private sealed record Change(Meal Meal, string Action, JsonObject? Before, JsonObject After);

    internal sealed record Ingredient(Guid FoodId, decimal QuantityGrams);

    internal sealed record Values(
        string Name,
        string MealType,
        decimal? Calories,
        decimal? Protein,
        decimal? Carbs,
        decimal? Fat,
        string? ServingSize,
        string? Instructions,
        IReadOnlyList<Ingredient>? Ingredients,
        IReadOnlyList<Guid>? DietaryPreferenceIds,
        IReadOnlyList<Guid>? CuisineIds);

    private sealed record LinkState(List<MealIngredient> Ingredients, List<MealDietaryPreference> Preferences, List<MealCuisine> Cuisines);

    private sealed record Links(IReadOnlyList<Ingredient> Ingredients, IReadOnlyList<Guid> PreferenceIds, IReadOnlyList<Guid> CuisineIds);

    private async Task<ClinicManagementResult<AdminMealSummary>> MutateAsync(
        AdminActor actor,
        Guid? mealId,
        Func<ApplicationDbContext, Meal?, CancellationToken, Task<object>> step,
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

            Meal? meal = null;
            if (mealId is { } id)
            {
                meal = id == Guid.Empty
                    ? null
                    : db.Database.IsRelational()
                        ? await db.Meals.FromSqlInterpolated($"SELECT * FROM public.\"Meals\" WHERE \"MealID\" = {id} FOR UPDATE")
                            .SingleOrDefaultAsync(cancellationToken)
                        : await db.Meals.SingleOrDefaultAsync(item => item.MealID == id, cancellationToken);
                if (meal is null)
                {
                    return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
                }
            }

            var outcome = await step(db, meal, cancellationToken);
            if (outcome is ClinicManagementResult<AdminMealSummary> failed)
            {
                return failed;
            }

            var change = (Change)outcome;
            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(change.Action, DomainRules.AdminAudit.Meal, change.Meal.MealID.ToString("D"), change.Before, change.After),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted.
                return audit.Outcome == ClinicManagementOutcome.Forbidden
                    ? Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden)
                    : Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
            }

            var stored = await db.Meals.AsNoTracking().SingleAsync(item => item.MealID == change.Meal.MealID, cancellationToken);
            var summary = (await SummariesAsync(db, [stored], cancellationToken)).Single();
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminMealSummary>.Ok(summary);
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            // Includes the database refusing a retired ingredient food (catalog_food_is_retired): nothing is kept.
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    internal static Dictionary<string, string[]> Validate(AdminMealRequest? request, bool creating, out Values values)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var name = request?.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            errors["name"] = ["Enter the meal name."];
        }
        else if (name.Length > MaxNameLength || name.Any(char.IsControl))
        {
            errors["name"] = [$"Use up to {MaxNameLength} characters, without control characters."];
        }

        var mealType = DomainRules.MealTypes.All.SingleOrDefault(
            value => string.Equals(value, request?.MealType?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (mealType is null)
        {
            errors["mealType"] = [$"Choose one of: {string.Join(", ", DomainRules.MealTypes.All)}."];
        }

        AdminFoodCatalogService.Nutrient(request?.Calories, "calories", errors);
        AdminFoodCatalogService.Nutrient(request?.ProteinG, "proteinG", errors);
        AdminFoodCatalogService.Nutrient(request?.CarbsG, "carbsG", errors);
        AdminFoodCatalogService.Nutrient(request?.FatG, "fatG", errors);

        var serving = string.IsNullOrWhiteSpace(request?.ServingSize) ? null : request.ServingSize.Trim();
        if (serving is not null && (serving.Length > MaxServingSizeLength || serving.Any(char.IsControl)))
        {
            errors["servingSize"] = [$"Use up to {MaxServingSizeLength} characters, without control characters."];
        }

        // Instructions keep their line breaks; other control characters are refused.
        var instructions = string.IsNullOrWhiteSpace(request?.Instructions) ? null : request.Instructions.Trim();
        if (instructions is not null && instructions.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
        {
            errors["instructions"] = ["Remove control characters from the instructions."];
        }

        var ingredients = request?.Ingredients;
        // BR-116: a new meal has ingredients (its allergens come from them).
        if (creating && (ingredients is null || ingredients.Count == 0))
        {
            errors["ingredients"] = ["Add the meal's ingredients: its allergens come from them."];
        }
        else if (ingredients is not null)
        {
            if (ingredients.Count == 0 || ingredients.Count > MaxIngredients || ingredients.Any(item => item is null))
            {
                errors["ingredients"] = [$"Add 1 to {MaxIngredients} ingredients."];
            }
            else if (ingredients.Any(item => item.FoodId == Guid.Empty) || ingredients.Select(item => item.FoodId).Distinct().Count() != ingredients.Count)
            {
                errors["ingredients"] = ["Each ingredient names a different known food."];
            }
            else if (ingredients.Any(item => item.QuantityGrams <= 0 || item.QuantityGrams > MaxQuantityGrams || decimal.Round(item.QuantityGrams, 2) != item.QuantityGrams))
            {
                errors["ingredients"] = ["Each quantity is more than 0 g, with up to 2 decimals."];
            }
        }

        ValidateLinks("dietaryPreferenceIds", request?.DietaryPreferenceIds, creating, errors);
        ValidateLinks("cuisineIds", request?.CuisineIds, creating, errors);

        values = new Values(
            name,
            mealType ?? string.Empty,
            request?.Calories,
            request?.ProteinG,
            request?.CarbsG,
            request?.FatG,
            serving,
            instructions,
            ingredients?.Where(item => item is not null).Select(item => new Ingredient(item.FoodId, item.QuantityGrams)).OrderBy(item => item.FoodId).ToList(),
            request?.DietaryPreferenceIds?.Distinct().Order().ToList(),
            request?.CuisineIds?.Distinct().Order().ToList());
        return errors;
    }

    private static void ValidateLinks(string key, IReadOnlyList<Guid>? ids, bool creating, Dictionary<string, string[]> errors)
    {
        if (creating && ids is null)
        {
            errors[key] = ["Declare this list (an empty list when none apply)."];
        }
        else if (ids is not null && (ids.Count > MaxLinks || ids.Any(id => id == Guid.Empty)))
        {
            errors[key] = [$"Choose up to {MaxLinks} known values."];
        }
    }

    /// <summary>Ingredients, preferences and cuisines must exist; new or changed ingredients must be active foods.</summary>
    private static async Task ValidateReferencesAsync(
        ApplicationDbContext db,
        Values values,
        List<MealIngredient> current,
        Dictionary<string, string[]> errors,
        CancellationToken cancellationToken)
    {
        if (values.Ingredients is { } ingredients && !errors.ContainsKey("ingredients"))
        {
            var ids = ingredients.Select(item => item.FoodId).ToList();
            var foods = db.Database.IsRelational()
                ? await db.Foods.FromSqlInterpolated($"SELECT * FROM public.\"Foods\" WHERE \"FoodID\" = ANY({ids.ToArray()}) FOR SHARE")
                    .AsNoTracking().ToListAsync(cancellationToken)
                : await db.Foods.AsNoTracking().Where(food => ids.Contains(food.FoodID)).ToListAsync(cancellationToken);
            if (foods.Count != ids.Count)
            {
                errors["ingredients"] = ["Each ingredient names a different known food."];
            }
            else
            {
                var unchanged = current.ToDictionary(item => item.FoodID, item => item.QuantityGrams);
                var refused = ingredients
                    .Where(item => !(unchanged.TryGetValue(item.FoodId, out var quantity) && quantity == item.QuantityGrams))
                    .Where(item => foods.Single(food => food.FoodID == item.FoodId).CatalogStatus != DomainRules.CatalogStatuses.Active)
                    .ToList();
                if (refused.Count > 0)
                {
                    errors[RetiredKey] = [];
                    errors["ingredients"] = [Messages.RetiredIngredient];
                }
            }
        }

        if (values.DietaryPreferenceIds is { } preferenceIds && !errors.ContainsKey("dietaryPreferenceIds")
            && await db.DietaryPreferences.CountAsync(item => preferenceIds.Contains(item.DietaryPreferenceID), cancellationToken) != preferenceIds.Count)
        {
            errors["dietaryPreferenceIds"] = [$"Choose up to {MaxLinks} known values."];
        }

        if (values.CuisineIds is { } cuisineIds && !errors.ContainsKey("cuisineIds")
            && await db.Cuisines.CountAsync(item => cuisineIds.Contains(item.CuisineID), cancellationToken) != cuisineIds.Count)
        {
            errors["cuisineIds"] = [$"Choose up to {MaxLinks} known values."];
        }
    }

    private static Dictionary<string, string[]> Without(Dictionary<string, string[]> errors)
    {
        errors.Remove(RetiredKey);
        return errors;
    }

    private static void Apply(Meal meal, Values values)
    {
        meal.Name = values.Name;
        meal.MealType = values.MealType;
        meal.Calories = values.Calories;
        meal.ProteinG = values.Protein;
        meal.CarbsG = values.Carbs;
        meal.FatG = values.Fat;
        meal.ServingSize = values.ServingSize;
        meal.Instructions = values.Instructions;
    }

    private static async Task<LinkState> LoadLinksAsync(ApplicationDbContext db, Guid mealId, CancellationToken cancellationToken) => new(
        await db.MealIngredients.Where(item => item.MealID == mealId).ToListAsync(cancellationToken),
        await db.MealDietaryPreferences.Where(item => item.MealID == mealId).ToListAsync(cancellationToken),
        await db.MealCuisines.Where(item => item.MealID == mealId).ToListAsync(cancellationToken));

    /// <summary>Replaces a list only when one is sent. Only a meal's own link rows change; no catalog row is removed.</summary>
    private static Links ApplyLinks(ApplicationDbContext db, Guid mealId, LinkState state, Values values)
    {
        if (values.Ingredients is { } ingredients)
        {
            foreach (var row in state.Ingredients)
            {
                var wanted = ingredients.FirstOrDefault(item => item.FoodId == row.FoodID);
                if (wanted is null)
                {
                    db.MealIngredients.Remove(row);
                }
                else if (wanted.QuantityGrams != row.QuantityGrams)
                {
                    row.QuantityGrams = wanted.QuantityGrams;
                }
            }

            foreach (var item in ingredients.Where(item => state.Ingredients.All(row => row.FoodID != item.FoodId)))
            {
                db.MealIngredients.Add(new MealIngredient { MealID = mealId, FoodID = item.FoodId, QuantityGrams = item.QuantityGrams });
            }
        }

        if (values.DietaryPreferenceIds is { } preferenceIds)
        {
            db.MealDietaryPreferences.RemoveRange(state.Preferences.Where(row => !preferenceIds.Contains(row.DietaryPreferenceID)));
            db.MealDietaryPreferences.AddRange(preferenceIds.Where(id => state.Preferences.All(row => row.DietaryPreferenceID != id))
                .Select(id => new MealDietaryPreference { MealID = mealId, DietaryPreferenceID = id }));
        }

        if (values.CuisineIds is { } cuisineIds)
        {
            db.MealCuisines.RemoveRange(state.Cuisines.Where(row => !cuisineIds.Contains(row.CuisineID)));
            db.MealCuisines.AddRange(cuisineIds.Where(id => state.Cuisines.All(row => row.CuisineID != id))
                .Select(id => new MealCuisine { MealID = mealId, CuisineID = id }));
        }

        return new Links(
            values.Ingredients ?? state.Ingredients.Select(row => new Ingredient(row.FoodID, row.QuantityGrams)).OrderBy(item => item.FoodId).ToList(),
            values.DietaryPreferenceIds ?? state.Preferences.Select(row => row.DietaryPreferenceID).Order().ToList(),
            values.CuisineIds ?? state.Cuisines.Select(row => row.CuisineID).Order().ToList());
    }

    private static JsonObject Snapshot(Meal meal, LinkState state) => Snapshot(meal, new Links(
        state.Ingredients.Select(row => new Ingredient(row.FoodID, row.QuantityGrams)).OrderBy(item => item.FoodId).ToList(),
        state.Preferences.Select(row => row.DietaryPreferenceID).Order().ToList(),
        state.Cuisines.Select(row => row.CuisineID).Order().ToList()));

    /// <summary>Instructions are recorded as length and SHA-256 so the audit entry stays within its size limit.</summary>
    private static JsonObject Snapshot(Meal meal, Links links) => new()
    {
        ["Name"] = meal.Name,
        ["MealType"] = meal.MealType,
        ["Calories"] = meal.Calories,
        ["ProteinG"] = meal.ProteinG,
        ["CarbsG"] = meal.CarbsG,
        ["FatG"] = meal.FatG,
        ["ServingSize"] = meal.ServingSize,
        ["InstructionsLength"] = meal.Instructions?.Length ?? 0,
        ["InstructionsSha256"] = meal.Instructions is null ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(meal.Instructions))),
        ["Ingredients"] = new JsonArray(links.Ingredients
            .Select(item => (JsonNode?)new JsonObject { ["FoodId"] = item.FoodId.ToString("D"), ["QuantityGrams"] = item.QuantityGrams }).ToArray()),
        ["DietaryPreferenceIds"] = new JsonArray(links.PreferenceIds.Select(id => (JsonNode?)JsonValue.Create(id.ToString("D"))).ToArray()),
        ["CuisineIds"] = new JsonArray(links.CuisineIds.Select(id => (JsonNode?)JsonValue.Create(id.ToString("D"))).ToArray()),
    };

    /// <summary>Meals that a meal plan (option or selected slot) or a food log uses.</summary>
    private static async Task<HashSet<Guid>> UsedInHistoryAsync(ApplicationDbContext db, List<Guid> mealIds, CancellationToken cancellationToken)
    {
        var used = new HashSet<Guid>();
        used.UnionWith(await db.MealOptions.AsNoTracking().Where(item => mealIds.Contains(item.MealID)).Select(item => item.MealID).Distinct().ToListAsync(cancellationToken));
        used.UnionWith(await db.MealSlots.AsNoTracking().Where(item => item.SelectedMealID != null && mealIds.Contains(item.SelectedMealID.Value))
            .Select(item => item.SelectedMealID!.Value).Distinct().ToListAsync(cancellationToken));
        used.UnionWith(await db.FoodLogs.AsNoTracking().Where(item => item.MealID != null && mealIds.Contains(item.MealID.Value))
            .Select(item => item.MealID!.Value).Distinct().ToListAsync(cancellationToken));
        return used;
    }

    private static async Task<List<AdminMealSummary>> SummariesAsync(ApplicationDbContext db, List<Meal> meals, CancellationToken cancellationToken)
    {
        var ids = meals.Select(meal => meal.MealID).ToList();
        var ingredients = await (
            from item in db.MealIngredients.AsNoTracking()
            join food in db.Foods.AsNoTracking() on item.FoodID equals food.FoodID
            where ids.Contains(item.MealID)
            select new { item.MealID, item.FoodID, food.Name, item.QuantityGrams, food.CatalogStatus }).ToListAsync(cancellationToken);
        var allergens = await (
            from item in db.MealIngredients.AsNoTracking()
            join link in db.FoodAllergens.AsNoTracking() on item.FoodID equals link.FoodID
            join allergen in db.Allergens.AsNoTracking() on link.AllergenID equals allergen.AllergenID
            where ids.Contains(item.MealID)
            select new { item.MealID, allergen.AllergenID, allergen.Name }).ToListAsync(cancellationToken);
        var preferences = await (
            from link in db.MealDietaryPreferences.AsNoTracking()
            join item in db.DietaryPreferences.AsNoTracking() on link.DietaryPreferenceID equals item.DietaryPreferenceID
            where ids.Contains(link.MealID)
            select new { link.MealID, Id = item.DietaryPreferenceID, item.Name }).ToListAsync(cancellationToken);
        var cuisines = await (
            from link in db.MealCuisines.AsNoTracking()
            join item in db.Cuisines.AsNoTracking() on link.CuisineID equals item.CuisineID
            where ids.Contains(link.MealID)
            select new { link.MealID, Id = item.CuisineID, item.Name }).ToListAsync(cancellationToken);
        var used = await UsedInHistoryAsync(db, ids, cancellationToken);

        return meals.Select(meal =>
        {
            var own = ingredients.Where(item => item.MealID == meal.MealID).OrderBy(item => item.Name, StringComparer.Ordinal).ToList();
            return new AdminMealSummary
            {
                MealId = meal.MealID,
                Name = meal.Name,
                MealType = meal.MealType,
                Calories = meal.Calories,
                ProteinG = meal.ProteinG,
                CarbsG = meal.CarbsG,
                FatG = meal.FatG,
                ServingSize = meal.ServingSize,
                Instructions = meal.Instructions,
                CatalogStatus = meal.CatalogStatus,
                RetiredAt = meal.RetiredAt,
                Ingredients = own.Select(item => new AdminMealIngredient
                {
                    FoodId = item.FoodID,
                    FoodName = item.Name,
                    QuantityGrams = item.QuantityGrams,
                    FoodCatalogStatus = item.CatalogStatus,
                }).ToList(),
                Allergens = allergens.Where(item => item.MealID == meal.MealID).DistinctBy(item => item.AllergenID)
                    .OrderBy(item => item.Name, StringComparer.Ordinal)
                    .Select(item => new AdminFoodAllergen { AllergenId = item.AllergenID, Name = item.Name }).ToList(),
                DietaryPreferences = preferences.Where(item => item.MealID == meal.MealID).OrderBy(item => item.Name, StringComparer.Ordinal)
                    .Select(item => new AdminCatalogLabel { Id = item.Id, Name = item.Name }).ToList(),
                Cuisines = cuisines.Where(item => item.MealID == meal.MealID).OrderBy(item => item.Name, StringComparer.Ordinal)
                    .Select(item => new AdminCatalogLabel { Id = item.Id, Name = item.Name }).ToList(),
                HasRetiredIngredients = own.Any(item => item.CatalogStatus != DomainRules.CatalogStatuses.Active),
                UsedInHistory = used.Contains(meal.MealID),
            };
        }).ToList();
    }

    private static ClinicManagementResult<AdminMealSummary> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminMealSummary>.Fail(outcome, message, errors);
}
