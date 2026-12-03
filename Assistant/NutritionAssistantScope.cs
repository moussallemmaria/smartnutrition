using System.Text.RegularExpressions;

namespace SmartNutrition.Assistant;

/// <summary>
/// FR-059 / BR-006. Local scope gate before any provider call. Unrelated
/// questions are refused without treating the assistant as general-purpose.
/// </summary>
public static class NutritionAssistantScope
{
    private static readonly string[] NutritionMarkers =
    [
        "nutrition", "nutrient", "calorie", "calories", "kcal", "protein", "carb", "carbs",
        "carbohydrate", "fat", "macro", "micronutrient", "meal", "meals", "breakfast", "lunch",
        "dinner", "snack", "recipe", "recipes", "ingredient", "diet", "dietary", "allergy",
        "allergies", "allergen", "vegan", "vegetarian", "water", "hydrat", "drink", "fiber",
        "fibre", "vitamin", "mineral", "weight", "bmi", "bmr", "tdee", "plan", "grocery",
        "portion", "serving", "food", "foods", "hungry", "appetite", "sugar", "sodium",
        "salt", "cholesterol", "iron", "calcium", "omega", "supplement", "fasting",
        "gluten", "lactose", "keto", "mediterranean", "cooking", "cook", "bake"
    ];

    private static readonly string[] OffTopicMarkers =
    [
        "write code", "programming", "javascript", "python script", "stock market",
        "cryptocurrency", "bitcoin", "politics", "election", "dating advice",
        "homework essay", "write a poem", "joke about", "tell me a joke", "movie recommendation"
    ];

    public const string RefusalMessage =
        "I can only help with nutrition topics such as food, calories, macronutrients, "
        + "meal planning, recipes, water, dietary preferences, and your nutrition plan. "
        + "Please ask a nutrition-related question.";

    public static bool IsNutritionRelated(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        var text = message.Trim().ToLowerInvariant();
        if (OffTopicMarkers.Any(marker => text.Contains(marker, StringComparison.Ordinal)))
        {
            return false;
        }

        return NutritionMarkers.Any(marker => ContainsMarker(text, marker));
    }

    private static bool ContainsMarker(string text, string marker)
    {
        if (marker.Contains(' ', StringComparison.Ordinal) || marker.Length <= 3)
        {
            return text.Contains(marker, StringComparison.Ordinal);
        }

        return Regex.IsMatch(
            text,
            $@"\b{Regex.Escape(marker)}\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
