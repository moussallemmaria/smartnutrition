using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using SmartNutrition.Sync;
using Xunit;

namespace SmartNutrition.Tests;

public partial class SessionBatchDisposablePostgresTests
{
    private const int HomeAccounts = 28;

    [Fact]
    public async Task Everything_Home_asks_for_in_few_messages_equals_the_separate_queries_and_the_trips_are_counted()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var proxy = new TripCounter(local.Port);
        await using var database = local.User(port: proxy.Port, maxPoolSize: 1);
        await database.ReadAccountStatusAsync(Guid.NewGuid(), default);
        for (var seed = 1; seed <= HomeAccounts; seed++)
        {
            var id = Guid.NewGuid();
            await local.SeedAsync(db => AddHomeData(db, id, seed));
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(id.ToString("N")).Options;
            await using (var copy = new ApplicationDbContext(options))
            {
                await copy.Database.EnsureCreatedAsync();
                AddHomeData(copy, id, seed);
                await copy.SaveChangesAsync();
            }

            var expected = HomeRequests(new InMemoryCopy(options), id);
            var actual = HomeRequests(database, id);
            // Summary, readiness, plan, planning review: session, reads and commit.
            var most = new[] { 4, 3, 5, 5 };
            for (var index = 0; index < expected.Length; index++)
            {
                object? value = null;
                var trips = await proxy.CountAsync(async () => value = await actual[index]());
                Assert.Equal((seed, index, WithoutIds(await expected[index]())), (seed, index, WithoutIds(value)));
                // An older plan without water rows, an ended plan and an open questionnaire need a few more.
                if (seed % 14 is not (5 or 6 or 7 or 8)) Assert.InRange(trips, 1, most[index]);
            }
        }
    }

    private static Func<Task<object?>>[] HomeRequests(IUserDatabase source, Guid user)
    {
        var clock = new AnalyticsClock();
        var access = PassthroughPlanAccessLoader.Instance;
        var assessments = new NutritionAssessmentService(source, clock, new NutritionCalculator());
        var plans = new MealPlanService(source, assessments, clock, access);
        return
        [
            async () => await new SyncService(source, new ProfileService(source, clock), assessments, clock).GetAsync(user, "token@example.test", default),
            async () => await assessments.GetReadinessAsync(user, default),
            async () => await plans.GetCurrentAsync(user, default),
            async () => await new AdaptiveMealPlanService(source, assessments, plans, clock, access).GetReviewStatusAsync(user, default),
        ];
    }

    // Rows added while answering get random ids: each id becomes the number of its first appearance.
    private static string WithoutIds(object? value)
    {
        var seen = new Dictionary<string, int>();
        return Regex.Replace(AsNumbers(value), "[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}|[0-9a-f]{32}", match =>
        {
            if (!seen.TryGetValue(match.Value, out var number)) seen[match.Value] = number = seen.Count;
            return "id" + number;
        });
    }

    private static void AddHomeData(ApplicationDbContext db, Guid user, int seed)
    {
        var random = new Random(seed);
        var kind = seed % 14;
        var number = 0;
        Guid NewId()
        {
            var bytes = user.ToByteArray();
            BitConverter.GetBytes(++number).CopyTo(bytes, 0);
            return new Guid(bytes);
        }

        // 21:30 UTC on 20 December: already 21 December in Auckland.
        var zone = new[] { "Asia/Beirut", "America/New_York", "Pacific/Auckland", "UTC" }[seed / 2 % 4];
        var today = new DateOnly(2026, 12, zone == "Pacific/Auckland" ? 21 : 20);
        DateTime At(int daysAgo) => AnalyticsNow.UtcDateTime.AddDays(-daysAgo).AddMinutes(-random.Next(1, 300));
        db.Users.Add(new User { UserID = user, FullName = "Synthetic", Email = $"{user:N}@example.test", Role = kind == 13 ? "Dietitian" : "User", CreatedAt = At(60) });
        if (kind != 9)
        {
            db.UserProfiles.Add(new UserProfile
            {
                UserID = user, DateOfBirth = new DateOnly(1995, 4, 1), Gender = seed % 2 == 0 ? "Male" : "Female", HeightCm = 165m, WeightKg = 70.5m,
                ActivityLevel = "ModeratelyActive", WorkoutType = "Mixed", Goal = "LoseWeight", PreferredMealsPerDay = 3, TimeZone = zone,
                DailyBudget = 12.5m, BudgetCurrency = "USD", PlanningPreferences = seed % 3 == 0 ? null : "Quick meals",
            });
        }

        using var catalog = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase("home-catalog").Options);
        catalog.Database.EnsureCreated();
        db.UserAllergies.AddRange(catalog.Allergens.OrderBy(item => item.AllergenID).Take(seed % 3).Select(item => new UserAllergy { UserID = user, AllergenID = item.AllergenID }));
        db.UserDietaryPreferences.AddRange(catalog.DietaryPreferences.OrderBy(item => item.DietaryPreferenceID).Take(seed % 3).Select(item => new UserDietaryPreference { UserID = user, DietaryPreferenceID = item.DietaryPreferenceID }));
        db.UserCuisines.AddRange(catalog.Cuisines.OrderBy(item => item.CuisineID).Take(seed % 4).Select(item => new UserCuisine { UserID = user, CuisineID = item.CuisineID }));
        foreach (var name in new[] { "mushrooms", "okra", "tuna" }.Take(seed % 4))
        {
            db.UserFoodDislikes.Add(new UserFoodDislike { DislikeID = NewId(), UserID = user, CustomName = name });
        }

        for (var index = 0; index < (kind == 10 ? 2 : seed % 2); index++)
        {
            db.MedicalConditions.Add(new MedicalCondition { ConditionID = NewId(), UserID = user, ConditionName = $"condition {2 - index}", ReviewStatus = "Reviewed", AutomaticPlanningAllowed = kind != 10 || index == 0, RecordedAt = At(20 - index) });
        }

        if (kind == 2)
        {
            db.Subscriptions.Add(new Subscription { SubscriptionID = NewId(), UserID = user, SubscriptionPlanID = DomainRules.Plans.Premium, StartDate = today.AddDays(-10), EndDate = today.AddDays(20), Status = "Active" });
        }

        var (older, assessment) = (NewId(), NewId());
        if (kind != 11)
        {
            foreach (var (id, days, calories) in new[] { (older, 30, 1650m), (assessment, 12, 1700m) })
            {
                db.NutritionAssessments.Add(new NutritionAssessment
                {
                    AssessmentID = id, UserID = user, AssessedAt = At(days), EstimatedBMI = 25.1m, EstimatedBMR = 1400m, EstimatedTDEE = 2100m,
                    CalorieTarget = calories, ProteinTargetG = 110m, CarbTargetG = 180m, FatTargetG = 55m, WaterTargetMl = 2300, NutritionalDirection = "Deficit",
                });
            }
        }

        var meals = catalog.Meals.OrderBy(item => item.MealID).Select(item => item.MealID).ToList();
        db.UserFavoriteMeals.AddRange(meals.Where((_, index) => index % 5 == seed % 5).Select(meal => new UserFavoriteMeal { UserID = user, MealID = meal, SavedAt = At(3) }));
        Guid? firstSlot = null;
        Guid AddPlan(int first, int last, string status, Guid basis, bool water = true, bool days = true)
        {
            var plan = NewId();
            var expired = status == "Expired";
            db.MealPlans.Add(new MealPlan
            {
                PlanID = plan, UserID = user, AssessmentID = basis, StartDate = today.AddDays(first), EndDate = today.AddDays(last), Status = status, AdaptationLevel = "Basic",
                ExpiredAt = expired ? At(0) : null, ExpiredOn = expired ? today : null, ExpiredByAssessmentID = expired ? assessment : null,
            });
            for (var day = first; days && day <= last; day++)
            {
                var planDay = NewId();
                db.PlanDays.Add(new PlanDay { PlanDayID = planDay, PlanID = plan, PlanDate = today.AddDays(day), IsFlexibleDay = kind == 12 && day == 1, WaterTargetMl = day % 2 == 0 ? null : 2000 });
                foreach (var type in new[] { "Dinner", "Breakfast", "Lunch" })
                {
                    var slot = NewId();
                    firstSlot ??= slot;
                    var choices = meals.OrderBy(_ => random.Next()).Take(3).ToList();
                    db.MealSlots.Add(new MealSlot { SlotID = slot, PlanDayID = planDay, SlotType = type, SelectedMealID = random.Next(2) == 0 ? null : choices[0], Status = day < 0 ? "Completed" : "Planned" });
                    db.MealOptions.AddRange(choices.Select((meal, index) => new MealOption { SlotID = slot, MealID = meal, OptionRank = (short)(index + 1) }));
                }

                for (short order = 1; water && order <= 8; order++)
                {
                    var log = day <= 0 && random.Next(2) == 0 ? NewId() : (Guid?)null;
                    if (log is { } id) db.WaterLogs.Add(new WaterLog { WaterLogID = id, UserID = user, ConsumedAt = At(-day), AmountMl = random.Next(1, 4) * 100 });
                    db.ScheduledWaterIntakes.Add(new ScheduledWaterIntake { ScheduledWaterID = NewId(), PlanDayID = planDay, SortOrder = order, WaterLogID = log, Status = log is null ? "Planned" : "Completed", CompletedAt = log is null ? null : At(-day) });
                }
            }

            return plan;
        }

        switch (kind)
        {
            case 3 or 9 or 11 or 13:
                break;
            case 4: // Expired today, the new plan starts tomorrow.
                AddPlan(-3, 3, "Expired", older);
                AddPlan(1, 7, "Active", assessment);
                break;
            case 5: // Made before water rows existed.
                AddPlan(-2, 4, "Active", assessment, water: false);
                break;
            case 6: // Ended; the review is due.
                AddPlan(-9, -1, "Active", assessment);
                break;
            case 7 or 8:
                var ended = AddPlan(-9, -2, "Completed", assessment);
                db.PlanQuestionnaires.Add(new PlanQuestionnaire { QuestionnaireID = NewId(), UserID = user, PreviousPlanID = ended, Status = kind == 7 ? "Pending" : "Completed", CreatedAt = At(1), CompletedAt = kind == 7 ? null : At(0) });
                break;
            case 1: // Expired with nothing in its place, and an active plan without days.
                AddPlan(-3, 3, "Expired", older);
                AddPlan(0, 6, "Active", older, days: false);
                break;
            default:
                AddPlan(-12, -4, "Completed", older);
                AddPlan(-3, 3, "Expired", older);
                AddPlan(-1, 5, "Active", assessment);
                break;
        }

        for (var index = 0; index < seed % 3 && firstSlot is not null; index++)
        {
            db.MealChanges.Add(new MealChange { ChangeID = NewId(), SlotID = firstSlot.Value, UserID = user, ChangedAt = At(index), PreviousMealID = meals[index], NewMealID = meals[index + 1] });
        }

        for (var index = 0; index < seed % 5; index++)
        {
            db.FoodLogs.Add(new FoodLog { FoodLogID = NewId(), UserID = user, ConsumedAt = At(index), QuantityGrams = 150m, Source = "Manual", ConfirmedByUser = true });
            db.ActivityLogs.Add(new ActivityLog { ActivityID = NewId(), UserID = user, ActivityDate = today.AddDays(-index), ActivityType = "Cardio", Source = "Manual", DurationMinutes = 30 });
            db.ProgressRecords.Add(new ProgressRecord { ProgressID = NewId(), UserID = user, RecordedOn = today.AddDays(-index * 3), WeightKg = 70m + index });
        }

        if (kind == 12)
        {
            db.AccountDeletionRequests.Add(new AccountDeletionRequest { DeletionRequestID = NewId(), UserID = user, RequestedAt = At(2), Status = "Pending", ScheduledDeletionAt = AnalyticsNow.UtcDateTime.AddDays(28) });
        }
    }
}
