namespace SmartNutrition.Data;

public class Food : ICatalogRetirable
{
    public Guid FoodID { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal? CaloriesPer100g { get; set; }
    public decimal? ProteinPer100g { get; set; }
    public decimal? CarbsPer100g { get; set; }
    public decimal? FatPer100g { get; set; }

    // FR-077 catalog retirement (Scripts/ApplyCatalogRetirement.sql). A retired record stays in the database and keeps
    // every historical reference; only the trusted backend acting for a System Admin changes these two values.
    public string CatalogStatus { get; set; } = DomainRules.CatalogStatuses.Active;
    public DateTime? RetiredAt { get; set; }
}

// Price for a home-cooking budget estimate. No market feed is attached.
public class FoodPrice
{
    public Guid FoodPriceID { get; set; }
    public Guid FoodID { get; set; }
    public decimal PricePer100g { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateOnly EffectiveOn { get; set; }
}

public class FoodAllergen
{
    public Guid FoodID { get; set; }
    public Guid AllergenID { get; set; }
}

// A meal with instructions is a home-cooking recipe.
public class Meal : ICatalogRetirable
{
    public Guid MealID { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MealType { get; set; } = string.Empty;
    public decimal? Calories { get; set; }
    public decimal? ProteinG { get; set; }
    public decimal? CarbsG { get; set; }
    public decimal? FatG { get; set; }
    public string? ServingSize { get; set; }
    public string? Instructions { get; set; }

    // FR-077 catalog retirement (Scripts/ApplyCatalogRetirement.sql). A retired record stays in the database and keeps
    // every historical reference; only the trusted backend acting for a System Admin changes these two values.
    public string CatalogStatus { get; set; } = DomainRules.CatalogStatuses.Active;
    public DateTime? RetiredAt { get; set; }
}

// FR-010 / BR-003. A meal listed here is suitable for that dietary preference.
// The planner treats a preference as a hard filter, so an unlisted meal is never offered.
public class MealDietaryPreference
{
    public Guid MealID { get; set; }
    public Guid DietaryPreferenceID { get; set; }
}

// FR-010. Cuisine preferences rank meals; they never exclude one.
public class MealCuisine
{
    public Guid MealID { get; set; }
    public Guid CuisineID { get; set; }
}

public class MealIngredient
{
    public Guid MealID { get; set; }
    public Guid FoodID { get; set; }
    public decimal QuantityGrams { get; set; }
}

public class UserFavoriteMeal
{
    public Guid UserID { get; set; }
    public Guid MealID { get; set; }
    public DateTime SavedAt { get; set; }
}

public class Restaurant : ICatalogRetirable
{
    public Guid RestaurantID { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Location { get; set; }
    public string? ExternalReference { get; set; }

    // FR-077 catalog retirement (Scripts/ApplyCatalogRetirement.sql). A retired record stays in the database and keeps
    // every historical reference; only the trusted backend acting for a System Admin changes these two values.
    public string CatalogStatus { get; set; } = DomainRules.CatalogStatuses.Active;
    public DateTime? RetiredAt { get; set; }
}

public class RestaurantDish : ICatalogRetirable
{
    public Guid DishID { get; set; }
    public Guid RestaurantID { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal? EstimatedCalories { get; set; }

    // FR-035. Present only when the menu supplies them.
    public decimal? ProteinG { get; set; }
    public decimal? CarbsG { get; set; }
    public decimal? FatG { get; set; }
    public decimal? Price { get; set; }

    // Present only together with Price. No currency is assumed.
    public string? Currency { get; set; }
    public DateTime LastUpdatedAt { get; set; }

    // FR-077 catalog retirement (Scripts/ApplyCatalogRetirement.sql). A retired record stays in the database and keeps
    // every historical reference; only the trusted backend acting for a System Admin changes these two values.
    public string CatalogStatus { get; set; } = DomainRules.CatalogStatuses.Active;
    public DateTime? RetiredAt { get; set; }
}

public class DishAllergen
{
    public Guid DishID { get; set; }
    public Guid AllergenID { get; set; }
}

// FR-077. Foods, meals (recipes), restaurants and restaurant dishes share one retirement mechanism.
public interface ICatalogRetirable
{
    string CatalogStatus { get; set; }
    DateTime? RetiredAt { get; set; }
}
