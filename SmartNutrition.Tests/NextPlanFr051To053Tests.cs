using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-051 Future Planning and FR-053 Next-Plan: the previous period and the questionnaire
// actually change the next plan, not just its explanation.
public class NextPlanFr051To053Tests
{
    private static readonly DateOnly Start = new(2026, 12, 6);

    [Fact]
    public async Task A_skipped_meal_is_no_longer_the_first_option()
    {
        var catalog = await LoadCatalogAsync();
        var baseline = FirstDinnerOption(MealPlanGenerator.Generate(Profile(), catalog, Start, 1, seed: 21, Hints()));

        var adapted = MealPlanGenerator.Generate(Profile(), catalog, Start, 1, seed: 21, Hints(skipped: new HashSet<Guid> { baseline }));

        Assert.NotEqual(baseline, FirstDinnerOption(adapted));
    }

    [Fact]
    public async Task A_completed_meal_is_favored_over_one_only_selected_before()
    {
        // Four identical dinners so only the history signals differ.
        var real = await LoadCatalogAsync();
        var template = real.First(meal => meal.MealType == "Dinner");
        var dinners = Enumerable.Range(1, 4)
            .Select(index => template with { MealId = Guid.NewGuid(), Name = $"Test dinner {index}" })
            .ToList();
        var catalog = real.Where(meal => meal.MealType != "Dinner").Concat(dinners).ToList();
        var onlySelected = dinners[0].MealId;
        var completed = dinners[1].MealId;

        var plan = MealPlanGenerator.Generate(
            Profile(), catalog, Start, 1, seed: 5,
            Hints(previous: new HashSet<Guid> { onlySelected, completed }, completed: new HashSet<Guid> { completed }));

        var options = DinnerOptions(plan);
        Assert.Equal(3, options.Count);
        Assert.Contains(completed, options);
        Assert.DoesNotContain(onlySelected, options);
    }

    [Fact]
    public async Task A_requested_meal_is_offered()
    {
        var catalog = await LoadCatalogAsync();
        var offered = DinnerOptions(MealPlanGenerator.Generate(Profile(), catalog, Start, 1, seed: 8, Hints())).ToHashSet();
        var wanted = catalog.First(meal => meal.MealType == "Dinner" && !offered.Contains(meal.MealId));

        var adapted = MealPlanGenerator.Generate(
            Profile(), catalog, Start, 1, seed: 8, Hints(desired: new HashSet<Guid> { wanted.MealId }));

        Assert.Contains(wanted.MealId, DinnerOptions(adapted));
    }

    [Fact]
    public async Task Desired_meal_text_matches_catalog_names_and_ingredients()
    {
        var catalog = await LoadCatalogAsync();
        var anyMeal = catalog.First();
        var ingredient = anyMeal.IngredientNames[0];

        var byName = NextPlanHistory.MatchDesiredMeals(anyMeal.Name, catalog);
        Assert.Contains(anyMeal.MealId, byName);

        var byIngredient = NextPlanHistory.MatchDesiredMeals($"  , {ingredient};", catalog);
        Assert.Contains(anyMeal.MealId, byIngredient);

        Assert.Empty(NextPlanHistory.MatchDesiredMeals("zzqx unicorn stew", catalog));
        Assert.Empty(NextPlanHistory.MatchDesiredMeals(null, catalog));
        Assert.Empty(NextPlanHistory.MatchDesiredMeals("a", catalog));
    }

    [Fact]
    public void History_summary_describes_each_recorded_signal_without_inventing_targets()
    {
        var outcome = NextPlanHistory.Describe(
            new NextPlanHistory.PeriodSummary(
                CompletedMeals: 10, SkippedMeals: 4, CompletedDrinks: 3, SkippedDrinks: 1,
                WaterLoggedMl: 3000, WaterTargetMl: 14000, Workouts: 4, Steps: 25000,
                FirstWeightKg: 70m, LastWeightKg: 68.5m, ProfileWeightKg: 70m),
            isAdvanced: true);

        Assert.Contains(outcome.Reasons, reason => reason.Contains("10 completed, 4 skipped", StringComparison.Ordinal));
        Assert.Contains(outcome.Reasons, reason => reason.Contains("drink history", StringComparison.Ordinal));
        Assert.Contains(outcome.Reasons, reason => reason.Contains("3000 ml", StringComparison.Ordinal));
        Assert.Contains(outcome.Reasons, reason => reason.Contains("4 workout(s)", StringComparison.Ordinal));
        Assert.Contains(outcome.Reasons, reason => reason.Contains("70 kg to 68.5 kg", StringComparison.Ordinal));
        Assert.Contains(outcome.Suggestions, note => note.Contains("Water reminders", StringComparison.Ordinal));
        Assert.Contains(outcome.Suggestions, note => note.Contains("activity level", StringComparison.Ordinal));
        Assert.Contains(outcome.Suggestions, note => note.Contains("68.5 kg", StringComparison.Ordinal));
        Assert.True(outcome.EmphasizeProtein);
    }

    [Fact]
    public void Protein_emphasis_is_premium_only_and_empty_history_says_nothing()
    {
        var training = new NextPlanHistory.PeriodSummary(0, 0, 0, 0, 0, 0, Workouts: 5, Steps: 0, null, null, null);
        Assert.False(NextPlanHistory.Describe(training, isAdvanced: false).EmphasizeProtein);
        Assert.True(NextPlanHistory.Describe(training, isAdvanced: true).EmphasizeProtein);

        var empty = NextPlanHistory.Describe(new NextPlanHistory.PeriodSummary(0, 0, 0, 0, 0, 0, 0, 0, null, null, 70m), isAdvanced: false);
        Assert.Empty(empty.Reasons);
        Assert.Empty(empty.Suggestions);
    }

    [Fact]
    public void Questionnaire_asks_for_desired_meals_as_an_optional_core_question()
    {
        var desired = Assert.Single(AdaptiveMealPlanQuestions.Core, item => item.Code == AdaptiveMealPlanQuestions.DesiredMeals);
        Assert.Equal("Core", desired.Kind);
        Assert.False(desired.Required);
    }

    private static Guid FirstDinnerOption(MealPlanGeneration plan) => DinnerOptions(plan)[0];

    private static List<Guid> DinnerOptions(MealPlanGeneration plan)
    {
        Assert.True(plan.Succeeded);
        return plan.Days![0].Slots.Single(slot => slot.SlotType == "Dinner").OptionMealIds.ToList();
    }

    private static AdaptationHints Hints(
        IReadOnlySet<Guid>? previous = null,
        IReadOnlySet<Guid>? completed = null,
        IReadOnlySet<Guid>? skipped = null,
        IReadOnlySet<Guid>? desired = null) =>
        new(
            AdaptationLevel: "Basic",
            PreviousSelectedMealIds: previous ?? new HashSet<Guid>(),
            StrongerVariety: false,
            EmphasizeCuisineMatch: false,
            Reasons: [],
            CompletedMealIds: completed,
            SkippedMealIds: skipped,
            DesiredMealIds: desired);

    private static PlannerProfile Profile() =>
        new(
            CalorieTarget: 1850m,
            ProteinTargetG: 120m,
            WaterTargetMl: 2275,
            MealsPerDay: 3,
            AllergenIds: new HashSet<Guid>(),
            DietaryPreferenceIds: new HashSet<Guid>(),
            CuisineIds: new HashSet<Guid>(),
            Dislikes: [],
            FavoriteMealIds: new HashSet<Guid>());

    private static async Task<IReadOnlyList<PlannerMeal>> LoadCatalogAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
    }
}
