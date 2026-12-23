using Microsoft.EntityFrameworkCore;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-012 / FR-011. The daily schedule follows the saved meals-per-day setting: three meals a day
// (the default) has no snack; four or more adds Snack slots, each returned with options.
public partial class MealPlanServiceTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData((short)3, 0)]
    [InlineData((short)4, 1)]
    [InlineData((short)6, 3)]
    public async Task Generated_plan_schedule_follows_meals_per_day_including_snacks(short? mealsPerDay, int snacksPerDay)
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.PreferredMealsPerDay = mealsPerDay;
            await db.SaveChangesAsync();
        }

        var result = await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        foreach (var day in result.Value!.Days)
        {
            var types = day.Slots.Select(slot => slot.SlotType).ToList();
            Assert.Equal(snacksPerDay, types.Count(type => type == "Snack"));
            Assert.Contains("Drink", types);
            Assert.True(day.WaterTargetMl > 0);
            Assert.All(day.Slots.Where(slot => slot.SlotType == "Snack"), slot => Assert.Equal(3, slot.Options.Count));
        }
    }
}
