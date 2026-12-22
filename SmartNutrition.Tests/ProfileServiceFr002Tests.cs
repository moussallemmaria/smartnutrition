using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

// FR-002 Profile: the real ProfileService on an in-memory database. "The user can enter, view, and edit
// their profile information": first save of every SRS field, read-back, editing of scalar fields and of
// every list, medical-condition review status, NotFound / NotRegularUser, and per-user isolation.
public class ProfileServiceFr002Tests
{
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-12-22T09:00:00Z");
    private static readonly Guid Peanuts = Guid.Parse("a1000000-0000-0000-0000-000000000001");
    private static readonly Guid Shellfish = Guid.Parse("a1000000-0000-0000-0000-000000000002");
    private static readonly Guid Vegetarian = Guid.Parse("d1000000-0000-0000-0000-000000000001");
    private static readonly Guid Halal = Guid.Parse("d1000000-0000-0000-0000-000000000002");
    private static readonly Guid Lebanese = Guid.Parse("c1000000-0000-0000-0000-000000000001");
    private static readonly Guid Italian = Guid.Parse("c1000000-0000-0000-0000-000000000002");

    // All 15 SRS FR-002 fields: age (date of birth), gender, height, weight, activity level, workout type,
    // goal, allergies, food dislikes, dietary preferences, medical conditions, preferred cuisines, budget,
    // preferred number of meals and planning preferences (notes and time zone).
    private static ProfileRequest FullRequest() => new()
    {
        FullName = "Profile Tester",
        DateOfBirth = new DateOnly(1994, 3, 15),
        Gender = "Female",
        HeightCm = 168.5m,
        WeightKg = 64.2m,
        ActivityLevel = "LightlyActive",
        WorkoutType = "Cardio",
        Goal = "MaintainWeight",
        DailyBudget = 15.50m,
        BudgetCurrency = "USD",
        PreferredMealsPerDay = 4,
        PlanningPreferences = "  No spicy food  ",
        TimeZone = "Europe/Paris",
        AllergenIds = [Peanuts],
        DietaryPreferenceIds = [Vegetarian],
        CuisineIds = [Lebanese, Italian],
        FoodDislikes = [" Tomato ", "Olives", "tomato"],
        MedicalConditions = ["Asthma"]
    };

    [Fact]
    public async Task First_save_creates_the_user_and_profile_with_every_SRS_field()
    {
        var database = await ProfileDatabase.CreateAsync();
        var userId = Guid.NewGuid();

        var saved = await database.Service().SaveAsync(userId, " first@example.test ", FullRequest(), CancellationToken.None);

        Assert.Equal(ProfileOutcome.Success, saved.Outcome);
        await using var db = database.CreateContext();
        var user = await db.Users.SingleAsync();
        Assert.Equal(userId, user.UserID);
        Assert.Equal("first@example.test", user.Email);
        Assert.Equal("Profile Tester", user.FullName);
        Assert.Equal(DomainRules.Roles.User, user.Role);
        Assert.Equal(ClockNow.UtcDateTime, user.CreatedAt);

        var profile = await db.UserProfiles.SingleAsync();
        Assert.Equal(userId, profile.UserID);
        Assert.Equal(new DateOnly(1994, 3, 15), profile.DateOfBirth);
        Assert.Equal("Female", profile.Gender);
        Assert.Equal(168.5m, profile.HeightCm);
        Assert.Equal(64.2m, profile.WeightKg);
        Assert.Equal("LightlyActive", profile.ActivityLevel);
        Assert.Equal("Cardio", profile.WorkoutType);
        Assert.Equal("MaintainWeight", profile.Goal);
        Assert.Equal(15.50m, profile.DailyBudget);
        Assert.Equal("USD", profile.BudgetCurrency);
        Assert.Equal((short)4, profile.PreferredMealsPerDay);
        Assert.Equal("No spicy food", profile.PlanningPreferences);
        Assert.Equal("Europe/Paris", profile.TimeZone);

        Assert.Equal([Peanuts], await db.UserAllergies.Where(item => item.UserID == userId).Select(item => item.AllergenID).ToListAsync());
        Assert.Equal([Vegetarian], await db.UserDietaryPreferences.Where(item => item.UserID == userId).Select(item => item.DietaryPreferenceID).ToListAsync());
        Assert.Equal(
            new[] { Italian, Lebanese }.OrderBy(id => id),
            (await db.UserCuisines.Where(item => item.UserID == userId).Select(item => item.CuisineID).ToListAsync()).OrderBy(id => id));
        // Trimmed and de-duplicated case-insensitively, keeping the first spelling.
        Assert.Equal(
            new[] { "Olives", "Tomato" },
            (await db.UserFoodDislikes.Where(item => item.UserID == userId).Select(item => item.CustomName!).ToListAsync()).OrderBy(name => name));
        var condition = await db.MedicalConditions.SingleAsync();
        Assert.Equal((userId, "Asthma", DomainRules.ReviewStatuses.Pending, false), (condition.UserID!.Value, condition.ConditionName, condition.ReviewStatus, condition.AutomaticPlanningAllowed));
        Assert.True(saved.Value!.RequiresDietitianReview);
    }

