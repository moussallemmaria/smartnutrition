using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-031 Favorite Meals. Persists user-owned catalog meal favorites (UserFavoriteMeals).
/// Identity always comes from the validated JWT subject — never from the request body.
/// Free and Premium share the same behavior; no quotas.
/// </summary>
public sealed class FavoriteMealService
{
    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;

    public FavoriteMealService(IUserDatabase database, TimeProvider clock)
    {
        _database = database;
        _clock = clock;
    }

    public async Task<MealPlanResult<FavoriteMealListResponse>> ListAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealListResponse>.Fail(gate.Value);
        }

        var favorites = await db.UserFavoriteMeals.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.SavedAt)
            .ToListAsync(cancellationToken);

        var mealIds = favorites.Select(item => item.MealID).ToList();
        var meals = await db.Meals.AsNoTracking()
            .Where(meal => mealIds.Contains(meal.MealID))
            .ToDictionaryAsync(meal => meal.MealID, cancellationToken);

        var cuisineNames = mealIds.Count == 0
            ? []
            : await (
                from link in db.MealCuisines.AsNoTracking()
                join cuisine in db.Cuisines.AsNoTracking() on link.CuisineID equals cuisine.CuisineID
                where mealIds.Contains(link.MealID)
                select new { link.MealID, cuisine.Name }).ToListAsync(cancellationToken);
        var cuisinesByMeal = cuisineNames.ToLookup(item => item.MealID, item => item.Name);

        var items = favorites.Select(favorite =>
        {
            if (!meals.TryGetValue(favorite.MealID, out var meal))
            {
                return new FavoriteMealItemResponse
                {
                    MealId = favorite.MealID,
                    Name = "Meal unavailable",
                    MealType = "",
                    Calories = null,
                    ProteinG = null,
                    CarbsG = null,
                    FatG = null,
                    ServingSize = null,
                    Cuisines = [],
                    SavedAt = favorite.SavedAt,
                    IsAvailable = false,
                };
            }

            return new FavoriteMealItemResponse
            {
                MealId = meal.MealID,
                Name = meal.Name,
                MealType = meal.MealType,
                Calories = meal.Calories,
                ProteinG = meal.ProteinG,
                CarbsG = meal.CarbsG,
                FatG = meal.FatG,
                ServingSize = meal.ServingSize,
                Cuisines = cuisinesByMeal[meal.MealID].OrderBy(name => name).ToList(),
                SavedAt = favorite.SavedAt,
                // FR-077 Part 9D: a retired meal stays saved and shown, but is no longer available.
                IsAvailable = meal.CatalogStatus == DomainRules.CatalogStatuses.Active,
            };
        }).ToList();

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<FavoriteMealListResponse>.Ok(new FavoriteMealListResponse { Items = items });
    }

    public async Task<MealPlanResult<FavoriteMealStatusResponse>> GetStatusAsync(
        Guid userId,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(gate.Value);
        }

        if (mealId == Guid.Empty)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A meal id is required.");
        }

        var isFavorite = await db.UserFavoriteMeals.AsNoTracking()
            .AnyAsync(item => item.UserID == userId && item.MealID == mealId, cancellationToken);

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<FavoriteMealStatusResponse>.Ok(new FavoriteMealStatusResponse
        {
            MealId = mealId,
            IsFavorite = isFavorite,
        });
    }

    public async Task<MealPlanResult<FavoriteMealStatusResponse>> AddAsync(
        Guid userId,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(gate.Value);
        }

        if (mealId == Guid.Empty)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A meal id is required.");
        }

        var mealStatus = await db.Meals.AsNoTracking()
            .Where(meal => meal.MealID == mealId)
            .Select(meal => meal.CatalogStatus)
            .SingleOrDefaultAsync(cancellationToken);
        if (mealStatus is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That meal is not available in the catalog.");
        }

        var existing = await db.UserFavoriteMeals
            .SingleOrDefaultAsync(item => item.UserID == userId && item.MealID == mealId, cancellationToken);

        // FR-077 Part 9D: a retired meal can't become a new favorite. A favorite saved before it was retired is kept,
        // so saving it again still succeeds and it can still be read and removed.
        if (existing is null && mealStatus != DomainRules.CatalogStatuses.Active)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(
                MealPlanOutcome.Conflict,
                "This meal is no longer offered, so it can't be added to favorites.");
        }

        if (existing is null)
        {
            db.UserFavoriteMeals.Add(new UserFavoriteMeal
            {
                UserID = userId,
                MealID = mealId,
                SavedAt = _clock.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<FavoriteMealStatusResponse>.Ok(new FavoriteMealStatusResponse
        {
            MealId = mealId,
            IsFavorite = true,
        });
    }

    public async Task<MealPlanResult<FavoriteMealStatusResponse>> RemoveAsync(
        Guid userId,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(gate.Value);
        }

        if (mealId == Guid.Empty)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<FavoriteMealStatusResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A meal id is required.");
        }

        var existing = await db.UserFavoriteMeals
            .SingleOrDefaultAsync(item => item.UserID == userId && item.MealID == mealId, cancellationToken);
        if (existing is not null)
        {
            db.UserFavoriteMeals.Remove(existing);
            await db.SaveChangesAsync(cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<FavoriteMealStatusResponse>.Ok(new FavoriteMealStatusResponse
        {
            MealId = mealId,
            IsFavorite = false,
        });
    }

    /// <summary>Favorite meal ids for plan ranking. Empty when the user has none.</summary>
    public static async Task<HashSet<Guid>> LoadFavoriteMealIdsAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken) =>
        await db.UserFavoriteMeals.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.MealID)
            .ToHashSetAsync(cancellationToken);

    private static async Task<MealPlanOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotRegularUser;
        }

        return null;
    }
}
