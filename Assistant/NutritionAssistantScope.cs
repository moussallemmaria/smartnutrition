using System.Text.RegularExpressions;

namespace SmartNutrition.Assistant;

/// <summary>
/// FR-059 / BR-006. Local scope gate before any provider call. Unrelated
/// questions are refused without treating the assistant as general-purpose.
/// </summary>
public static class NutritionAssistantScope
{
    // Whole words; a trailing "s"/"es" is allowed, so "carb" matches "carbs" but "fat" never
    // matches "father" and "bmi" never matches "submit".
    private static readonly string[] NutritionWords =
    [
        "nutrition", "nutritional", "nutrient", "calorie", "kcal", "protein", "carb", "carbohydrate",
        "fat", "macro", "macronutrient", "micronutrient", "meal", "breakfast", "lunch", "dinner",
        "snack", "recipe", "ingredient", "diet", "dietary", "dietitian", "allergy", "allergies",
        "allergen", "vegan", "vegetarian", "pescatarian", "water", "drink", "fiber", "fibre",
        "vitamin", "mineral", "weight", "bmi", "bmr", "tdee", "grocery", "groceries", "portion",
        "serving", "food", "hungry", "appetite", "sugar", "sodium", "salt", "cholesterol", "iron",
        "calcium", "omega", "supplement", "fasting", "gluten", "lactose", "keto", "mediterranean",
        "cooking", "cook", "bake", "eat", "eating", "ate", "fruit", "vegetable", "veggie",
        "yogurt", "egg", "oat", "rice", "bean", "chicken", "fish", "meat", "milk", "cheese",
        "smoothie", "juice", "coffee", "tea", "caffeine", "hydration", "hydrate", "hydrated"
    ];

    // Phrases that only count together ("plan" alone could be a trip plan).
    private static readonly string[] NutritionPhrases =
    [
        "meal plan", "my plan", "nutrition plan", "diet plan", "food plan", "next plan",
        "plan my meals", "weight loss", "lose weight", "gain weight", "muscle gain"
    ];

    // Clear signals of a general-purpose request. These win over nutrition words and over
    // an earlier nutrition question in the same conversation.
    private static readonly string[] OffTopicMarkers =
    [
        "write code", "programming", "javascript", "python", "java ", "c#", "sql", "html", "css",
        "algorithm", "debug", "stock market", "stocks", "crypto", "bitcoin", "politics", "election",
        "vote for", "president", "dating advice", "homework", "essay", "write a poem", "poem about",
        "joke", "movie", "tv show", "song", "lyrics", "weather", "football", "soccer", "basketball",
        "nba", "capital of", "translate", "math problem", "solve the equation", "video game",
        "travel itinerary", "flight", "hotel", "mortgage", "loan", "invest", "news today",
        "who won", "religion", "horoscope"
    ];

    // A nutrition conversation may continue with a short follow-up ("and for dinner?"),
    // but not with a long unrelated request.
    public const int MaxFollowUpWords = 12;

    public const string RefusalMessage =
        "I can only help with nutrition topics such as food, calories, macronutrients, "
        + "meal planning, recipes, water, dietary preferences, and your nutrition plan. "
        + "Please ask a nutrition-related question.";

    /// <summary>FR-023: the exact reply the provider is told to give for a question outside nutrition.</summary>
    public const string ModelRefusalMarker = "OFF_TOPIC";

    // Harmless wrapping a model may add around the marker: quotes, backticks, asterisks and end punctuation.
    private static readonly char[] MarkerWrapping = ['"', '\'', '`', '*', '.', '!', '\u201C', '\u201D', '\u2018', '\u2019'];

    /// <summary>
    /// FR-023: whether a provider reply is the refusal marker. Only the whole reply counts (case-insensitive, with
    /// harmless quotes or punctuation around it); a normal answer that merely mentions the marker is not a refusal.
    /// </summary>
    public static bool IsModelRefusal(string? reply) =>
        reply is not null
        && string.Equals(reply.Trim().Trim(MarkerWrapping).Trim(), ModelRefusalMarker, StringComparison.OrdinalIgnoreCase);

    public static bool IsNutritionRelated(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        var text = Normalize(message);
        if (IsClearlyOffTopic(text))
        {
            return false;
        }

        return NutritionPhrases.Any(phrase => text.Contains(phrase, StringComparison.Ordinal))
            || NutritionWords.Any(word => ContainsWord(text, word));
    }

    /// <summary>
    /// FR-059. Whether a message may be answered in an ongoing conversation: either it is
    /// about nutrition itself, or it is a short follow-up with no off-topic signal and the
    /// conversation is already about nutrition.
    /// </summary>
    public static bool IsInScope(string? message, bool conversationIsAboutNutrition)
    {
        if (IsNutritionRelated(message))
        {
            return true;
        }

        if (!conversationIsAboutNutrition || string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        var text = Normalize(message);
        if (IsClearlyOffTopic(text))
        {
            return false;
        }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        return words <= MaxFollowUpWords;
    }

    private static bool IsClearlyOffTopic(string text) =>
        OffTopicMarkers.Any(marker => text.Contains(marker, StringComparison.Ordinal));

    private static string Normalize(string message) =>
        " " + Regex.Replace(message.Trim().ToLowerInvariant(), @"\s+", " ") + " ";

    private static bool ContainsWord(string text, string word) =>
        Regex.IsMatch(
            text,
            $@"\b{Regex.Escape(word)}(s|es)?\b",
            RegexOptions.CultureInvariant);
}
