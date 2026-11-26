using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-010 / FR-013 / BR-002 / BR-003, run against the real seeded starter catalog.
public class MealPlanGeneratorTests
{
    private static readonly DateOnly Start = new(2026, 11, 14);

    [Fact]
    public async Task Seeded_catalog_is_complete_and_every_meal_has_ingredients()
    {
        var (catalog, _) = await LoadAsync();

        Assert.True(catalog.Count >= 60);
        Assert.All(catalog, meal => Assert.NotEmpty(meal.IngredientNames));
        foreach (var type in new[] { "Breakfast", "Lunch", "Dinner", "Snack", "Drink" })
        {
            Assert.True(catalog.Count(meal => meal.MealType == type) >= 8, type);
        }
    }

    [Fact]
    public async Task A_recorded_allergen_is_never_offered()
    {
        var (catalog, lookups) = await LoadAsync();

        foreach (var allergen in lookups.Allergens)
        {
            var profile = Profile(allergens: new HashSet<Guid> { allergen.AllergenID });
            var plan = MealPlanGenerator.Generate(profile, catalog, Start, 14, seed: 7);

            Assert.True(plan.Succeeded, allergen.Name);
            var offered = OfferedMeals(plan, catalog);
            Assert.DoesNotContain(offered, meal => meal.AllergenIds.Contains(allergen.AllergenID));
        }
    }

    [Fact]
    public async Task Every_offered_meal_fits_each_recorded_dietary_preference()
    {
        var (catalog, lookups) = await LoadAsync();

        foreach (var preference in lookups.Preferences)
        {
            var profile = Profile(preferences: new HashSet<Guid> { preference.DietaryPreferenceID });
            var plan = MealPlanGenerator.Generate(profile, catalog, Start, 7, seed: 3);

            Assert.True(plan.Succeeded, preference.Name);
            Assert.All(
                OfferedMeals(plan, catalog),
                meal => Assert.Contains(preference.DietaryPreferenceID, meal.DietaryPreferenceIds));
        }
    }

