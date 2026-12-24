using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// NFR-006. What the service does after another API instance wins the insert of a slot's Plan food log.
// The database refusal (UX_FoodLogs_PlanMealSlot, 23505) is simulated: this proves the recovery code only,
// not the index or PostgreSQL's locking.
public partial class MealPlanServiceTests
{
    [Fact]
    public async Task Nfr006_a_meal_choice_that_loses_the_insert_race_keeps_one_log_matching_the_slot()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var plan = (await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var (loserMeal, winnerMeal) = (slot.Options[0].MealId, slot.Options[1].MealId);

        var racing = new LosingDatabase(database, slot.SlotId, winnerMeal);
        var result = await racing.CreateService().SelectAsync(database.UserId, slot.SlotId, loserMeal, CancellationToken.None);

        Assert.True(racing.WinnerCommitted);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        await AssertOneMatchingLogAsync(database, slot.SlotId, loserMeal, "Planned", racing.WinnerLogId);
    }

    [Fact]
    public async Task Nfr006_a_completion_that_loses_the_insert_race_keeps_one_log_and_is_completed()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var plan = (await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var mealId = slot.Options[0].MealId;
        await using (var db = database.CreateContext())
        {
            // A choice without its log, so that completing has to insert one.
            (await db.MealSlots.SingleAsync(item => item.SlotID == slot.SlotId)).SelectedMealID = mealId;
            await db.SaveChangesAsync();
        }

        var racing = new LosingDatabase(database, slot.SlotId, mealId);
        var result = await racing.CreateService().SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None);

        Assert.True(racing.WinnerCommitted);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        await AssertOneMatchingLogAsync(database, slot.SlotId, mealId, "Completed", racing.WinnerLogId);
    }

    private static async Task AssertOneMatchingLogAsync(
        TestDatabase database, Guid slotId, Guid mealId, string status, Guid logId)
    {
        await using var db = database.CreateContext();
        var log = await db.FoodLogs.SingleAsync(item => item.MealSlotID == slotId && item.Source == "Plan");
        var slot = await db.MealSlots.SingleAsync(item => item.SlotID == slotId);
        var meal = await db.Meals.SingleAsync(item => item.MealID == mealId);
        Assert.Equal(logId, log.FoodLogID);
        Assert.Equal(mealId, log.MealID);
        Assert.Equal(meal.Calories, log.EstimatedCalories);
        Assert.Equal(mealId, slot.SelectedMealID);
        Assert.Equal(status, slot.Status);
    }

    /// <summary>Just before the first Plan log insert, another instance commits its own; the insert is then refused.</summary>
    private sealed class LosingDatabase(TestDatabase inner, Guid slotId, Guid winnerMeal) : SaveChangesInterceptor, IUserDatabase
    {
        public Guid WinnerLogId { get; } = Guid.NewGuid();
        public bool WinnerCommitted { get; private set; }
        public bool IsConfigured => true;

        public MealPlanService CreateService()
        {
            var clock = new FixedTimeProvider(ClockNow);
            return new MealPlanService(this, new NutritionAssessmentService(this, clock, new NutritionCalculator()), clock, PassthroughPlanAccessLoader.Instance);
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            using var template = inner.CreateContext();
            var options = (DbContextOptions<ApplicationDbContext>)template.GetService<IDbContextOptions>();
            return Task.FromResult(UserDatabaseScope.ForTests(new ApplicationDbContext(
                new DbContextOptionsBuilder<ApplicationDbContext>(options).AddInterceptors(this).Options)));
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (WinnerCommitted
                || !eventData.Context!.ChangeTracker.Entries<FoodLog>().Any(item => item.State == EntityState.Added))
            {
                return result;
            }

            WinnerCommitted = true;
            await using var db = inner.CreateContext();
            db.FoodLogs.Add(new FoodLog
            {
                FoodLogID = WinnerLogId,
                UserID = inner.UserId,
                MealSlotID = slotId,
                MealID = winnerMeal,
                QuantityGrams = 1m,
                Source = "Plan",
                ConfirmedByUser = true,
                ConsumedAt = ClockNow.UtcDateTime
            });
            (await db.MealSlots.SingleAsync(item => item.SlotID == slotId, cancellationToken)).SelectedMealID = winnerMeal;
            await db.SaveChangesAsync(cancellationToken);
            throw new DbUpdateException("refused", new PostgresException(
                "duplicate key value violates unique constraint \"UX_FoodLogs_PlanMealSlot\"", "ERROR", "ERROR", "23505"));
        }
    }
}
