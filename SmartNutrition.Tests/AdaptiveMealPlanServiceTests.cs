using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-025 with FR-052–FR-055 next-plan cycle against an in-memory database.
public class AdaptiveMealPlanServiceTests
{
    private static readonly DateTimeOffset MidPlan = DateTimeOffset.Parse("2026-11-14T22:30:00Z");
    private static readonly DateTimeOffset AfterPlan = DateTimeOffset.Parse("2026-11-22T10:00:00Z");
    private static readonly DateOnly BeirutMid = new(2026, 11, 15);

    [Fact]
    public async Task Free_user_gets_basic_adaptive_next_plan_after_questionnaire()
    {
        var database = await TestDb.CreateAsync();
        var mealPlans = database.CreateMealPlanService(MidPlan);
        Assert.Equal(MealPlanOutcome.Success, (await mealPlans.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        var adaptive = database.CreateAdaptiveService(AfterPlan);
        var status = await adaptive.GetReviewStatusAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, status.Outcome);
        Assert.True(status.Value!.ReviewRequired);
        Assert.True(status.Value.MainAppLocked);
        Assert.Equal("Basic", status.Value.Access.AdaptationLevel);
        Assert.False(status.Value.Access.IsAdvanced);

        await AnswerCoreAsync(adaptive, database.UserId, days: "3");
        Assert.Equal(
            MealPlanOutcome.Success,
            (await adaptive.CompleteQuestionnaireAsync(database.UserId, CancellationToken.None)).Outcome);

        var generated = await adaptive.GenerateNextAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, generated.Outcome);
        Assert.Equal("Basic", generated.Value!.AdaptationLevel);
        Assert.Contains(generated.Value.AdaptationReasons, reason => reason.Contains("basic", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Active", generated.Value.Plan.Status);
        Assert.Equal("Basic", generated.Value.Plan.AdaptationLevel);

        await using var db = database.CreateContext();
        Assert.Equal(2, await db.MealPlans.CountAsync());
        Assert.Equal(1, await db.MealPlans.CountAsync(plan => plan.Status == "Completed"));
        Assert.Equal(1, await db.MealPlans.CountAsync(plan => plan.Status == "Active" && plan.AdaptationLevel == "Basic"));
    }

    [Fact]
    public async Task Premium_user_gets_advanced_adaptive_level_and_dynamic_questions_when_data_exists()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var mealPlans = database.CreateMealPlanService(MidPlan);
        var plan = (await mealPlans.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;

        await using (var db = database.CreateContext())
        {
            var slot = await db.MealSlots.FirstAsync();
            slot.SelectedMealID = (await db.MealOptions.Where(option => option.SlotID == slot.SlotID).OrderBy(option => option.OptionRank).Select(option => option.MealID).FirstAsync());
            slot.Status = "Completed";
            db.ActivityLogs.Add(new ActivityLog
            {
                ActivityID = Guid.NewGuid(),
                UserID = database.UserId,
                ActivityDate = BeirutMid,
                ActivityType = "Walk",
                Steps = 4000,
                Source = "Manual"
            });
            db.ProgressRecords.Add(new ProgressRecord
            {
                ProgressID = Guid.NewGuid(),
                UserID = database.UserId,
                RecordedOn = BeirutMid,
                WeightKg = 64.5m
            });
            await db.SaveChangesAsync();
        }

        var adaptive = database.CreateAdaptiveService(AfterPlan);
        var questionnaire = await adaptive.GetQuestionnaireAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, questionnaire.Outcome);
        Assert.True(questionnaire.Value!.Access.IsAdvanced);
        Assert.Contains(questionnaire.Value.Questions, item => item.QuestionCode == AdaptiveMealPlanQuestions.PreferVariety);
        Assert.Contains(questionnaire.Value.Questions, item => item.QuestionCode == AdaptiveMealPlanQuestions.BusySchedule);
        Assert.Contains(questionnaire.Value.Questions, item => item.QuestionCode == AdaptiveMealPlanQuestions.GoalCheckIn);

        await AnswerAllRequiredAsync(adaptive, database.UserId, questionnaire.Value);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await adaptive.CompleteQuestionnaireAsync(database.UserId, CancellationToken.None)).Outcome);

