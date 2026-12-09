using System.Text;

namespace SmartNutrition.Planning;

/// <summary>FR-011. Supported plan lengths and slot layouts.</summary>
public static class MealPlanRules
{
    // FR-011 says "a supported number of days" without listing them. 3, 7, and 14
    // are the project's assumption until the SRS names the periods.
    public static readonly IReadOnlyList<int> SupportedPeriods = [3, 7, 14];
    public const int DefaultPeriod = 7;

    // BR-007. Three options per meal is the standard.
    public const int OptionsPerSlot = 3;

    public const int DefaultMealsPerDay = 3;

    public static bool IsSupportedPeriod(int days) => SupportedPeriods.Contains(days);

    /// <summary>
    /// Main meals and snacks for a day, with each one's share of the daily calorie
    /// target. Every day also has one drink, which carries no calorie share.
    /// </summary>
    public static IReadOnlyList<(string SlotType, decimal Share)> LayoutFor(int? mealsPerDay)
    {
        IReadOnlyList<(string, decimal)> meals = (mealsPerDay ?? DefaultMealsPerDay) switch
        {
            1 => [("Lunch", 1.00m)],
            2 => [("Lunch", 0.50m), ("Dinner", 0.50m)],
            4 => [("Breakfast", 0.25m), ("Lunch", 0.35m), ("Dinner", 0.30m), ("Snack", 0.10m)],
            5 => [("Breakfast", 0.25m), ("Lunch", 0.30m), ("Dinner", 0.25m), ("Snack", 0.10m), ("Snack", 0.10m)],
            6 => [("Breakfast", 0.20m), ("Lunch", 0.30m), ("Dinner", 0.25m), ("Snack", 0.10m), ("Snack", 0.10m), ("Snack", 0.05m)],
            _ => [("Breakfast", 0.30m), ("Lunch", 0.40m), ("Dinner", 0.30m)]
        };

        return [.. meals, ("Drink", 0m)];
    }
}

public sealed record PlannerMeal(
    Guid MealId,
    string Name,
    string MealType,
    decimal Calories,
    decimal ProteinG,
    IReadOnlySet<Guid> AllergenIds,
    IReadOnlySet<Guid> DietaryPreferenceIds,
    IReadOnlySet<Guid> CuisineIds,
    IReadOnlyList<string> IngredientNames);

public sealed record PlannerProfile(
    decimal CalorieTarget,
    decimal ProteinTargetG,
    int WaterTargetMl,
    int? MealsPerDay,
    IReadOnlySet<Guid> AllergenIds,
    IReadOnlySet<Guid> DietaryPreferenceIds,
    IReadOnlySet<Guid> CuisineIds,
    IReadOnlyList<string> Dislikes,
    // FR-031. Soft ranking preference only; never bypasses IsAllowed.
    IReadOnlySet<Guid> FavoriteMealIds);

/// <summary>
/// FR-025 / FR-051 soft adaptation hints. Hard allergen/preference rules stay on
/// <see cref="PlannerProfile"/>. Null hints mean first-plan generation (FR-010).
/// </summary>
public sealed record AdaptationHints(
    string AdaptationLevel,
    IReadOnlySet<Guid> PreviousSelectedMealIds,
    bool StrongerVariety,
    bool EmphasizeCuisineMatch,
    IReadOnlyList<string> Reasons,
    // FR-051. Meals completed / skipped in the previous period, and FR-053 requested meals.
    IReadOnlySet<Guid>? CompletedMealIds = null,
    IReadOnlySet<Guid>? SkippedMealIds = null,
    IReadOnlySet<Guid>? DesiredMealIds = null,
    bool EmphasizeProtein = false);

public sealed record GeneratedSlot(string SlotType, decimal TargetCalories, IReadOnlyList<Guid> OptionMealIds);

public sealed record GeneratedDay(DateOnly Date, int WaterTargetMl, IReadOnlyList<GeneratedSlot> Slots);