    [Fact]
    public async Task GetAsync_reads_the_saved_profile_back_exactly()
    {
        var database = await ProfileDatabase.CreateAsync();
        var userId = Guid.NewGuid();
        await database.Service().SaveAsync(userId, "read@example.test", FullRequest(), CancellationToken.None);

        var read = await database.Service().GetAsync(userId, CancellationToken.None);

        Assert.Equal(ProfileOutcome.Success, read.Outcome);
        var profile = read.Value!;
        Assert.Equal("Profile Tester", profile.FullName);
        Assert.Equal("read@example.test", profile.Email);
        Assert.Equal(new DateOnly(1994, 3, 15), profile.DateOfBirth);
        Assert.Equal(32, profile.Age); // completed years on 2026-12-22
        Assert.Equal("Female", profile.Gender);
        Assert.Equal(168.5m, profile.HeightCm);
        Assert.Equal(64.2m, profile.WeightKg);
        Assert.Equal("LightlyActive", profile.ActivityLevel);
        Assert.Equal("Cardio", profile.WorkoutType);
        Assert.Equal("MaintainWeight", profile.Goal);
        Assert.Equal(15.50m, profile.DailyBudget);
        Assert.Equal("USD", profile.BudgetCurrency);
        Assert.Equal((short)4, profile.PreferredMealsPerDay);
        Assert.Equal("No spicy food", profile.PlanningPreferences);
        Assert.Equal("Europe/Paris", profile.TimeZone);
        Assert.Equal([Peanuts], profile.AllergenIds);
        Assert.Equal([Vegetarian], profile.DietaryPreferenceIds);
        Assert.Equal(new[] { Italian, Lebanese }.OrderBy(id => id), profile.CuisineIds.OrderBy(id => id));
        Assert.Equal(["Olives", "Tomato"], profile.FoodDislikes);
        Assert.Equal([new MedicalConditionResponse("Asthma", DomainRules.ReviewStatuses.Pending)], profile.MedicalConditions);
        Assert.True(profile.RequiresDietitianReview);
    }

    [Fact]
    public async Task Editing_updates_scalar_fields_and_clearing_the_budget_clears_its_currency()
    {
        var database = await ProfileDatabase.CreateAsync();
        var userId = Guid.NewGuid();
        var service = database.Service();
        await service.SaveAsync(userId, "edit@example.test", FullRequest(), CancellationToken.None);

        var edited = await service.SaveAsync(userId, "other-token-email@example.test", new ProfileRequest
        {
            FullName = "Renamed Tester",
            DateOfBirth = new DateOnly(1990, 1, 2),
            Gender = "Male",
            HeightCm = 181m,
            WeightKg = 80.4m,
            ActivityLevel = "VeryActive",
            WorkoutType = null,
            Goal = "GainWeight",
            DailyBudget = null,
            BudgetCurrency = null,
            PreferredMealsPerDay = null,
            PlanningPreferences = "   ",
            TimeZone = null,
            AllergenIds = [Peanuts],
            DietaryPreferenceIds = [Vegetarian],
            CuisineIds = [Lebanese, Italian],
            FoodDislikes = ["Tomato", "Olives"],
            MedicalConditions = ["Asthma"]
        }, CancellationToken.None);

        Assert.Equal(ProfileOutcome.Success, edited.Outcome);
        await using var db = database.CreateContext();
        var user = await db.Users.SingleAsync();
        Assert.Equal("Renamed Tester", user.FullName);
        // The email comes from the first save only; a later token email never rewrites it.
        Assert.Equal("edit@example.test", user.Email);
        var profile = await db.UserProfiles.SingleAsync();
        Assert.Equal(new DateOnly(1990, 1, 2), profile.DateOfBirth);
        Assert.Equal("Male", profile.Gender);
        Assert.Equal(181m, profile.HeightCm);
        Assert.Equal(80.4m, profile.WeightKg);
        Assert.Equal("VeryActive", profile.ActivityLevel);
        Assert.Null(profile.WorkoutType);
        Assert.Equal("GainWeight", profile.Goal);
        Assert.Null(profile.DailyBudget);
        Assert.Null(profile.BudgetCurrency);
        Assert.Null(profile.PreferredMealsPerDay);
        Assert.Null(profile.PlanningPreferences);
        // No time zone in the request keeps the stored one.
        Assert.Equal("Europe/Paris", profile.TimeZone);
        Assert.Single(await db.GoalChanges.ToListAsync());
    }