        var generated = await adaptive.GenerateNextAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, generated.Outcome);
        Assert.Equal("Advanced", generated.Value!.AdaptationLevel);
        Assert.Contains(generated.Value.AdaptationReasons, reason => reason.Contains("advanced", StringComparison.OrdinalIgnoreCase));
        await using var verify = database.CreateContext();
        Assert.Equal(plan.PlanId, await verify.MealPlans.Where(item => item.Status == "Completed").Select(item => item.PlanID).SingleAsync());
    }

    [Fact]
    public async Task Free_questionnaire_does_not_include_premium_only_dynamic_questions()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(MidPlan).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            var slot = await db.MealSlots.FirstAsync();
            slot.SelectedMealID = await db.MealOptions.Where(option => option.SlotID == slot.SlotID).Select(option => option.MealID).FirstAsync();
            await db.SaveChangesAsync();
        }

        var questionnaire = await database.CreateAdaptiveService(AfterPlan).GetQuestionnaireAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, questionnaire.Outcome);
        Assert.DoesNotContain(questionnaire.Value!.Questions, item => item.QuestionKind == "Dynamic");
    }

    [Fact]
    public async Task Expired_cancelled_and_inactive_premium_revert_to_basic()
    {
        foreach (var (status, end) in new (string Status, DateOnly? End)[]
                 {
                     ("Expired", BeirutMid.AddDays(-1)),
                     ("Cancelled", null),
                     ("Inactive", null)
                 })
        {
            var database = await TestDb.CreateAsync();
            await database.AddSubscriptionAsync("Premium");
            await database.SetSubscriptionStatusAsync(status, end);
            Assert.Equal(
                MealPlanOutcome.Success,
                (await database.CreateMealPlanService(MidPlan).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

            var review = await database.CreateAdaptiveService(AfterPlan).GetReviewStatusAsync(database.UserId, CancellationToken.None);
            Assert.Equal(MealPlanOutcome.Success, review.Outcome);
            Assert.Equal("Basic", review.Value!.Access.AdaptationLevel);
            Assert.False(review.Value.Access.IsAdvanced);
        }
    }

    [Fact]
    public async Task One_users_premium_does_not_unlock_another_user()
    {
        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var free = await TestDb.CreateAsync();

        Assert.Equal(
            MealPlanOutcome.Success,
            (await free.CreateMealPlanService(MidPlan).GenerateAsync(free.UserId, 3, CancellationToken.None)).Outcome);

        var freeReview = await free.CreateAdaptiveService(AfterPlan).GetReviewStatusAsync(free.UserId, CancellationToken.None);
        Assert.Equal("Basic", freeReview.Value!.Access.AdaptationLevel);

        var premiumReview = await premium.CreateAdaptiveService(AfterPlan).GetReviewStatusAsync(premium.UserId, CancellationToken.None);
        Assert.False(premiumReview.Value!.ReviewRequired);
        Assert.Equal("Advanced", premiumReview.Value.Access.AdaptationLevel);
    }

    [Fact]
    public async Task Cross_user_cannot_answer_another_users_questionnaire()
    {
        var owner = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await owner.CreateMealPlanService(MidPlan).GenerateAsync(owner.UserId, 3, CancellationToken.None)).Outcome);
        var ownerAdaptive = owner.CreateAdaptiveService(AfterPlan);
        var status = await ownerAdaptive.GetReviewStatusAsync(owner.UserId, CancellationToken.None);
        Assert.True(status.Value!.ReviewRequired);

        var stranger = await TestDb.CreateAsync();
        var strangerResult = await stranger.CreateAdaptiveService(AfterPlan)
            .AnswerAsync(stranger.UserId, AdaptiveMealPlanQuestions.PeriodDays, "7", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, strangerResult.Outcome);
    }

    [Fact]
    public async Task Generate_without_completed_questionnaire_is_rejected()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(MidPlan).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        var result = await database.CreateAdaptiveService(AfterPlan).GenerateNextAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
    }

    [Fact]
    public async Task Concurrent_generate_does_not_create_two_next_plans()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(MidPlan).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        var adaptive = database.CreateAdaptiveService(AfterPlan);
        await AnswerCoreAsync(adaptive, database.UserId, days: "3");
        Assert.Equal(
            MealPlanOutcome.Success,
            (await adaptive.CompleteQuestionnaireAsync(database.UserId, CancellationToken.None)).Outcome);

        var first = adaptive.GenerateNextAsync(database.UserId, CancellationToken.None);
        var second = adaptive.GenerateNextAsync(database.UserId, CancellationToken.None);
        var results = await Task.WhenAll(first, second);

        Assert.Contains(results, item => item.Outcome == MealPlanOutcome.Success);
        Assert.Contains(results, item => item.Outcome is MealPlanOutcome.Success or MealPlanOutcome.Conflict);
        await using var db = database.CreateContext();
        Assert.Equal(1, await db.MealPlans.CountAsync(plan => plan.Status == "Active"));
        Assert.Equal(1, await db.PlanQuestionnaires.CountAsync(item => item.ResultingPlanID != null));
    }

    [Fact]
    public async Task Failed_generate_from_blockers_leaves_no_partial_next_plan()
    {
        var database = await TestDb.CreateAsync(withAssessment: true);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(MidPlan).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            db.MedicalConditions.Add(new MedicalCondition
            {
                ConditionID = Guid.NewGuid(),
                UserID = database.UserId,
                ConditionName = "Diabetes",
                ReviewStatus = "Pending",
                AutomaticPlanningAllowed = false,
                RecordedAt = AfterPlan.UtcDateTime
            });
            await db.SaveChangesAsync();
        }

        var adaptive = database.CreateAdaptiveService(AfterPlan);
        await AnswerCoreAsync(adaptive, database.UserId, days: "3");
        Assert.Equal(
            MealPlanOutcome.Success,
            (await adaptive.CompleteQuestionnaireAsync(database.UserId, CancellationToken.None)).Outcome);

        var generated = await adaptive.GenerateNextAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Blocked, generated.Outcome);
        await using var verify = database.CreateContext();
        Assert.Equal(1, await verify.MealPlans.CountAsync());
        Assert.Null(await verify.PlanQuestionnaires.Select(item => item.ResultingPlanID).SingleAsync());
    }

    [Fact]
    public async Task Profile_remains_reachable_conceptually_while_main_app_is_locked()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(MidPlan).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        var status = await database.CreateAdaptiveService(AfterPlan).GetReviewStatusAsync(database.UserId, CancellationToken.None);
        Assert.True(status.Value!.MainAppLocked);
        Assert.True(status.Value.ReviewRequired);
        // FR-054: API still returns review status so profile can route the user to the questionnaire.
        Assert.NotNull(status.Value.QuestionnaireId);
    }

    // FR-010. The adaptive next Home plan ranks by the same saved FR-002 budget and real prices as the first plan.
    // Price rows are in-memory test fixtures.
    [Fact]
    public async Task Adaptive_next_home_plan_ranks_with_the_saved_budget()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(MidPlan).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        HashSet<Guid> expensiveDinners;
        await using (var db = database.CreateContext())
        {
            var catalog = await MealPlanService.LoadOfferableCatalogAsync(db, CancellationToken.None);
            var dinners = catalog.Where(meal => meal.MealType == "Dinner").Select(meal => meal.MealId).ToHashSet();
            var ingredients = await db.MealIngredients.AsNoTracking().ToListAsync();
            var expensiveFood = ingredients.Where(row => dinners.Contains(row.MealID))
                .GroupBy(row => row.FoodID)
                .Select(group => (Food: group.Key, Meals: group.Select(row => row.MealID).ToHashSet()))
                .Where(item => dinners.Count - item.Meals.Count >= 12)
                .OrderByDescending(item => item.Meals.Count)
                .ThenBy(item => item.Food)
                .First().Food;
            expensiveDinners = ingredients.Where(row => row.FoodID == expensiveFood && dinners.Contains(row.MealID)).Select(row => row.MealID).ToHashSet();
            foreach (var foodId in ingredients.Select(row => row.FoodID).Distinct())
            {
                db.FoodPrices.Add(new FoodPrice
                {
                    FoodPriceID = Guid.NewGuid(),
                    FoodID = foodId,
                    PricePer100g = foodId == expensiveFood ? 200m : 0.05m,
                    Currency = "USD",
                    Source = DomainRules.PriceSources.Recorded,
                    EffectiveOn = BeirutMid
                });
            }

            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.DailyBudget = 10m;
            profile.BudgetCurrency = "USD";
            await db.SaveChangesAsync();
        }

        var adaptive = database.CreateAdaptiveService(AfterPlan);
        await AnswerCoreAsync(adaptive, database.UserId, days: "3");
        Assert.Equal(MealPlanOutcome.Success, (await adaptive.CompleteQuestionnaireAsync(database.UserId, CancellationToken.None)).Outcome);
        var generated = await adaptive.GenerateNextAsync(database.UserId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, generated.Outcome);
        var dinnerOptions = generated.Value!.Plan.Days.SelectMany(day => day.Slots).Where(slot => slot.SlotType == "Dinner").ToList();
        Assert.NotEmpty(dinnerOptions);
        Assert.All(dinnerOptions, slot => Assert.Equal(3, slot.Options.Count));
        Assert.DoesNotContain(dinnerOptions.SelectMany(slot => slot.Options), option => expensiveDinners.Contains(option.MealId));
    }

    private static async Task AnswerCoreAsync(AdaptiveMealPlanService adaptive, Guid userId, string days)
    {
        Assert.Equal(
            MealPlanOutcome.Success,
            (await adaptive.AnswerAsync(userId, AdaptiveMealPlanQuestions.PeriodDays, days, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await adaptive.AnswerAsync(userId, AdaptiveMealPlanQuestions.KeepMealPattern, "yes", CancellationToken.None)).Outcome);
    }

    private static async Task AnswerAllRequiredAsync(
        AdaptiveMealPlanService adaptive,
        Guid userId,
        Models.Planning.PlanningQuestionnaireResponse questionnaire)
    {
        foreach (var question in questionnaire.Questions.Where(item => item.Required))
        {
            var answer = question.QuestionCode switch
            {
                AdaptiveMealPlanQuestions.PeriodDays => "7",
                AdaptiveMealPlanQuestions.KeepMealPattern => "yes",
                AdaptiveMealPlanQuestions.PreferVariety => "yes",
                AdaptiveMealPlanQuestions.BusySchedule => "no",
                AdaptiveMealPlanQuestions.GoalCheckIn => "yes",
                _ => question.Choices?.FirstOrDefault() ?? "ok"
            };
            Assert.Equal(
                MealPlanOutcome.Success,
                (await adaptive.AnswerAsync(userId, question.QuestionCode, answer, CancellationToken.None)).Outcome);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestDb : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDb> CreateAsync(bool withAssessment = true)
        {
            var database = new TestDb();
            await using (var db = database.CreateContext())
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.Add(new User
                {
                    UserID = database.UserId,
                    FullName = "Adaptive Tester",
                    Email = $"{database.UserId:N}@example.test",
                    Role = "User",
                    CreatedAt = MidPlan.UtcDateTime
                });
                db.UserProfiles.Add(new UserProfile
                {
                    UserID = database.UserId,
                    DateOfBirth = new DateOnly(1996, 5, 1),
                    Gender = "Female",
                    HeightCm = 165m,
                    WeightKg = 65m,
                    ActivityLevel = "ModeratelyActive",
                    WorkoutType = "Mixed",
                    Goal = "LoseWeight",
                    PreferredMealsPerDay = 3,
                    TimeZone = "Asia/Beirut"
                });
                await db.SaveChangesAsync();
            }

            if (withAssessment)
            {
                var assessments = new NutritionAssessmentService(database, new FixedTimeProvider(MidPlan), new NutritionCalculator());
                Assert.Equal(
                    NutritionAssessmentOutcome.Success,
                    (await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None)).Outcome);
            }

            return database;
        }

        public MealPlanService CreateMealPlanService(DateTimeOffset now)
        {
            var clock = new FixedTimeProvider(now);
            return new MealPlanService(this, new NutritionAssessmentService(this, clock, new NutritionCalculator()), clock, PassthroughPlanAccessLoader.Instance);
        }

        public AdaptiveMealPlanService CreateAdaptiveService(DateTimeOffset now)
        {
            var clock = new FixedTimeProvider(now);
            var assessments = new NutritionAssessmentService(this, clock, new NutritionCalculator());
            var meals = new MealPlanService(this, assessments, clock, PassthroughPlanAccessLoader.Instance);
            return new AdaptiveMealPlanService(this, assessments, meals, clock, PassthroughPlanAccessLoader.Instance);
        }

        public async Task AddSubscriptionAsync(string planCode)
        {
            await using var db = CreateContext();
            var plan = await db.SubscriptionPlans.SingleAsync(item => item.Code == planCode);
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = UserId,
                SubscriptionPlanID = plan.SubscriptionPlanID,
                StartDate = BeirutMid.AddDays(-10),
                EndDate = BeirutMid.AddDays(30),
                Status = "Active"
            });
            await db.SaveChangesAsync();
        }

        public async Task SetSubscriptionStatusAsync(string status, DateOnly? endDate = null)
        {
            await using var db = CreateContext();
            var subscription = await db.Subscriptions.SingleAsync(item => item.UserID == UserId);
            subscription.Status = status;
            if (endDate is not null)
            {
                subscription.EndDate = endDate.Value;
            }

            await db.SaveChangesAsync();
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }
}