public sealed class MealPlanGeneration
{
    private MealPlanGeneration(IReadOnlyList<GeneratedDay>? days, IReadOnlyList<string> unfilled)
    {
        Days = days;
        UnfilledSlotTypes = unfilled;
    }

    public bool Succeeded => Days is not null;
    public IReadOnlyList<GeneratedDay>? Days { get; }

    /// <summary>Slot types with no meal that satisfies every restriction.</summary>
    public IReadOnlyList<string> UnfilledSlotTypes { get; }

    public static MealPlanGeneration Ok(IReadOnlyList<GeneratedDay> days) => new(days, []);
    public static MealPlanGeneration Fail(IReadOnlyList<string> unfilled) => new(null, unfilled);
}

/// <summary>
/// FR-010 / FR-013. Pure and deterministic: the same inputs and seed always give
/// the same plan. No I/O and no clock.
///
/// Hard rules (a meal that breaks one is never offered):
///   BR-002  no ingredient carries a recorded allergen; meals without ingredient
///           data are excluded because they cannot be shown to be allergen-free
///   BR-003  the meal is listed as suitable for every recorded dietary preference,
///           and neither its name nor an ingredient matches a recorded dislike
/// Soft rules (ranking only): closeness to the slot's calorie share, protein,
/// preferred cuisines, FR-031 favorite meals, and variety across days.
/// Favorites never override allergens, dislikes, dietary preferences, or macros.
/// </summary>
public static class MealPlanGenerator
{
    private const decimal CuisineBonus = 0.15m;
    private const decimal AdvancedCuisineBonus = 0.22m;
    // FR-031. Mild preference so a suitable favorite ranks ahead of a near-equal non-favorite.
    private const decimal FavoriteBonus = 0.18m;
    private const decimal YesterdayPenalty = 0.6m;
    private const decimal TwoDaysAgoPenalty = 0.3m;
    private const decimal RepeatPenalty = 0.08m;
    private const decimal PriorPlanPenalty = 0.35m;
    private const decimal StrongPriorPlanPenalty = 0.7m;
    private const decimal ProteinWeight = 0.3m;
    // FR-051 / FR-053 history and questionnaire signals. Soft: hard filtering still applies.
    private const decimal CompletedBonus = 0.3m;
    private const decimal SkippedPenalty = 0.5m;
    private const decimal DesiredBonus = 0.35m;
    private const decimal ProteinEmphasis = 1.5m;
    private const decimal JitterWeight = 0.05m;

    public static MealPlanGeneration Generate(
        PlannerProfile profile,
        IReadOnlyList<PlannerMeal> catalog,
        DateOnly startDate,
        int days,
        int seed,
        AdaptationHints? adaptation = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);

        var allowed = catalog.Where(meal => IsAllowed(meal, profile)).ToList();
        var layout = MealPlanRules.LayoutFor(profile.MealsPerDay);

        var unfilled = layout
            .Select(slot => slot.SlotType)
            .Distinct()
            .Where(type => !allowed.Any(meal => meal.MealType == type))
            .ToList();
        if (unfilled.Count > 0)
        {
            return MealPlanGeneration.Fail(unfilled);
        }

        // history[dayIndex] = meals offered that day, by slot type.
        var history = new List<Dictionary<string, HashSet<Guid>>>();
        var timesOffered = new Dictionary<Guid, int>();
        var result = new List<GeneratedDay>(days);

