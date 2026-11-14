using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using Xunit;

namespace SmartNutrition.Tests;

public class NutritionAssessmentServiceTests
{
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-11-13T16:00:00Z");

    [Fact]
    public async Task Incomplete_profile_lists_missing_fields_and_does_not_persist()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: false);
        var service = CreateService(database);

        var readiness = await service.GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.Success, readiness.Outcome);
        Assert.False(readiness.Value!.IsReady);
        Assert.Contains(readiness.Value.MissingFields, field => field.Field == "profile");

        var calculate = await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.IncompleteProfile, calculate.Outcome);
        Assert.Empty(await database.ListAssessmentsAsync(database.UserId));
    }

    [Fact]
    public async Task Calculate_persists_latest_and_list_are_user_scoped()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var other = await FakeNutritionDatabase.CreateWithUserAsync(
            includeProfile: true,
            sharedName: database.DatabaseName,
            userId: Guid.NewGuid());
        var service = CreateService(database);

        var created = await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.Success, created.Outcome);
        Assert.NotNull(created.Value);
        Assert.True(created.Value!.EstimatedBmi > 0);
        Assert.Contains("estimate", created.Value.Disclaimer, StringComparison.OrdinalIgnoreCase);
        Assert.False(created.Value.RequiresDietitianConsultationBeforeMealPlanning);

        var latest = await service.GetLatestAsync(database.UserId, CancellationToken.None);
        Assert.Equal(created.Value.AssessmentId, latest.Value!.AssessmentId);

        var otherLatest = await service.GetLatestAsync(other.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.NotFound, otherLatest.Outcome);

        var cross = await service.GetByIdAsync(other.UserId, created.Value.AssessmentId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.NotFound, cross.Outcome);

        var list = await service.ListAsync(database.UserId, CancellationToken.None);
        Assert.Single(list.Value!.Items);
        Assert.Equal(created.Value.AssessmentId, list.Value.Items[0].AssessmentId);
    }

    [Fact]
    public async Task Recalculation_appends_a_new_assessment_row()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var clock = new FixedTimeProvider(ClockNow);
        var service = new NutritionAssessmentService(database, clock, new NutritionCalculator());

        var first = await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(2));
        var second = await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        Assert.NotEqual(first.Value!.AssessmentId, second.Value!.AssessmentId);
        var list = await service.ListAsync(database.UserId, CancellationToken.None);
        Assert.Equal(2, list.Value!.Items.Count);
        Assert.Equal(second.Value.AssessmentId, list.Value.Items[0].AssessmentId);
    }

    [Fact]
    public async Task Medical_conditions_set_dietitian_consultation_flag()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true, withMedicalCondition: true);
        var service = CreateService(database);

        var created = await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        Assert.True(created.Value!.RequiresDietitianConsultationBeforeMealPlanning);
        Assert.Contains("Diabetes", created.Value.MedicalConditionNames);
        Assert.Contains("Peanuts", created.Value.AllergyNames);
    }

    [Fact]
    public async Task Non_user_role_is_forbidden()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true, role: "Admin");
        var service = CreateService(database);
        var result = await service.GetLatestAsync(database.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.NotRegularUser, result.Outcome);
    }

    [Fact]
    public async Task Database_failure_on_save_surfaces_as_exception()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        database.ThrowOnSave = true;
        var service = CreateService(database);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CalculateAndPersistAsync(database.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task Controller_unauthenticated_returns_401_and_create_returns_201()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var controller = new NutritionAssessmentController(
            CreateService(database),
            NullLogger<NutritionAssessmentController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity())
                }
            }
        };

        Assert.IsType<UnauthorizedResult>(await controller.Latest(CancellationToken.None));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(database.UserId)
        };
        var created = await controller.Calculate(CancellationToken.None);
        var objectResult = Assert.IsType<ObjectResult>(created);
        Assert.Equal(StatusCodes.Status201Created, objectResult.StatusCode);
    }

    [Fact]
    public async Task Controller_incomplete_profile_returns_422_with_missing_fields()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: false);
        var controller = new NutritionAssessmentController(
            CreateService(database),
            NullLogger<NutritionAssessmentController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = AuthenticatedContext(database.UserId)
            }
        };

        var result = await controller.Calculate(CancellationToken.None);
        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, objectResult.StatusCode);
    }

    [Fact]
    public void Controller_is_authorized_and_account_scoped()
    {
        var controller = typeof(NutritionAssessmentController);
        Assert.Contains(
            controller.GetCustomAttributes(inherit: true),
            attribute => attribute is Microsoft.AspNetCore.Authorization.AuthorizeAttribute);
        Assert.Contains(
            controller.GetCustomAttributes(inherit: true),
            attribute => attribute is RouteAttribute route
                && route.Template == "api/account/nutrition-assessments");
    }

    // FR-009 review.

    [Fact]
    public async Task Fresh_assessment_is_current_and_allows_plan_generation()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var service = CreateService(database);

        var created = await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        Assert.False(created.Value!.IsOutdated);
        Assert.Empty(created.Value.Changes);

        var readiness = await service.GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.False(readiness.Value!.LatestAssessment!.IsOutdated);
        Assert.True(readiness.Value.CanGeneratePlan);
        Assert.Empty(readiness.Value.PlanBlockers);
    }

    [Fact]
    public async Task Weight_change_marks_assessment_outdated_with_before_and_after_values()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var service = CreateService(database);
        var created = await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        await database.UpdateProfileAsync(profile => profile.WeightKg = 80m);

        var latest = await service.GetLatestAsync(database.UserId, CancellationToken.None);
        Assert.True(latest.Value!.IsOutdated);
        var calories = Assert.Single(latest.Value.Changes, change => change.Metric == "calorieTarget");
        Assert.Equal(created.Value!.CalorieTarget, calories.Previous);
        Assert.True(calories.Current > calories.Previous);
        Assert.Contains(latest.Value.Changes, change => change.Metric == "estimatedBmr");
        Assert.Contains(latest.Value.Changes, change => change.Metric == "waterTargetMl");
        // The stored row keeps the values it was calculated with.
        Assert.Equal(created.Value.CalorieTarget, latest.Value.CalorieTarget);

        var readiness = await service.GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.False(readiness.Value!.CanGeneratePlan);
        Assert.Contains(
            readiness.Value.PlanBlockers,
            blocker => blocker.Code == NutritionAssessmentReview.BlockerCodes.AssessmentOutdated);
    }

    [Fact]
    public async Task Goal_change_marks_assessment_outdated()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var service = CreateService(database);
        await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        await database.UpdateProfileAsync(profile => profile.Goal = "GainWeight");

        var latest = await service.GetLatestAsync(database.UserId, CancellationToken.None);
        Assert.True(latest.Value!.IsOutdated);
        Assert.Contains(latest.Value.Changes, change => change.Metric == "calorieTarget");
    }

    [Fact]
    public async Task Workout_type_change_only_changes_nutritional_direction()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var service = CreateService(database);
        await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        // The fixture uses "Mixed"; workout type only changes the direction text.
        await database.UpdateProfileAsync(profile => profile.WorkoutType = "Strength");

        var latest = await service.GetLatestAsync(database.UserId, CancellationToken.None);
        Assert.True(latest.Value!.IsOutdated);
        var change = Assert.Single(latest.Value.Changes);
        Assert.Equal("nutritionalDirection", change.Metric);
        Assert.Null(change.Previous);
        Assert.Null(change.Current);
    }

    [Fact]
    public async Task Birthday_after_assessment_changes_bmr()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var clock = new FixedTimeProvider(ClockNow);
        var service = new NutritionAssessmentService(database, clock, new NutritionCalculator());
        await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        // Profile birthday is 1 May; the clock starts on 13 Nov 2026.
        clock.Advance(TimeSpan.FromDays(200));

        var latest = await service.GetLatestAsync(database.UserId, CancellationToken.None);
        Assert.True(latest.Value!.IsOutdated);
        Assert.Contains(latest.Value.Changes, change => change.Metric == "estimatedBmr");
    }

    [Fact]
    public async Task Dietitian_hold_blocks_plan_generation_even_when_assessment_is_current()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true, withMedicalCondition: true);
        var service = CreateService(database);
        await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        var readiness = await service.GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.False(readiness.Value!.LatestAssessment!.IsOutdated);
        Assert.False(readiness.Value.CanGeneratePlan);
        var blocker = Assert.Single(readiness.Value.PlanBlockers);
        Assert.Equal(NutritionAssessmentReview.BlockerCodes.DietitianReviewRequired, blocker.Code);
    }

    [Fact]
    public async Task Readiness_without_assessment_reports_no_assessment_blocker()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var service = CreateService(database);

        var readiness = await service.GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.False(readiness.Value!.CanGeneratePlan);
        var blocker = Assert.Single(readiness.Value.PlanBlockers);
        Assert.Equal(NutritionAssessmentReview.BlockerCodes.NoAssessment, blocker.Code);
    }

    [Fact]
    public async Task Incomplete_profile_after_assessment_is_outdated_and_blocked()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var service = CreateService(database);
        await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        await database.UpdateProfileAsync(profile => profile.Goal = null);

        var readiness = await service.GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.True(readiness.Value!.LatestAssessment!.IsOutdated);
        Assert.Contains(
            readiness.Value.PlanBlockers,
            blocker => blocker.Code == NutritionAssessmentReview.BlockerCodes.ProfileIncomplete);
    }

    [Fact]
    public async Task Review_reads_never_insert_assessment_rows()
    {
        var database = await FakeNutritionDatabase.CreateWithUserAsync(includeProfile: true);
        var service = CreateService(database);
        await service.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        await database.UpdateProfileAsync(profile => profile.WeightKg = 80m);

        await service.GetReadinessAsync(database.UserId, CancellationToken.None);
        await service.GetLatestAsync(database.UserId, CancellationToken.None);

        Assert.Single(await database.ListAssessmentsAsync(database.UserId));
    }

    private static NutritionAssessmentService CreateService(FakeNutritionDatabase database) =>
        new(database, new FixedTimeProvider(ClockNow), new NutritionCalculator());

    private static DefaultHttpContext AuthenticatedContext(Guid userId)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                new Claim("sub", userId.ToString("D"))
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        return new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now) => _now = now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class FakeNutritionDatabase : IUserDatabase
    {
        private readonly string _databaseName;

        private FakeNutritionDatabase(string databaseName)
        {
            _databaseName = databaseName;
        }

        public string DatabaseName => _databaseName;
        public Guid UserId { get; private set; }
        public bool ThrowOnSave { get; set; }
        public bool IsConfigured => true;

        public static async Task<FakeNutritionDatabase> CreateWithUserAsync(
            bool includeProfile,
            bool withMedicalCondition = false,
            string? sharedName = null,
            Guid? userId = null,
            string role = "User")
        {
            var database = new FakeNutritionDatabase(sharedName ?? Guid.NewGuid().ToString("N"))
            {
                UserId = userId ?? Guid.NewGuid()
            };

            await using var db = database.CreateContext();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Nutrition Tester",
                Email = $"{database.UserId:N}@example.test",
                Role = role,
                CreatedAt = ClockNow.UtcDateTime
            });

            if (includeProfile)
            {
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
                    TimeZone = "Asia/Beirut"
                });
            }

            if (withMedicalCondition)
            {
                var allergenId = Guid.NewGuid();
                db.Allergens.Add(new Allergen { AllergenID = allergenId, Name = "Peanuts" });
                db.UserAllergies.Add(new UserAllergy { UserID = database.UserId, AllergenID = allergenId });
                db.MedicalConditions.Add(new MedicalCondition
                {
                    ConditionID = Guid.NewGuid(),
                    UserID = database.UserId,
                    ConditionName = "Diabetes",
                    ReviewStatus = "Pending",
                    AutomaticPlanningAllowed = false,
                    RecordedAt = ClockNow.UtcDateTime
                });
            }

            await db.SaveChangesAsync();
            return database;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            var db = CreateContext();
            return Task.FromResult(UserDatabaseScope.ForTests(db));
        }

        public async Task UpdateProfileAsync(Action<UserProfile> change)
        {
            await using var db = CreateContext();
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == UserId);
            change(profile);
            await db.SaveChangesAsync();
        }

        public async Task<List<NutritionAssessment>> ListAssessmentsAsync(Guid userId)
        {
            await using var db = CreateContext();
            return await db.NutritionAssessments.AsNoTracking()
                .Where(item => item.UserID == userId)
                .ToListAsync();
        }

        private TestApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_databaseName)
                .Options;
            return new TestApplicationDbContext(options) { ThrowOnSave = ThrowOnSave };
        }
    }

    private sealed class TestApplicationDbContext : ApplicationDbContext
    {
        public TestApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public bool ThrowOnSave { get; set; }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (ThrowOnSave)
            {
                throw new InvalidOperationException("simulated database failure");
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }
}
