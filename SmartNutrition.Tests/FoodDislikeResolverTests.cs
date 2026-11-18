using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// BR-003: structured dislikes and explicit note lists drive meal exclusions.
public class FoodDislikeResolverTests
{
    private static readonly string[] Catalog =
    [
        "Tomato",
        "Cucumber",
        "Black olives",
        "Olive oil",
        "Carrot",
        "Zucchini",
        "Spinach",
        "Lettuce",
        "Banana"
    ];

    [Fact]
    public void Notes_list_of_disliked_foods_is_extracted()
    {
        var extracted = FoodDislikeResolver.ExtractFromNotes(
            "I dislike tomatoes, cucumbers, olives and pickles.");
        Assert.Contains(extracted, item => item.Equals("tomatoes", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(extracted, item => item.Equals("cucumbers", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(extracted, item => item.Equals("olives", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(extracted, item => item.Equals("pickles", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Bullet_list_under_dislike_heading_is_extracted()
    {
        var extracted = FoodDislikeResolver.ExtractFromNotes(
            """
            Dislikes:
            - Tomatoes
            - Cucumbers
            - Olives
            - Pickles
            """);
        Assert.Contains(extracted, item => item.Equals("Tomatoes", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(extracted, item => item.Equals("Cucumbers", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(extracted, item => item.Equals("Olives", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(extracted, item => item.Equals("Pickles", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Unrelated_planning_notes_do_not_invent_dislikes()
    {
        var extracted = FoodDislikeResolver.ExtractFromNotes(
            "I prefer quick dinners and more protein. I like Mediterranean food.");
        Assert.Empty(extracted);
    }

    [Fact]
    public void Resolve_maps_note_dislikes_onto_catalog_foods()
    {
        var resolved = FoodDislikeResolver.Resolve(
            structuredDislikes: [],
            planningPreferences: "I dislike tomatoes, cucumbers, olives and pickles.",
            catalogFoodNames: Catalog);

        Assert.Contains(resolved, item => item.Equals("Tomato", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resolved, item => item.Equals("Cucumber", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resolved, item => item.Equals("Black olives", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(resolved, item => item.Equals("Olive oil", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resolved, item => item.Equals("pickles", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(resolved, item => item.Equals("Carrot", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(resolved, item => item.Equals("Zucchini", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(resolved, item => item.Equals("Spinach", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Structured_dislikes_still_expand_to_catalog_names()
    {
        var resolved = FoodDislikeResolver.Resolve(
            structuredDislikes: ["Tomatoes", "Olives"],
            planningPreferences: null,
            catalogFoodNames: Catalog);

        Assert.Contains(resolved, item => item.Equals("Tomato", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resolved, item => item.Equals("Black olives", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("tomatoes", "Tomato", true)]
    [InlineData("tomato", "Tomato", true)]
    [InlineData("cucumbers", "Cucumber", true)]
    [InlineData("olives", "Black olives", true)]
    [InlineData("olives", "Olive oil", false)]
    [InlineData("olive oil", "Olive oil", true)]
    [InlineData("pickles", "Pickled cucumber", true)]
    [InlineData("egg", "Eggplant", false)]
    [InlineData("tomato", "Carrot", false)]
    public void Term_matches_food_aliases_without_overreaching(string dislike, string food, bool expected)
    {
        Assert.Equal(expected, FoodDislikeResolver.TermMatchesFood(dislike, food));
    }
}
