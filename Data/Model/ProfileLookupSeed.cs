namespace SmartNutrition.Data;

// Starter lists for FR-002. IDs are fixed so the seed migration is repeatable;
// an admin can add more rows later. Removing a seeded row needs a migration.
internal static class ProfileLookupSeed
{
    public static readonly Allergen[] Allergens =
    [
        Allergen("a1000001", "Milk"),
        Allergen("a1000002", "Eggs"),
        Allergen("a1000003", "Fish"),
        Allergen("a1000004", "Crustacean shellfish"),
        Allergen("a1000005", "Molluscs"),
        Allergen("a1000006", "Tree nuts"),
        Allergen("a1000007", "Peanuts"),
        Allergen("a1000008", "Gluten"),
        Allergen("a1000009", "Soy"),
        Allergen("a100000a", "Sesame"),
        Allergen("a100000b", "Mustard"),
        Allergen("a100000c", "Celery"),
        Allergen("a100000d", "Lupin"),
        Allergen("a100000e", "Sulphites")
    ];

    public static readonly DietaryPreference[] DietaryPreferences =
    [
        Preference("d1000001", "Vegetarian"),
        Preference("d1000002", "Vegan"),
        Preference("d1000003", "Pescatarian"),
        Preference("d1000004", "Halal"),
        Preference("d1000005", "Kosher"),
        Preference("d1000006", "Gluten-free"),
        Preference("d1000007", "Dairy-free"),
        Preference("d1000008", "Lactose-free"),
        Preference("d1000009", "Low-carb"),
        Preference("d100000a", "Keto"),
        Preference("d100000b", "High-protein"),
        Preference("d100000c", "Low-sodium")
    ];

    public static readonly Cuisine[] Cuisines =
    [
        Cuisine("c1000001", "Lebanese"),
        Cuisine("c1000002", "Middle Eastern"),
        Cuisine("c1000003", "Mediterranean"),
        Cuisine("c1000004", "Armenian"),
        Cuisine("c1000005", "Turkish"),
        Cuisine("c1000006", "Greek"),
        Cuisine("c1000007", "Italian"),
        Cuisine("c1000008", "French"),
        Cuisine("c1000009", "American"),
        Cuisine("c100000a", "Mexican"),
        Cuisine("c100000b", "Indian"),
        Cuisine("c100000c", "Chinese"),
        Cuisine("c100000d", "Japanese"),
        Cuisine("c100000e", "Thai"),
        Cuisine("c100000f", "Korean")
    ];

    private static Guid Id(string prefix) => Guid.Parse($"{prefix}-0000-4000-8000-000000000000");

    private static Allergen Allergen(string prefix, string name) =>
        new() { AllergenID = Id(prefix), Name = name };

    private static DietaryPreference Preference(string prefix, string name) =>
        new() { DietaryPreferenceID = Id(prefix), Name = name };

    private static Cuisine Cuisine(string prefix, string name) =>
        new() { CuisineID = Id(prefix), Name = name };
}
