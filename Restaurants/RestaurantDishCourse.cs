using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace SmartNutrition.Restaurants;

/// <summary>
/// FR-034. Sorts a restaurant dish into a course from its menu name (and, for sweets, its
/// description), so a meal of the plan is only offered dishes of the matching kind:
/// mains and sides for breakfast, lunch, and dinner; sides and sweets for snacks;
/// non-alcoholic drinks for the drink. Sauces and alcohol are never suggested.
/// Mains and sides also get a time of day (<see cref="MealTime"/>), so breakfast is offered
/// morning dishes, lunch the midday plates, and dinner neither of the two.
/// Menus carry no course field, so this is a keyword match on English, transliterated
/// Lebanese, and Arabic menu words. Pure: no I/O.
/// </summary>
public static class RestaurantDishCourse
{
    public enum Course
    {
        Main,
        Side,
        Dessert,
        Drink,
        Condiment,
    }

    /// <summary>When in the day a main or side is eaten.</summary>
    public enum MealTime
    {
        /// <summary>Fits lunch and dinner (grills, burgers, sandwiches, salads).</summary>
        AnyTime,

        /// <summary>A breakfast dish only (manakish, foul, labneh, omelette).</summary>
        Morning,

        /// <summary>Fits breakfast as well as lunch and dinner (dishes with eggs, fatteh).</summary>
        MorningOrLater,

        /// <summary>A midday plate only (rice plates, stews, the dish of the day).</summary>
        Midday,
    }

    private static readonly string[] MorningOnlyWords =
    [
        "breakfast", "manakish", "manaqish", "manoushe", "man'oushe", "manousheh", "mana'eesh", "zaatar", "za'atar",
        "labneh", "labne", "foul", "fool", "ful medames", "omelette", "omelet", "shakshuka", "pancake", "croissant",
        "ka'ak", "kaak", "فطور", "منقوشة", "مناقيش", "لبنة", "فول", "عجة",
    ];

    private static readonly string[] MorningOrLaterWords =
        ["egg", "fatteh", "fattit", "fatte", "بيض", "فتة"];

    private static readonly string[] MiddayWords =
    [
        "plat du jour", "dish of the day", "rice", "biryani", "kabsa", "kabse", "molokhia",
        "mulukhiyah", "fasolya", "faswlya", "bamia", "koussa", "warak", "stuffed", "shishbarak", "sheshberek", "sayadieh",
        "siyadieh", "maqluba", "makloubeh", "mjadra", "moghrabieh", "طبق اليوم", "كبسة", "صيادية", "ملوخية", "فاصوليا",
        "بامية", "كوسا", "ورق عنب", "شيشبرك", "مقلوبة", "مجدرة", "برياني", "مع رز", "ورز",
    ];

    private static readonly string[] AlcoholWords =
        ["beer", "almaza", "heineken", "elmir", "wine", "arak", "vodka", "whisky", "whiskey", "cocktail", "gin", "rum", "tequila", "champagne", "بيرة", "نبيذ", "عرق"];

    private static readonly string[] DrinkWords =
    [
        "water", "pellegrino", "juice", "lemonade", "iced tea", "tea", "tisane", "coffee", "espresso", "cappuccino",
        "latte", "soft drink", "soda", "cola", "coca-cola", "pepsi", "smoothie", "milkshake", "ayran", "jallab", "beer", "almaza", "heineken",
        "elmir", "wine", "arak", "cocktail", "ماء", "مياه", "عصير", "قهوة", "شاي", "مشروب", "بيرة", "ليموناضة",
    ];

    private static readonly string[] DessertWords =
    [
        "dessert", "pudding", "cake", "cupcake", "booza", "ice cream", "sorbet", "baklawa", "baklava", "namoura", "karabij", "ossmaliye",
        "osmalieh", "haytaliye", "knefeh", "kunafa", "kenafeh", "halawet", "mouhalabieh", "mhalabieh", "brownie", "cookie",
        "biscuit", "tiramisu", "cheesecake", "waffle", "donut", "doughnut", "maamoul", "sfouf",
        "حلوى", "حلويات", "بوظة", "كعكة", "كيك", "بودنغ", "آيس كريم", "كنافة", "بقلاوة",
    ];