    [Fact]
    public async Task Editing_adds_and_removes_allergies_preferences_cuisines_and_dislikes()
    {
        var database = await ProfileDatabase.CreateAsync();
        var userId = Guid.NewGuid();
        var service = database.Service();
        await service.SaveAsync(userId, "lists@example.test", FullRequest(), CancellationToken.None);

        var edited = await service.SaveAsync(userId, null, With(FullRequest(), request => new ProfileRequest
        {
            FullName = request.FullName,
            DateOfBirth = request.DateOfBirth,
            Gender = request.Gender,
            HeightCm = request.HeightCm,
            WeightKg = request.WeightKg,
            ActivityLevel = request.ActivityLevel,
            WorkoutType = request.WorkoutType,
            Goal = request.Goal,
            DailyBudget = request.DailyBudget,
            BudgetCurrency = request.BudgetCurrency,
            PreferredMealsPerDay = request.PreferredMealsPerDay,
            PlanningPreferences = request.PlanningPreferences,
            TimeZone = request.TimeZone,
            AllergenIds = [Shellfish],              // Peanuts removed, Shellfish added
            DietaryPreferenceIds = [Vegetarian, Halal], // Halal added
            CuisineIds = [Italian],                 // Lebanese removed
            FoodDislikes = ["olives", "Mushrooms"], // Tomato removed, Mushrooms added, Olives kept
            MedicalConditions = request.MedicalConditions
        }), CancellationToken.None);

        Assert.Equal(ProfileOutcome.Success, edited.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal([Shellfish], await db.UserAllergies.Where(item => item.UserID == userId).Select(item => item.AllergenID).ToListAsync());
        Assert.Equal(
            new[] { Vegetarian, Halal }.OrderBy(id => id),
            (await db.UserDietaryPreferences.Where(item => item.UserID == userId).Select(item => item.DietaryPreferenceID).ToListAsync()).OrderBy(id => id));
        Assert.Equal([Italian], await db.UserCuisines.Where(item => item.UserID == userId).Select(item => item.CuisineID).ToListAsync());
        // A kept dislike keeps its stored row and spelling; only the removed one goes.
        Assert.Equal(
            new[] { "Mushrooms", "Olives" },
            (await db.UserFoodDislikes.Where(item => item.UserID == userId).Select(item => item.CustomName!).ToListAsync()).OrderBy(name => name));
        Assert.Equal([Shellfish], edited.Value!.AllergenIds);
        Assert.Equal(["Mushrooms", "Olives"], edited.Value.FoodDislikes);

        // Clearing every list leaves no association rows.
        await service.SaveAsync(userId, null, With(FullRequest(), request => new ProfileRequest
        {
            FullName = request.FullName,
            DateOfBirth = request.DateOfBirth,
            Gender = request.Gender,
            HeightCm = request.HeightCm,
            WeightKg = request.WeightKg,
            ActivityLevel = request.ActivityLevel,
            Goal = request.Goal,
            AllergenIds = [],
            DietaryPreferenceIds = [],
            CuisineIds = [],
            FoodDislikes = [],
            MedicalConditions = []
        }), CancellationToken.None);
        await using var cleared = database.CreateContext();
        Assert.Empty(await cleared.UserAllergies.ToListAsync());
        Assert.Empty(await cleared.UserDietaryPreferences.ToListAsync());
        Assert.Empty(await cleared.UserCuisines.ToListAsync());
        Assert.Empty(await cleared.UserFoodDislikes.ToListAsync());
        Assert.Empty(await cleared.MedicalConditions.ToListAsync());
    }

    [Fact]
    public async Task A_kept_condition_keeps_its_review_status_a_new_one_starts_pending_and_a_removed_one_is_deleted()
    {
        var database = await ProfileDatabase.CreateAsync();
        var userId = Guid.NewGuid();
        var service = database.Service();
        await service.SaveAsync(userId, "health@example.test", WithConditions("Asthma", "Diabetes"), CancellationToken.None);

        // A dietitian reviewed Asthma and allowed automatic planning for it (FR-039).
        Guid asthmaId;
        DateTime asthmaRecordedAt;
        await using (var db = database.CreateContext())
        {
            var asthma = await db.MedicalConditions.SingleAsync(item => item.ConditionName == "Asthma");
            asthma.ReviewStatus = "Reviewed";
            asthma.AutomaticPlanningAllowed = true;
            asthmaId = asthma.ConditionID;
            asthmaRecordedAt = asthma.RecordedAt;
            await db.SaveChangesAsync();
        }

        // Asthma kept (different spelling), Diabetes removed, Hypertension added.
        var edited = await service.SaveAsync(userId, null, WithConditions(" asthma ", "Hypertension"), CancellationToken.None);

        Assert.Equal(ProfileOutcome.Success, edited.Outcome);
        await using (var db = database.CreateContext())
        {
            var conditions = await db.MedicalConditions.Where(item => item.UserID == userId).ToListAsync();
            Assert.Equal(2, conditions.Count);
            var kept = conditions.Single(item => item.ConditionID == asthmaId);
            Assert.Equal(("Asthma", "Reviewed", true, asthmaRecordedAt), (kept.ConditionName, kept.ReviewStatus, kept.AutomaticPlanningAllowed, kept.RecordedAt));
            var added = conditions.Single(item => item.ConditionID != asthmaId);
            Assert.Equal(("Hypertension", DomainRules.ReviewStatuses.Pending, false), (added.ConditionName, added.ReviewStatus, added.AutomaticPlanningAllowed));
            Assert.DoesNotContain(conditions, item => item.ConditionName == "Diabetes");
        }

        Assert.True(edited.Value!.RequiresDietitianReview);

        // Removing the pending condition leaves only the reviewed one, so the review flag clears.
        var onlyReviewed = await service.SaveAsync(userId, null, WithConditions("Asthma"), CancellationToken.None);
        Assert.False(onlyReviewed.Value!.RequiresDietitianReview);
        Assert.Equal([new MedicalConditionResponse("Asthma", "Reviewed")], onlyReviewed.Value.MedicalConditions);
    }

    [Fact]
    public async Task Reading_before_a_profile_exists_returns_NotFound()
    {
        var database = await ProfileDatabase.CreateAsync();
        var service = database.Service();

        // No account row at all (a freshly registered user).
        Assert.Equal(ProfileOutcome.NotFound, (await service.GetAsync(Guid.NewGuid(), CancellationToken.None)).Outcome);

        // An account row without a profile.
        var userId = Guid.NewGuid();
        await database.SeedUserAsync(userId, DomainRules.Roles.User);
        var read = await service.GetAsync(userId, CancellationToken.None);
        Assert.Equal(ProfileOutcome.NotFound, read.Outcome);
        Assert.Null(read.Value);
    }

    [Theory]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    [InlineData(DomainRules.Roles.Admin)]
    public async Task Other_roles_get_NotRegularUser_and_nothing_is_written(string role)
    {
        var database = await ProfileDatabase.CreateAsync();
        var userId = Guid.NewGuid();
        await database.SeedUserAsync(userId, role);

        var save = await database.Service().SaveAsync(userId, "staff@example.test", FullRequest(), CancellationToken.None);
        var read = await database.Service().GetAsync(userId, CancellationToken.None);

        Assert.Equal(ProfileOutcome.NotRegularUser, save.Outcome);
        Assert.Equal(ProfileOutcome.NotRegularUser, read.Outcome);
        await using var db = database.CreateContext();
        var user = await db.Users.SingleAsync();
        Assert.Equal(("Seeded Account", role), (user.FullName, user.Role));
        Assert.Empty(await db.UserProfiles.ToListAsync());
        Assert.Empty(await db.UserAllergies.ToListAsync());
        Assert.Empty(await db.MedicalConditions.ToListAsync());
    }

    [Fact]
    public async Task One_users_profile_changes_never_modify_another_users_data()
    {
        var database = await ProfileDatabase.CreateAsync();
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var service = database.Service();
        await service.SaveAsync(owner, "owner@example.test", FullRequest(), CancellationToken.None);
        await service.SaveAsync(other, "other@example.test", FullRequest(), CancellationToken.None);
        var otherBefore = (await service.GetAsync(other, CancellationToken.None)).Value!;

        // The owner edits every field and clears every list.
        await service.SaveAsync(owner, null, new ProfileRequest
        {
            FullName = "Owner Changed",
            DateOfBirth = new DateOnly(1980, 6, 6),
            Gender = "Male",
            HeightCm = 190m,
            WeightKg = 95m,
            ActivityLevel = "Sedentary",
            Goal = "LoseWeight",
            AllergenIds = [Shellfish],
            DietaryPreferenceIds = [],
            CuisineIds = [],
            FoodDislikes = [],
            MedicalConditions = []
        }, CancellationToken.None);

        var otherAfter = (await service.GetAsync(other, CancellationToken.None)).Value!;
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(otherBefore),
            System.Text.Json.JsonSerializer.Serialize(otherAfter));
        await using var db = database.CreateContext();
        Assert.Equal("Profile Tester", (await db.Users.SingleAsync(item => item.UserID == other)).FullName);
        Assert.Single(await db.MedicalConditions.Where(item => item.UserID == other).ToListAsync());
        Assert.Empty(await db.MedicalConditions.Where(item => item.UserID == owner).ToListAsync());
        Assert.Empty(await db.GoalChanges.Where(item => item.UserID == other).ToListAsync());
    }