    [Fact]
    public async Task Combined_restrictions_still_never_break_a_hard_rule()
    {
        var (catalog, lookups) = await LoadAsync();
        var allergens = lookups.Allergens
            .Where(item => item.Name is "Milk" or "Gluten" or "Tree nuts" or "Sesame")
            .Select(item => item.AllergenID)
            .ToHashSet();
        var vegan = lookups.Preferences.Single(item => item.Name == "Vegan").DietaryPreferenceID;
        var profile = Profile(allergens: allergens, preferences: new HashSet<Guid> { vegan }, dislikes: ["banana"]);

        var plan = MealPlanGenerator.Generate(profile, catalog, Start, 7, seed: 11);

        Assert.True(plan.Succeeded);
        Assert.All(OfferedMeals(plan, catalog), meal =>
        {
            Assert.False(meal.AllergenIds.Overlaps(allergens));
            Assert.Contains(vegan, meal.DietaryPreferenceIds);
            Assert.DoesNotContain(meal.IngredientNames, name => name.Contains("Banana", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public async Task Impossible_restrictions_report_the_unfilled_meal_types()
    {
        var (catalog, lookups) = await LoadAsync();
        var preferences = lookups.Preferences
            .Where(item => item.Name is "Vegan" or "Keto")
            .Select(item => item.DietaryPreferenceID)
            .ToHashSet();

        var plan = MealPlanGenerator.Generate(Profile(preferences: preferences), catalog, Start, 3, seed: 1);

        Assert.False(plan.Succeeded);
        Assert.Null(plan.Days);
        Assert.NotEmpty(plan.UnfilledSlotTypes);
    }

    [Fact]
    public void Dislikes_match_whole_words_and_simple_plurals()
    {
        var omelette = Meal("Vegetable omelette", "Eggs, boiled", "Spinach");
        var maghmour = Meal("Eggplant and chickpea maghmour", "Eggplant, roasted", "Chickpeas, cooked");

        Assert.True(MealPlanGenerator.MatchesDislike(omelette, "egg"));
        Assert.True(MealPlanGenerator.MatchesDislike(omelette, " EGGS "));
        Assert.False(MealPlanGenerator.MatchesDislike(maghmour, "egg"));
        Assert.True(MealPlanGenerator.MatchesDislike(maghmour, "chickpea"));
        Assert.True(MealPlanGenerator.MatchesDislike(maghmour, "eggplant"));
        Assert.False(MealPlanGenerator.MatchesDislike(maghmour, "a"));
    }

    [Fact]
    public void Tomato_cucumber_olive_aliases_match_ingredients()
    {
        var salad = Meal("Greek salad", "Tomato", "Cucumber", "Black olives", "Olive oil", "Feta");
        var carrotSnack = Meal("Hummus and carrot", "Hummus", "Carrot");

        Assert.True(MealPlanGenerator.MatchesDislike(salad, "tomatoes"));
        Assert.True(MealPlanGenerator.MatchesDislike(salad, "cucumbers"));
        Assert.True(MealPlanGenerator.MatchesDislike(salad, "olives"));
        Assert.False(MealPlanGenerator.MatchesDislike(Meal("Dressing", "Olive oil"), "olives"));
        Assert.True(MealPlanGenerator.MatchesDislike(Meal("Dressing", "Olive oil"), "olive oil"));
        Assert.False(MealPlanGenerator.MatchesDislike(carrotSnack, "tomatoes"));
        Assert.False(MealPlanGenerator.MatchesDislike(carrotSnack, "cucumbers"));
        Assert.False(MealPlanGenerator.MatchesDislike(carrotSnack, "olives"));
    }

    [Fact]
    public async Task Explicit_dislikes_exclude_matching_ingredients_but_keep_other_vegetables()
    {
        var (catalog, _) = await LoadAsync();
        var dislikes = FoodDislikeResolver.Resolve(
            ["Tomatoes", "Cucumbers", "Olives", "Pickles"],
            planningPreferences: null,
            catalog.SelectMany(meal => meal.IngredientNames).Distinct());

        var plan = MealPlanGenerator.Generate(Profile(dislikes: dislikes), catalog, Start, 7, seed: 13);
        Assert.True(plan.Succeeded);

        var offered = OfferedMeals(plan, catalog);
        Assert.All(offered, meal =>
        {
            Assert.False(MealPlanGenerator.MatchesDislike(meal, "tomato"));
            Assert.False(MealPlanGenerator.MatchesDislike(meal, "cucumber"));
            Assert.False(MealPlanGenerator.MatchesDislike(meal, "olive"));
            Assert.False(MealPlanGenerator.MatchesDislike(meal, "pickle"));
        });

        // Unrelated vegetables remain available somewhere in the catalog filter.
        Assert.Contains(
            catalog.Where(meal => MealPlanGenerator.IsAllowed(meal, Profile(dislikes: dislikes))),
            meal => meal.IngredientNames.Any(name =>
                name.Contains("Carrot", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Spinach", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Zucchini", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Broccoli", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Planning_note_dislikes_exclude_tomato_meals_from_generated_options()
    {
        var (catalog, _) = await LoadAsync();
        var dislikes = FoodDislikeResolver.Resolve(
            structuredDislikes: [],
            planningPreferences: "I dislike tomatoes, cucumbers, olives and pickles.",
            catalogFoodNames: catalog.SelectMany(meal => meal.IngredientNames).Distinct());

        Assert.Contains(dislikes, item => item.Contains("Tomato", StringComparison.OrdinalIgnoreCase));
        var plan = MealPlanGenerator.Generate(Profile(dislikes: dislikes), catalog, Start, 5, seed: 4);
        Assert.True(plan.Succeeded);
        Assert.DoesNotContain(
            OfferedMeals(plan, catalog),
            meal => meal.IngredientNames.Any(name => name.Contains("Tomato", StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData(null, new[] { "Breakfast", "Lunch", "Dinner", "Drink" })]
    [InlineData(1, new[] { "Lunch", "Drink" })]
    [InlineData(4, new[] { "Breakfast", "Lunch", "Dinner", "Snack", "Drink" })]
    [InlineData(6, new[] { "Breakfast", "Lunch", "Dinner", "Snack", "Snack", "Snack", "Drink" })]
    public void Layout_follows_meals_per_day_and_always_adds_a_drink(int? mealsPerDay, string[] expected)
    {
        var layout = MealPlanRules.LayoutFor(mealsPerDay);

        Assert.Equal(expected, layout.Select(slot => slot.SlotType));
        Assert.Equal(1.00m, layout.Sum(slot => slot.Share));
    }

    [Fact]
    public async Task Plan_covers_the_period_with_three_options_per_slot()
    {
        var (catalog, _) = await LoadAsync();

        var plan = MealPlanGenerator.Generate(Profile(mealsPerDay: 5), catalog, Start, 7, seed: 5);

        Assert.True(plan.Succeeded);
        Assert.Equal(7, plan.Days!.Count);
        Assert.Equal(Enumerable.Range(0, 7).Select(Start.AddDays), plan.Days.Select(day => day.Date));
        Assert.All(plan.Days, day =>
        {
            Assert.Equal(6, day.Slots.Count);
            Assert.Equal(2275, day.WaterTargetMl);
            Assert.All(day.Slots, slot =>
            {
                Assert.Equal(MealPlanRules.OptionsPerSlot, slot.OptionMealIds.Count);
                Assert.Equal(slot.OptionMealIds.Count, slot.OptionMealIds.Distinct().Count());
            });

            // Two snack slots on one day do not show the same meals.
            var snacks = day.Slots.Where(slot => slot.SlotType == "Snack").ToList();
            Assert.Empty(snacks[0].OptionMealIds.Intersect(snacks[1].OptionMealIds));
        });
    }

    [Fact]
    public async Task Top_choice_varies_from_one_day_to_the_next()
    {
        var (catalog, _) = await LoadAsync();

        var plan = MealPlanGenerator.Generate(Profile(), catalog, Start, 7, seed: 9);

        foreach (var type in new[] { "Breakfast", "Lunch", "Dinner" })
        {
            var tops = plan.Days!.Select(day => day.Slots.Single(slot => slot.SlotType == type).OptionMealIds[0]).ToList();
            for (var index = 1; index < tops.Count; index++)
            {
                Assert.NotEqual(tops[index - 1], tops[index]);
            }
        }
    }

    [Fact]
    public async Task Same_inputs_and_seed_give_the_same_plan()
    {
        var (catalog, _) = await LoadAsync();

        var first = MealPlanGenerator.Generate(Profile(), catalog, Start, 7, seed: 42);
        var second = MealPlanGenerator.Generate(Profile(), catalog, Start, 7, seed: 42);

        Assert.Equal(
            first.Days!.SelectMany(day => day.Slots).SelectMany(slot => slot.OptionMealIds),
            second.Days!.SelectMany(day => day.Slots).SelectMany(slot => slot.OptionMealIds));
    }

    [Fact]
    public async Task Preferred_cuisines_rank_higher()
    {
        var (catalog, lookups) = await LoadAsync();
        var lebanese = lookups.Cuisines.Single(item => item.Name == "Lebanese").CuisineID;

        int LebaneseTopChoices(PlannerProfile profile) =>
            MealPlanGenerator.Generate(profile, catalog, Start, 7, seed: 2).Days!
                .SelectMany(day => day.Slots)
                .Count(slot => catalog.Single(meal => meal.MealId == slot.OptionMealIds[0]).CuisineIds.Contains(lebanese));

        Assert.True(LebaneseTopChoices(Profile(cuisines: new HashSet<Guid> { lebanese })) > LebaneseTopChoices(Profile()));
    }

    // FR-031. Favorites soft-rank higher when already allowed; they never bypass hard filters.
    [Fact]
    public async Task Favorite_meals_rank_higher_when_suitable()
    {
        var (catalog, _) = await LoadAsync();
        var allowed = catalog.Where(meal => MealPlanGenerator.IsAllowed(meal, Profile())).ToList();
        var favorite = allowed.First(meal => meal.MealType == "Lunch");

        int FavoriteTopChoices(PlannerProfile profile) =>
            MealPlanGenerator.Generate(profile, catalog, Start, 7, seed: 11).Days!
                .SelectMany(day => day.Slots)
                .Count(slot => slot.OptionMealIds[0] == favorite.MealId);

        Assert.True(
            FavoriteTopChoices(Profile(favorites: new HashSet<Guid> { favorite.MealId }))
            > FavoriteTopChoices(Profile()));
    }

    [Fact]
    public async Task Favorite_conflicting_with_allergen_is_excluded()
    {
        var (catalog, lookups) = await LoadAsync();
        var allergen = lookups.Allergens.Single(item => item.Name == "Eggs");
        var eggMeal = catalog.First(meal => meal.AllergenIds.Contains(allergen.AllergenID));
        var profile = Profile(
            allergens: new HashSet<Guid> { allergen.AllergenID },
            favorites: new HashSet<Guid> { eggMeal.MealId });

        Assert.False(MealPlanGenerator.IsAllowed(eggMeal, profile));
        var plan = MealPlanGenerator.Generate(profile, catalog, Start, 3, seed: 3);
        Assert.True(plan.Succeeded);
        Assert.DoesNotContain(
            eggMeal.MealId,
            plan.Days!.SelectMany(day => day.Slots).SelectMany(slot => slot.OptionMealIds));
    }

    [Fact]
    public async Task Favorite_conflicting_with_dislike_is_excluded()
    {
        var (catalog, _) = await LoadAsync();
        var banana = catalog.First(meal =>
            meal.IngredientNames.Any(name => name.Contains("Banana", StringComparison.OrdinalIgnoreCase))
            || meal.Name.Contains("Banana", StringComparison.OrdinalIgnoreCase));
        var profile = Profile(dislikes: ["banana"], favorites: new HashSet<Guid> { banana.MealId });

        Assert.False(MealPlanGenerator.IsAllowed(banana, profile));
        var plan = MealPlanGenerator.Generate(profile, catalog, Start, 3, seed: 5);
        Assert.True(plan.Succeeded);
        Assert.DoesNotContain(
            banana.MealId,
            plan.Days!.SelectMany(day => day.Slots).SelectMany(slot => slot.OptionMealIds));
    }

    [Fact]
    public async Task Incompatible_favorites_do_not_block_normal_generation()
    {
        var (catalog, lookups) = await LoadAsync();
        var allergen = lookups.Allergens.Single(item => item.Name == "Milk");
        var milkMeal = catalog.First(meal => meal.AllergenIds.Contains(allergen.AllergenID));
        var profile = Profile(
            allergens: new HashSet<Guid> { allergen.AllergenID },
            favorites: new HashSet<Guid> { milkMeal.MealId });

        var plan = MealPlanGenerator.Generate(profile, catalog, Start, 7, seed: 7);
        Assert.True(plan.Succeeded);
        Assert.Equal(7, plan.Days!.Count);
    }

    private static PlannerProfile Profile(
        IReadOnlySet<Guid>? allergens = null,
        IReadOnlySet<Guid>? preferences = null,
        IReadOnlySet<Guid>? cuisines = null,
        IReadOnlyList<string>? dislikes = null,
        IReadOnlySet<Guid>? favorites = null,
        int? mealsPerDay = 3) =>
        new(
            CalorieTarget: 1850m,
            ProteinTargetG: 120m,
            WaterTargetMl: 2275,
            MealsPerDay: mealsPerDay,
            AllergenIds: allergens ?? new HashSet<Guid>(),
            DietaryPreferenceIds: preferences ?? new HashSet<Guid>(),
            CuisineIds: cuisines ?? new HashSet<Guid>(),
            Dislikes: dislikes ?? [],
            FavoriteMealIds: favorites ?? new HashSet<Guid>());

    private static PlannerMeal Meal(string name, params string[] ingredients) =>
        new(Guid.NewGuid(), name, "Dinner", 500m, 20m, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), ingredients);

    private static List<PlannerMeal> OfferedMeals(MealPlanGeneration plan, IReadOnlyList<PlannerMeal> catalog)
    {
        var byId = catalog.ToDictionary(meal => meal.MealId);
        return plan.Days!
            .SelectMany(day => day.Slots)
            .SelectMany(slot => slot.OptionMealIds)
            .Distinct()
            .Select(id => byId[id])
            .ToList();
    }

    private sealed record Lookups(List<Allergen> Allergens, List<DietaryPreference> Preferences, List<Cuisine> Cuisines);

    private static async Task<(IReadOnlyList<PlannerMeal> Catalog, Lookups Lookups)> LoadAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var catalog = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
        var lookups = new Lookups(
            await db.Allergens.ToListAsync(),
            await db.DietaryPreferences.ToListAsync(),
            await db.Cuisines.ToListAsync());
        return (catalog, lookups);
    }
}