        for (var dayIndex = 0; dayIndex < days; dayIndex++)
        {
            var offeredToday = new Dictionary<string, HashSet<Guid>>();
            var usedToday = new HashSet<Guid>();
            var slots = new List<GeneratedSlot>(layout.Count);

            foreach (var (slotType, share) in layout)
            {
                var target = Math.Round(profile.CalorieTarget * share, 0);
                var proteinTarget = profile.ProteinTargetG * share;
                var ranked = allowed
                    .Where(meal => meal.MealType == slotType)
                    .Select(meal => new
                    {
                        meal.MealId,
                        UsedToday = usedToday.Contains(meal.MealId),
                        Score = Score(
                            meal,
                            slotType,
                            target,
                            proteinTarget,
                            profile,
                            history,
                            dayIndex,
                            timesOffered,
                            seed,
                            adaptation)
                    })
                    // A second snack slot prefers meals not already offered today.
                    .OrderBy(item => item.UsedToday)
                    .ThenBy(item => item.Score)
                    .ThenBy(item => item.MealId)
                    .Take(MealPlanRules.OptionsPerSlot)
                    .Select(item => item.MealId)
                    .ToList();

                foreach (var mealId in ranked)
                {
                    usedToday.Add(mealId);
                    timesOffered[mealId] = timesOffered.GetValueOrDefault(mealId) + 1;
                }

                if (!offeredToday.TryGetValue(slotType, out var set))
                {
                    offeredToday[slotType] = set = [];
                }

                set.UnionWith(ranked);
                slots.Add(new GeneratedSlot(slotType, target, ranked));
            }

            history.Add(offeredToday);
            result.Add(new GeneratedDay(startDate.AddDays(dayIndex), profile.WaterTargetMl, slots));
        }

