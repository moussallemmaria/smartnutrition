using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

public class WaterTargetScheduleSyncTests
{
    [Fact]
    public async Task Reconcile_adds_planned_glasses_when_target_rises()
    {
        await using var db = CreateDb();
        var dayId = Guid.NewGuid();
        db.PlanDays.Add(new PlanDay
        {
            PlanDayID = dayId,
            PlanID = Guid.NewGuid(),
            PlanDate = new DateOnly(2026, 11, 15),
            WaterTargetMl = 1000
        });
        MealPlanService.SeedWaterOccasions(db, dayId, 1000); // 4 glasses
        await db.SaveChangesAsync();

        await WaterTargetScheduleSync.ReconcileDayOccasionsAsync(db, dayId, 2000, CancellationToken.None);
        await db.SaveChangesAsync();

        var intakes = await db.ScheduledWaterIntakes
            .Where(item => item.PlanDayID == dayId)
            .OrderBy(item => item.SortOrder)
            .ToListAsync();
        Assert.Equal(8, intakes.Count);
        Assert.Equal(Enumerable.Range(1, 8).Select(i => (short)i), intakes.Select(item => item.SortOrder));
        Assert.All(intakes, item => Assert.Equal("Planned", item.Status));
    }

    [Fact]
    public async Task Reconcile_removes_only_planned_glasses_and_keeps_completed_logs()
    {
        await using var db = CreateDb();
        var dayId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var logId = Guid.NewGuid();
        db.PlanDays.Add(new PlanDay
        {
            PlanDayID = dayId,
            PlanID = Guid.NewGuid(),
            PlanDate = new DateOnly(2026, 11, 15),
            WaterTargetMl = 2000
        });
        MealPlanService.SeedWaterOccasions(db, dayId, 2000); // 8 glasses
        await db.SaveChangesAsync();

        var first = await db.ScheduledWaterIntakes
            .Where(item => item.PlanDayID == dayId)
            .OrderBy(item => item.SortOrder)
            .FirstAsync();
        db.WaterLogs.Add(new WaterLog
        {
            WaterLogID = logId,
            UserID = userId,
            AmountMl = 250,
            ConsumedAt = DateTime.UtcNow
        });
        first.Status = "Completed";
        first.CompletedAt = DateTime.UtcNow;
        first.WaterLogID = logId;
        await db.SaveChangesAsync();

        await WaterTargetScheduleSync.ReconcileDayOccasionsAsync(db, dayId, 500, CancellationToken.None); // 2 glasses desired
        await db.SaveChangesAsync();

        var intakes = await db.ScheduledWaterIntakes
            .Where(item => item.PlanDayID == dayId)
            .OrderBy(item => item.SortOrder)
            .ToListAsync();
        // Desired 2, but 1 completed kept → keepCount = max(2,1) = 2 → 1 completed + 1 planned
        Assert.Equal(2, intakes.Count);
        Assert.Equal("Completed", intakes[0].Status);
        Assert.Equal(logId, intakes[0].WaterLogID);
        Assert.Equal("Planned", intakes[1].Status);
        Assert.Equal(1, await db.WaterLogs.CountAsync(item => item.WaterLogID == logId));
    }

    [Fact]
    public async Task Apply_updates_only_today_and_future_days()
    {
        await using var db = CreateDb();
        var userId = Guid.NewGuid();
        var planId = Guid.NewGuid();
        var today = new DateOnly(2026, 11, 15);
        db.Users.Add(new User
        {
            UserID = userId,
            FullName = "Water",
            Email = $"{userId:N}@example.test",
            Role = "User",
            CreatedAt = DateTime.UtcNow
        });
        db.MealPlans.Add(new MealPlan
        {
            PlanID = planId,
            UserID = userId,
            AssessmentID = Guid.NewGuid(),
            StartDate = today.AddDays(-2),
            EndDate = today.AddDays(2),
            Status = "Active"
        });
        var pastId = Guid.NewGuid();
        var todayId = Guid.NewGuid();
        var futureId = Guid.NewGuid();
        db.PlanDays.AddRange(
            new PlanDay { PlanDayID = pastId, PlanID = planId, PlanDate = today.AddDays(-1), WaterTargetMl = 2000 },
            new PlanDay { PlanDayID = todayId, PlanID = planId, PlanDate = today, WaterTargetMl = 2000 },
            new PlanDay { PlanDayID = futureId, PlanID = planId, PlanDate = today.AddDays(1), WaterTargetMl = 2000 });
        MealPlanService.SeedWaterOccasions(db, todayId, 2000);
        MealPlanService.SeedWaterOccasions(db, futureId, 2000);
        await db.SaveChangesAsync();

        await WaterTargetScheduleSync.ApplyToActiveScheduleAsync(db, userId, 2500, today, CancellationToken.None);
        await db.SaveChangesAsync();

        Assert.Equal(2000, (await db.PlanDays.SingleAsync(item => item.PlanDayID == pastId)).WaterTargetMl);
        Assert.Equal(2500, (await db.PlanDays.SingleAsync(item => item.PlanDayID == todayId)).WaterTargetMl);
        Assert.Equal(2500, (await db.PlanDays.SingleAsync(item => item.PlanDayID == futureId)).WaterTargetMl);
        Assert.Equal(10, await db.ScheduledWaterIntakes.CountAsync(item => item.PlanDayID == todayId));
    }

    private static ApplicationDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        return new ApplicationDbContext(options);
    }
}