    private static readonly string[] CondimentWords =
        ["garlic paste", "toum", "علبة ثوم"];

    private static readonly string[] SideWords =
    [
        "salad", "fries", "freis", "potato box", "hummus", "houmous", "moutabal", "baba ghanoush", "fattoush", "tabbouleh",
        "soup", "سلطة", "بطاطا", "حمص", "شوربة",
    ];

    /// <summary>The dish's course. Anything not recognised as another course is a main.</summary>
    public static Course Classify(string? name, string? displayName, string? description)
    {
        var title = $" {name} {displayName} ".ToLowerInvariant();
        var details = (description ?? string.Empty).ToLowerInvariant();

        // Garlic paste and boxes of toum are condiments, not a meal.
        if (ContainsAny(title, CondimentWords))
        {
            return Course.Condiment;
        }

        if (ContainsAny(title, DrinkWords))
        {
            return Course.Drink;
        }

        if (ContainsAny(title, DessertWords) || details.Contains("dessert") || details.Contains("حلوى"))
        {
            return Course.Dessert;
        }

        return ContainsAny(title, SideWords) ? Course.Side : Course.Main;
    }

    /// <summary>The time of day a main or side is eaten, from its menu name.</summary>
    public static MealTime TimeOfDay(string? name, string? displayName)
    {
        var title = $" {name} {displayName} ".ToLowerInvariant();
        if (ContainsAny(title, MorningOnlyWords))
        {
            return MealTime.Morning;
        }

        if (ContainsAny(title, MorningOrLaterWords))
        {
            return MealTime.MorningOrLater;
        }

        return ContainsAny(title, MiddayWords) ? MealTime.Midday : MealTime.AnyTime;
    }

    /// <summary>
    /// Whether a dish fits a meal of this type of the plan: its course, and for breakfast, lunch,
    /// and dinner also its time of day.
    /// </summary>
    public static bool FitsMeal(string? name, string? displayName, string? description, string? slotType)
    {
        var course = Classify(name, displayName, description);
        if (!FitsSlot(course, slotType))
        {
            return false;
        }

        if (course is not (Course.Main or Course.Side))
        {
            return true;
        }

        return FitsTime(TimeOfDay(name, displayName), slotType);
    }

    /// <summary>Whether a main or side eaten at this time of day fits a meal of this type.</summary>
    public static bool FitsTime(MealTime time, string? slotType) => (slotType ?? string.Empty) switch
    {
        "Breakfast" => time is MealTime.Morning or MealTime.MorningOrLater,
        "Lunch" => time is not MealTime.Morning,
        "Dinner" => time is MealTime.AnyTime or MealTime.MorningOrLater,
        _ => true,
    };

    /// <summary>True when the dish name shows an alcoholic drink ("non-alcoholic" ones are fine).</summary>
    public static bool IsAlcoholic(string? name, string? displayName)
    {
        var title = $" {name} {displayName} ".ToLowerInvariant();
        if (title.Contains("non-alcoholic") || title.Contains("non alcoholic") || title.Contains("alcohol-free") || title.Contains("خالية من الكحول"))
        {
            return false;
        }

        return ContainsAny(title, AlcoholWords);
    }

    /// <summary>Whether a dish of this course fits a meal of this type of the plan.</summary>
    public static bool FitsSlot(Course course, string? slotType) => (slotType ?? string.Empty) switch
    {
        "Drink" => course == Course.Drink,
        "Snack" => course is Course.Side or Course.Dessert,
        _ => course is Course.Main or Course.Side,
    };

    private static readonly ConcurrentDictionary<string[], Regex> WordPatterns = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// True when the text holds one of the words as a whole word, so "arak" does not match
    /// "warak", "egg" does not match "eggplant", and بيرة does not match كبيرة. A plural ending
    /// (s, es) and an Arabic prefix (ال، و، ب) are allowed.
    /// </summary>
    private static bool ContainsAny(string text, string[] words) =>
        WordPatterns.GetOrAdd(words, list => new Regex(
            @"(?<!\p{L})(?:وال|بال|ال|و|ب)?(?:" + string.Join("|", list.Select(word => Regex.Escape(word.Trim()))) + @")(?:s|es)?(?!\p{L})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant)).IsMatch(text);
}