        return MealPlanGeneration.Ok(result);
    }

    /// <summary>
    /// FR-015. New options for one meal, under the same hard rules as a new plan,
    /// leaving out the meals in <paramref name="exclude"/> (the meal's current options
    /// and the rest of that day's suggestions). Fewer than three when the catalog
    /// has fewer suitable meals; empty when none fit.
    /// </summary>
    public static IReadOnlyList<Guid> SuggestReplacements(
        PlannerProfile profile,
        IReadOnlyList<PlannerMeal> catalog,
        string slotType,
        IReadOnlySet<Guid> exclude,
        int seed)
    {
        var layout = MealPlanRules.LayoutFor(profile.MealsPerDay);
        var share = layout.Where(slot => slot.SlotType == slotType).Select(slot => slot.Share).DefaultIfEmpty(0.25m).First();
        if (slotType == "Drink")
        {
            share = 0m;
        }

        var target = Math.Round(profile.CalorieTarget * share, 0);
        var proteinTarget = profile.ProteinTargetG * share;
        var noHistory = new List<Dictionary<string, HashSet<Guid>>>();
        var noRepeats = new Dictionary<Guid, int>();

        return catalog
            .Where(meal => meal.MealType == slotType && !exclude.Contains(meal.MealId) && IsAllowed(meal, profile))
            .Select(meal => new
            {
                meal.MealId,
                Score = Score(meal, slotType, target, proteinTarget, profile, noHistory, 0, noRepeats, seed)
            })
            .OrderBy(item => item.Score)
            .ThenBy(item => item.MealId)
            .Take(MealPlanRules.OptionsPerSlot)
            .Select(item => item.MealId)
            .ToList();
    }

    public static bool IsAllowed(PlannerMeal meal, PlannerProfile profile)
    {
        if (meal.IngredientNames.Count == 0)
        {
            return false;
        }

        if (meal.AllergenIds.Overlaps(profile.AllergenIds))
        {
            return false;
        }

        if (!profile.DietaryPreferenceIds.All(meal.DietaryPreferenceIds.Contains))
        {
            return false;
        }

        return !profile.Dislikes.Any(dislike => MatchesDislike(meal, dislike));
    }

    /// <summary>
    /// Whole-word match on the meal name and ingredient names, tolerant of simple
    /// plurals and known aliases: "egg" matches "Eggs, boiled" but not "Eggplant";
    /// "tomatoes" matches "Tomato"; "olives" matches "Black olives" / "Olive oil".
    /// </summary>
    public static bool MatchesDislike(PlannerMeal meal, string dislike)
    {
        var variants = FoodDislikeResolver.MatchingTokens(dislike);
        if (variants.Count == 0)
        {
            return false;
        }

        var normalizedDislike = Normalize(dislike).Trim();
        var plainOlive = FoodDislikeResolver.IsPlainOliveDislike(normalizedDislike);

        return new[] { meal.Name }.Concat(meal.IngredientNames)
            .Select(text =>
            {
                var normalized = Normalize(text);
                if (plainOlive && FoodDislikeResolver.IsOliveOilName(normalized))
                {
                    return null;
                }

                return " " + normalized + " ";
            })
            .Where(text => text is not null)
            .Any(text => variants.Any(variant => text!.Contains(" " + variant + " ", StringComparison.Ordinal)));
    }

    private static decimal Score(
        PlannerMeal meal,
        string slotType,
        decimal targetCalories,
        decimal proteinTarget,
        PlannerProfile profile,
        List<Dictionary<string, HashSet<Guid>>> history,
        int dayIndex,
        Dictionary<Guid, int> timesOffered,
        int seed,
        AdaptationHints? adaptation = null)
    {
        decimal score;
        if (targetCalories > 0)
        {
            score = Math.Abs(meal.Calories - targetCalories) / targetCalories;
            if (proteinTarget > 0 && meal.ProteinG < proteinTarget)
            {
                var proteinWeight = adaptation?.EmphasizeProtein == true ? ProteinWeight * ProteinEmphasis : ProteinWeight;
                score += proteinWeight * (proteinTarget - meal.ProteinG) / proteinTarget;
            }
        }
        else
        {
            // Drinks: prefer light ones without excluding the rest.
            score = 0.2m * meal.Calories / 200m;
        }

        if (meal.CuisineIds.Overlaps(profile.CuisineIds))
        {
            score -= adaptation?.EmphasizeCuisineMatch == true ? AdvancedCuisineBonus : CuisineBonus;
        }

        // FR-031. Soft preference after hard IsAllowed filtering and calorie/protein scoring.
        if (profile.FavoriteMealIds.Contains(meal.MealId))
        {
            score -= FavoriteBonus;
        }

        if (dayIndex >= 1 && Offered(history[dayIndex - 1], slotType, meal.MealId))
        {
            score += YesterdayPenalty;
        }

        if (dayIndex >= 2 && Offered(history[dayIndex - 2], slotType, meal.MealId))
        {
            score += TwoDaysAgoPenalty;
        }

        score += RepeatPenalty * timesOffered.GetValueOrDefault(meal.MealId);

        // FR-051: subsequent plans consider previous meal selections for variety.
        if (adaptation?.PreviousSelectedMealIds.Contains(meal.MealId) == true)
        {
            score += adaptation.StrongerVariety ? StrongPriorPlanPenalty : PriorPlanPenalty;
        }

        // FR-051. A meal the user completed eases the variety penalty; one they skipped
        // (and never completed) is offered less. FR-053: requested meals are favored.
        if (adaptation?.CompletedMealIds?.Contains(meal.MealId) == true)
        {
            score -= CompletedBonus;
        }
        else if (adaptation?.SkippedMealIds?.Contains(meal.MealId) == true)
        {
            score += SkippedPenalty;
        }

        if (adaptation?.DesiredMealIds?.Contains(meal.MealId) == true)
        {
            score -= DesiredBonus;
        }

        score += JitterWeight * Jitter(meal.MealId, dayIndex, seed);
        return score;
    }

    private static bool Offered(Dictionary<string, HashSet<Guid>> day, string slotType, Guid mealId) =>
        day.TryGetValue(slotType, out var set) && set.Contains(mealId);

    // Stable pseudo-random value in [0, 1) so different users see different
    // orderings of equally good meals, while one user's plan stays reproducible.
    private static decimal Jitter(Guid mealId, int dayIndex, int seed)
    {
        unchecked
        {
            var hash = (uint)seed;
            foreach (var b in mealId.ToByteArray())
            {
                hash = (hash ^ b) * 16777619u;
            }

            hash = (hash ^ (uint)dayIndex) * 16777619u;
            return (hash % 1000u) / 1000m;
        }
    }

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');
                lastWasSpace = true;
            }
        }

        return builder.ToString().Trim();
    }
}
