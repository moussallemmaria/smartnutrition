using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SmartNutrition.Data;

/// <summary>
/// FR-077 Part 9D: which catalog records may be offered as something NEW (a plan option, a swap, a recommendation, a
/// catalog match). Retired records stay in the database and every existing reference to them (plans, food logs,
/// favorites, grocery lists, photo analyses, dislikes) is read through the unfiltered sets and left unchanged.
/// The database enforces the same rules (Scripts/ApplyCatalogRetirement.sql); <see cref="IsRetirementRefusal"/>
/// recognises its refusals so callers answer clearly instead of failing.
/// </summary>
public static class CatalogAvailability
{
    public static class Refusals
    {
        public const string Food = "catalog_food_is_retired";
        public const string Meal = "catalog_meal_is_retired";
        public const string MealIngredient = "catalog_meal_has_retired_ingredient";
        public const string Dish = "catalog_dish_is_retired";
        public const string Restaurant = "catalog_restaurant_is_retired";
        public static readonly string[] All = [Food, Meal, MealIngredient, Dish, Restaurant];
    }

    public const string UnavailableMessage = "Part of this is no longer in the catalog. Refresh and choose another option.";

    public static IQueryable<Food> ActiveFoods(ApplicationDbContext db) =>
        db.Foods.AsNoTracking().Where(food => food.CatalogStatus == DomainRules.CatalogStatuses.Active);

    /// <summary>Active meals none of whose ingredients is a retired food.</summary>
    public static IQueryable<Meal> OfferableMeals(ApplicationDbContext db) =>
        db.Meals.AsNoTracking().Where(meal =>
            meal.CatalogStatus == DomainRules.CatalogStatuses.Active
            && !db.MealIngredients.Any(ingredient =>
                ingredient.MealID == meal.MealID
                && db.Foods.Any(food => food.FoodID == ingredient.FoodID && food.CatalogStatus != DomainRules.CatalogStatuses.Active)));

    public static IQueryable<Restaurant> ActiveRestaurants(ApplicationDbContext db) =>
        db.Restaurants.AsNoTracking().Where(restaurant => restaurant.CatalogStatus == DomainRules.CatalogStatuses.Active);

    /// <summary>Active dishes of active restaurants.</summary>
    public static IQueryable<RestaurantDish> OfferableDishes(ApplicationDbContext db) =>
        db.RestaurantDishes.AsNoTracking().Where(dish =>
            dish.CatalogStatus == DomainRules.CatalogStatuses.Active
            && db.Restaurants.Any(restaurant => restaurant.RestaurantID == dish.RestaurantID && restaurant.CatalogStatus == DomainRules.CatalogStatuses.Active));

    /// <summary>A retirement trigger refused a new reference (raised as P0001 with one of <see cref="Refusals.All"/>).</summary>
    public static bool IsRetirementRefusal(Exception exception) =>
        (exception as PostgresException ?? exception.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.RaiseException } postgres
        && Refusals.All.Contains(postgres.MessageText, StringComparer.Ordinal);
}
