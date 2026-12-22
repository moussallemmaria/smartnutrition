using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Restaurants;

/// <summary>
/// FR-077 Part 9F. The identities of database catalog records that must not be offered: retired restaurants, and
/// dishes that are not offerable (a retired dish, or any dish of a retired restaurant). The database rows themselves
/// are already left out by <see cref="CatalogAvailability.ActiveRestaurants"/> and
/// <see cref="CatalogAvailability.OfferableDishes"/>; these identities stop a file snapshot or Travel Eat overlay copy
/// of the same record from bringing it back. Identities follow the catalog import's own matching
/// (RestaurantCatalogImportService): a restaurant by RestaurantID or ExternalReference, a dish by DishID or by its
/// restaurant and exact name. Only ids, references and names are read; nothing is exposed to users.
/// </summary>
public sealed class RestaurantCatalogExclusions
{
    public static readonly RestaurantCatalogExclusions None = new([], [], [], []);

    public RestaurantCatalogExclusions(
        IEnumerable<Guid> restaurantIds,
        IEnumerable<string> externalReferences,
        IEnumerable<Guid> dishIds,
        IEnumerable<(Guid RestaurantId, string Name)> dishNames)
    {
        RestaurantIds = restaurantIds.ToHashSet();
        ExternalReferences = externalReferences
            .Where(reference => !string.IsNullOrWhiteSpace(reference))
            .Select(reference => reference.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        DishIds = dishIds.ToHashSet();
        DishNames = dishNames
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => RestaurantCatalogMerger.DishNameKey(item.RestaurantId, item.Name))
            .ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlySet<Guid> RestaurantIds { get; }

    /// <summary>Case-insensitive, as the merger indexes external references.</summary>
    public IReadOnlySet<string> ExternalReferences { get; }

    public IReadOnlySet<Guid> DishIds { get; }

    /// <summary>Keys from <see cref="RestaurantCatalogMerger.DishNameKey"/>.</summary>
    public IReadOnlySet<string> DishNames { get; }

    public bool ExcludesRestaurant(Guid restaurantId, string? externalReference) =>
        RestaurantIds.Contains(restaurantId)
        || (!string.IsNullOrWhiteSpace(externalReference) && ExternalReferences.Contains(externalReference.Trim()));

    public bool ExcludesDish(Guid dishId, Guid restaurantId, string? name) =>
        DishIds.Contains(dishId)
        || RestaurantIds.Contains(restaurantId)
        || (!string.IsNullOrWhiteSpace(name) && DishNames.Contains(RestaurantCatalogMerger.DishNameKey(restaurantId, name)));

    /// <summary>Reads the retired identities in the caller's database scope (two small projections).</summary>
    public static async Task<RestaurantCatalogExclusions> LoadAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var retiredRestaurants = await db.Restaurants.AsNoTracking()
            .Where(restaurant => restaurant.CatalogStatus != DomainRules.CatalogStatuses.Active)
            .Select(restaurant => new { restaurant.RestaurantID, restaurant.ExternalReference })
            .ToListAsync(cancellationToken);
        var offerable = CatalogAvailability.OfferableDishes(db).Select(dish => dish.DishID);
        var hiddenDishes = await db.RestaurantDishes.AsNoTracking()
            .Where(dish => !offerable.Contains(dish.DishID))
            .Select(dish => new { dish.DishID, dish.RestaurantID, dish.Name })
            .ToListAsync(cancellationToken);
        if (retiredRestaurants.Count == 0 && hiddenDishes.Count == 0)
        {
            return None;
        }

        return new RestaurantCatalogExclusions(
            retiredRestaurants.Select(item => item.RestaurantID),
            retiredRestaurants.Select(item => item.ExternalReference ?? string.Empty),
            hiddenDishes.Select(item => item.DishID),
            hiddenDishes.Select(item => (item.RestaurantID, item.Name)));
    }
}