    [Fact]
    public async Task Unknown_list_ids_and_a_missing_token_email_are_refused_without_writing_anything()
    {
        var database = await ProfileDatabase.CreateAsync();
        var userId = Guid.NewGuid();
        var unknown = With(FullRequest(), request => new ProfileRequest
        {
            FullName = request.FullName,
            DateOfBirth = request.DateOfBirth,
            Gender = request.Gender,
            HeightCm = request.HeightCm,
            WeightKg = request.WeightKg,
            ActivityLevel = request.ActivityLevel,
            Goal = request.Goal,
            AllergenIds = [Guid.NewGuid()],
            DietaryPreferenceIds = [Guid.NewGuid()],
            CuisineIds = [Guid.NewGuid()]
        });

        var refused = await database.Service().SaveAsync(userId, "lists@example.test", unknown, CancellationToken.None);
        var noEmail = await database.Service().SaveAsync(userId, null, FullRequest(), CancellationToken.None);

        Assert.Equal(ProfileOutcome.Invalid, refused.Outcome);
        Assert.Equal(["allergenIds", "cuisineIds", "dietaryPreferenceIds"], refused.Errors.Keys.Order());
        Assert.Equal(ProfileOutcome.Invalid, noEmail.Outcome);
        Assert.True(noEmail.Errors.ContainsKey("email"));
        await using var db = database.CreateContext();
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.UserProfiles.ToListAsync());
    }

    private static ProfileRequest WithConditions(params string[] conditions) => new()
    {
        FullName = "Health Tester",
        DateOfBirth = new DateOnly(1994, 3, 15),
        Gender = "Female",
        HeightCm = 168m,
        WeightKg = 64m,
        ActivityLevel = "LightlyActive",
        Goal = "MaintainWeight",
        MedicalConditions = conditions
    };

    private static ProfileRequest With(ProfileRequest request, Func<ProfileRequest, ProfileRequest> change) => change(request);

    private sealed class ProfileDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");

        public bool IsConfigured => true;

        public static async Task<ProfileDatabase> CreateAsync()
        {
            var database = new ProfileDatabase();
            await using var db = database.CreateContext();
            db.Allergens.AddRange(new Allergen { AllergenID = Peanuts, Name = "Peanuts" }, new Allergen { AllergenID = Shellfish, Name = "Shellfish" });
            db.DietaryPreferences.AddRange(
                new DietaryPreference { DietaryPreferenceID = Vegetarian, Name = "Vegetarian" },
                new DietaryPreference { DietaryPreferenceID = Halal, Name = "Halal" });
            db.Cuisines.AddRange(new Cuisine { CuisineID = Lebanese, Name = "Lebanese" }, new Cuisine { CuisineID = Italian, Name = "Italian" });
            await db.SaveChangesAsync();
            return database;
        }

        public ProfileService Service() => new(this, new FixedTimeProvider(ClockNow));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task SeedUserAsync(Guid userId, string role)
        {
            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Seeded Account",
                Email = $"{userId:N}@example.test",
                Role = role,
                CreatedAt = ClockNow.UtcDateTime
            });
            await db.SaveChangesAsync();
        }

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
