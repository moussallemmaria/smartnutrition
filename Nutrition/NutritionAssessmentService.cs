using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;

namespace SmartNutrition.Nutrition;

public enum NutritionAssessmentOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    IncompleteProfile,
    CalculationFailed
}

public sealed class NutritionAssessmentResult<T>
    where T : class
{
    private NutritionAssessmentResult(
        NutritionAssessmentOutcome outcome,
        T? value,
        IReadOnlyList<MissingProfileField>? missingFields,
        string? message)
    {
        Outcome = outcome;
        Value = value;
        MissingFields = missingFields ?? Array.Empty<MissingProfileField>();
        Message = message;
    }

    public NutritionAssessmentOutcome Outcome { get; }
    public T? Value { get; }
    public IReadOnlyList<MissingProfileField> MissingFields { get; }
    public string? Message { get; }

    public static NutritionAssessmentResult<T> Ok(T value) =>
        new(NutritionAssessmentOutcome.Success, value, null, null);

    public static NutritionAssessmentResult<T> Fail(NutritionAssessmentOutcome outcome, string? message = null) =>
        new(outcome, null, null, message);

    public static NutritionAssessmentResult<T> Incomplete(IReadOnlyList<MissingProfileField> missing) =>
        new(NutritionAssessmentOutcome.IncompleteProfile, null, missing, null);
}

public interface INutritionAssessmentService
{
    Task<NutritionAssessmentResult<NutritionAssessmentReadinessResponse>> GetReadinessAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<NutritionAssessmentResult<NutritionAssessmentReadinessResponse>> GetReadinessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken);

    Task<NutritionAssessmentResult<NutritionAssessmentResponse>> GetLatestAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<NutritionAssessmentResult<NutritionAssessmentListResponse>> ListAsync(
        Guid userId,
        CancellationToken cancellationToken);

    Task<NutritionAssessmentResult<NutritionAssessmentResponse>> GetByIdAsync(
        Guid userId,
        Guid assessmentId,
        CancellationToken cancellationToken);

    Task<NutritionAssessmentResult<NutritionAssessmentResponse>> CalculateAndPersistAsync(
        Guid userId,
        CancellationToken cancellationToken);
}

/// <summary>
/// FR-005. Identity comes from the authenticated caller only. All reads/writes
/// go through the user-scoped database session.
/// </summary>
public sealed class NutritionAssessmentService : INutritionAssessmentService
{
    private static readonly string EstimateDisclaimer =
        "These values are estimates for general wellness planning, not medical or laboratory measurements. They are not a diagnosis.";

    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;
    private readonly NutritionCalculator _calculator;

    public NutritionAssessmentService(
        IUserDatabase database,
        TimeProvider clock,
        NutritionCalculator calculator)
    {
        _database = database;
        _clock = clock;
        _calculator = calculator;
    }

    public async Task<NutritionAssessmentResult<NutritionAssessmentReadinessResponse>> GetReadinessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var result = await GetReadinessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return result;
    }

    // Reuses an ambient user-scoped DbContext (FR-003 sync single-session path).
    public async Task<NutritionAssessmentResult<NutritionAssessmentReadinessResponse>> GetReadinessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        // NFR-002: everything in one database trip.
        var batch = new QueryBatch(db);
        var userRead = batch.Add(db.Users.AsNoTracking().Where(item => item.UserID == userId));
        var profileRead = batch.Add(db.UserProfiles.AsNoTracking().Where(item => item.UserID == userId));
        var contextReads = new ContextReads(batch, db, userId);
        var latestRead = batch.Add(db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .Take(1));
        var plansRead = batch.Add(db.MealPlans.AsNoTracking().Where(item => item.UserID == userId));
        await batch.ExecuteAsync(cancellationToken);

        var access = CheckUser(userRead.Rows.SingleOrDefault());
        if (access is not null)
        {
            return NutritionAssessmentResult<NutritionAssessmentReadinessResponse>.Fail(access.Value);
        }

        var context = BuildContext(contextReads, profileRead.Rows.SingleOrDefault());
        var missing = context.MissingFields;
        var latestEntity = latestRead.Rows.SingleOrDefault();
        var latest = latestEntity is null ? null : MapResponse(latestEntity, context);

        var blockers = NutritionAssessmentReview.FindPlanBlockers(
            profileComplete: missing.Count == 0,
            hasAssessment: latest is not null,
            assessmentOutdated: latest?.IsOutdated == true,
            requiresDietitianConsultation: context.RequiresDietitianConsultation);

        var expiredPlan = latestEntity is null
            ? null
            : MealPlanExpiry.FindPendingReplacement(plansRead.Rows, latestEntity.AssessmentID);

        return NutritionAssessmentResult<NutritionAssessmentReadinessResponse>.Ok(
            new NutritionAssessmentReadinessResponse
            {
                IsReady = missing.Count == 0,
                MissingFields = missing,
                LatestAssessment = latest,
                RequiresDietitianConsultationBeforeMealPlanning = context.RequiresDietitianConsultation,
                Disclaimer = EstimateDisclaimer,
                CanGeneratePlan = blockers.Count == 0,
                PlanBlockers = blockers,
                ExpiredPlan = expiredPlan
            });
    }

    public async Task<NutritionAssessmentResult<NutritionAssessmentResponse>> GetLatestAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Fail(access.Value);
        }

        var entity = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (entity is null)
        {
            await scope.CommitAsync(cancellationToken);
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Fail(
                NutritionAssessmentOutcome.NotFound,
                "No nutrition assessment has been generated yet.");
        }

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var context = await LoadContextAsync(db, userId, profile, cancellationToken);
        var response = MapResponse(entity, context);
        await scope.CommitAsync(cancellationToken);
        return NutritionAssessmentResult<NutritionAssessmentResponse>.Ok(response);
    }

    public async Task<NutritionAssessmentResult<NutritionAssessmentListResponse>> ListAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            return NutritionAssessmentResult<NutritionAssessmentListResponse>.Fail(access.Value);
        }

        var items = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .Select(item => new NutritionAssessmentSummary
            {
                AssessmentId = item.AssessmentID,
                AssessedAt = item.AssessedAt,
                EstimatedBmi = item.EstimatedBMI,
                CalorieTarget = item.CalorieTarget,
                NutritionalDirection = item.NutritionalDirection
            })
            .ToListAsync(cancellationToken);

        await scope.CommitAsync(cancellationToken);
        return NutritionAssessmentResult<NutritionAssessmentListResponse>.Ok(
            new NutritionAssessmentListResponse { Items = items });
    }

    public async Task<NutritionAssessmentResult<NutritionAssessmentResponse>> GetByIdAsync(
        Guid userId,
        Guid assessmentId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Fail(access.Value);
        }

        // Ownership: UserID filter + user-scoped RLS.
        var entity = await db.NutritionAssessments.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.AssessmentID == assessmentId && item.UserID == userId,
                cancellationToken);
        if (entity is null)
        {
            await scope.CommitAsync(cancellationToken);
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Fail(
                NutritionAssessmentOutcome.NotFound,
                "That nutrition assessment was not found.");
        }

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var context = await LoadContextAsync(db, userId, profile, cancellationToken);
        var response = MapResponse(entity, context);
        await scope.CommitAsync(cancellationToken);
        return NutritionAssessmentResult<NutritionAssessmentResponse>.Ok(response);
    }

    public async Task<NutritionAssessmentResult<NutritionAssessmentResponse>> CalculateAndPersistAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Fail(access.Value);
        }

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (profile is null)
        {
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Incomplete(
                FindMissingFields(null, DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime)));
        }

        var context = await LoadContextAsync(db, userId, profile, cancellationToken);
        var missing = context.MissingFields;
        if (missing.Count > 0)
        {
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Incomplete(missing);
        }

        var calculation = _calculator.Calculate(BuildInput(profile, context.Today));

        if (!calculation.Succeeded || calculation.Result is null)
        {
            return NutritionAssessmentResult<NutritionAssessmentResponse>.Fail(
                NutritionAssessmentOutcome.CalculationFailed,
                calculation.Message ?? "The nutrition assessment could not be calculated.");
        }

        var result = calculation.Result;
        var now = _clock.GetUtcNow().UtcDateTime;
        var entity = new NutritionAssessment
        {
            AssessmentID = Guid.NewGuid(),
            UserID = userId,
            AssessedAt = now,
            EstimatedBMI = result.Bmi,
            EstimatedBMR = result.BmrKcal,
            EstimatedTDEE = result.TdeeKcal,
            CalorieTarget = result.CalorieTargetKcal,
            ProteinTargetG = result.ProteinTargetG,
            CarbTargetG = result.CarbTargetG,
            FatTargetG = result.FatTargetG,
            WaterTargetMl = result.WaterTargetMl,
            NutritionalDirection = result.NutritionalDirection
        };

        db.NutritionAssessments.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        // FR-045. Snapshot the new personalized target onto today/future plan days and
        // reconcile FR-044 scheduled glasses. Past days and completed WaterLogs stay intact.
        // Use the profile timezone (same calendar as meal-plan days), not UTC context.Today.
        var scheduleToday = UserLocalCalendar.Today(_clock.GetUtcNow(), profile.TimeZone);

        // FR-082. If the current goal differs from the goal the active plan was built with (from
        // GoalChanges after the plan's assessment), its targets no longer match: expire it in this same transaction (never on the goal edit
        // itself, never when calculation fails above). The water sync below then skips it,
        // and keeps FR-045 behaviour for plans with no goal change.
        var expiredPlan = await MealPlanExpiry.ExpireAfterGoalChangeAsync(
            db,
            userId,
            entity.AssessmentID,
            profile.Goal,
            scheduleToday,
            now,
            cancellationToken);

        await WaterTargetScheduleSync.ApplyToActiveScheduleAsync(
            db,
            userId,
            result.WaterTargetMl,
            scheduleToday,
            cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var response = MapResponse(entity, context, result);
        response.ExpiredPlan = expiredPlan;
        return NutritionAssessmentResult<NutritionAssessmentResponse>.Ok(response);
    }

    private async Task<NutritionAssessmentOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        return CheckUser(await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken));
    }

    private static NutritionAssessmentOutcome? CheckUser(User? user)
    {
        if (user is null)
        {
            return NutritionAssessmentOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return NutritionAssessmentOutcome.NotRegularUser;
        }

        return null;
    }

    private async Task<AssessmentContext> LoadContextAsync(
        ApplicationDbContext db,
        Guid userId,
        UserProfile? profile,
        CancellationToken cancellationToken)
    {
        var batch = new QueryBatch(db);
        var reads = new ContextReads(batch, db, userId);
        await batch.ExecuteAsync(cancellationToken);
        return BuildContext(reads, profile);
    }

    private sealed class ContextReads(QueryBatch batch, ApplicationDbContext db, Guid userId)
    {
        public QueryBatch.Result<MedicalCondition> Medical { get; } = batch.Add(db.MedicalConditions.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderBy(item => item.ConditionName));

        public QueryBatch.Result<string> Allergies { get; } = batch.Add(
            from link in db.UserAllergies.AsNoTracking()
            join allergen in db.Allergens.AsNoTracking() on link.AllergenID equals allergen.AllergenID
            where link.UserID == userId
            orderby allergen.Name
            select allergen.Name,
            row => row.GetString(0));

        public QueryBatch.Result<string> Preferences { get; } = batch.Add(
            from link in db.UserDietaryPreferences.AsNoTracking()
            join preference in db.DietaryPreferences.AsNoTracking()
                on link.DietaryPreferenceID equals preference.DietaryPreferenceID
            where link.UserID == userId
            orderby preference.Name
            select preference.Name,
            row => row.GetString(0));

        public QueryBatch.Result<string> Dislikes { get; } = batch.Add(
            db.UserFoodDislikes.AsNoTracking()
                .Where(item => item.UserID == userId)
                .Select(item => item.CustomName ?? string.Empty)
                .Where(name => name != string.Empty)
                .OrderBy(name => name),
            row => row.GetString(0));
    }

    private AssessmentContext BuildContext(ContextReads reads, UserProfile? profile)
    {
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        var medical = reads.Medical.Rows;
        var requiresDietitian = medical.Count > 0 && medical.Any(item => !item.AutomaticPlanningAllowed);

        // FR-009. What the current profile would produce now. Used only to tell
        // whether a stored assessment is outdated; nothing is persisted here.
        var missing = FindMissingFields(profile, today);
        NutritionCalculationResult? current = null;
        if (profile is not null && missing.Count == 0)
        {
            var outcome = _calculator.Calculate(BuildInput(profile, today));
            current = outcome.Succeeded ? outcome.Result : null;
        }

        return new AssessmentContext(
            Today: today,
            MedicalConditionNames: medical.Select(item => item.ConditionName).ToList(),
            AllergyNames: reads.Allergies.Rows,
            DietaryPreferenceNames: reads.Preferences.Rows,
            FoodDislikes: reads.Dislikes.Rows,
            RequiresDietitianConsultation: requiresDietitian,
            Profile: profile,
            MissingFields: missing,
            Current: current);
    }

    // Callers check FindMissingFields first, so the required values are present.
    private static NutritionCalculationInput BuildInput(UserProfile profile, DateOnly today) =>
        new(
            AgeYears: ProfileRules.AgeOn(profile.DateOfBirth!.Value, today),
            Gender: profile.Gender!,
            HeightCm: profile.HeightCm!.Value,
            WeightKg: profile.WeightKg!.Value,
            ActivityLevel: profile.ActivityLevel!,
            Goal: profile.Goal!,
            WorkoutType: profile.WorkoutType);

    internal static IReadOnlyList<MissingProfileField> FindMissingFields(UserProfile? profile, DateOnly today)
    {
        var missing = new List<MissingProfileField>();

        if (profile is null)
        {
            missing.Add(new MissingProfileField
            {
                Field = "profile",
                Label = "Profile",
                Message = "Set up your profile before generating a nutrition assessment."
            });
            return missing;
        }

        if (profile.DateOfBirth is null)
        {
            missing.Add(Field("dateOfBirth", "Date of birth", "Enter your date of birth."));
        }
        else if (ProfileRules.AgeOn(profile.DateOfBirth.Value, today) < ProfileValues.MinimumAge)
        {
            missing.Add(Field(
                "dateOfBirth",
                "Date of birth",
                $"SmartNutrition is for adults aged {ProfileValues.MinimumAge} and over."));
        }

        if (!ProfileValues.IsOneOf(ProfileValues.Genders, profile.Gender))
        {
            missing.Add(Field("gender", "Gender", "Choose your gender."));
        }

        if (profile.HeightCm is not { } height
            || height < ProfileValues.MinHeightCm
            || height > ProfileValues.MaxHeightCm)
        {
            missing.Add(Field(
                "heightCm",
                "Height",
                $"Enter a height between {ProfileValues.MinHeightCm:0} and {ProfileValues.MaxHeightCm:0} cm."));
        }

        if (profile.WeightKg is not { } weight
            || weight < ProfileValues.MinWeightKg
            || weight > ProfileValues.MaxWeightKg)
        {
            missing.Add(Field(
                "weightKg",
                "Weight",
                $"Enter a weight between {ProfileValues.MinWeightKg:0} and {ProfileValues.MaxWeightKg:0} kg."));
        }

        if (!ProfileValues.IsOneOf(ProfileValues.ActivityLevels, profile.ActivityLevel))
        {
            missing.Add(Field("activityLevel", "Activity level", "Choose your activity level."));
        }

        if (!ProfileValues.IsOneOf(ProfileValues.Goals, profile.Goal))
        {
            missing.Add(Field("goal", "Goal", "Choose your nutrition goal."));
        }

        return missing;
    }

    private static MissingProfileField Field(string field, string label, string message) =>
        new() { Field = field, Label = label, Message = message };

    private static NutritionAssessmentResponse MapResponse(
        NutritionAssessment entity,
        AssessmentContext context,
        NutritionCalculationResult? live = null)
    {
        var bmi = live?.Bmi ?? entity.EstimatedBMI;
        // Null means the current profile can no longer be calculated, which also
        // makes the stored result out of date.
        var changes = NutritionAssessmentReview.Compare(entity, live ?? context.Current);
        return new NutritionAssessmentResponse
        {
            AssessmentId = entity.AssessmentID,
            AssessedAt = entity.AssessedAt,
            EstimatedBmi = entity.EstimatedBMI,
            BmiCategory = live?.BmiCategory ?? NutritionCalculator.ClassifyBmi(bmi),
            EstimatedBmr = entity.EstimatedBMR,
            EstimatedTdee = entity.EstimatedTDEE,
            CalorieTarget = entity.CalorieTarget,
            ProteinTargetG = entity.ProteinTargetG,
            CarbTargetG = entity.CarbTargetG,
            FatTargetG = entity.FatTargetG,
            WaterTargetMl = entity.WaterTargetMl,
            NutritionalDirection = entity.NutritionalDirection
                ?? live?.NutritionalDirection
                ?? string.Empty,
            BmrEquation = live?.BmrEquation ?? NutritionAssessmentAssumptions.BmrEquation,
            ActivityFactor = live?.ActivityFactor
                ?? (context.Profile?.ActivityLevel is { } level
                    && NutritionAssessmentAssumptions.ActivityFactors.TryGetValue(level, out var factor)
                        ? factor
                        : 0m),
            Disclaimer = live?.Disclaimer ?? EstimateDisclaimer,
            RequiresDietitianConsultationBeforeMealPlanning = context.RequiresDietitianConsultation,
            MedicalConditionNames = context.MedicalConditionNames,
            AllergyNames = context.AllergyNames,
            DietaryPreferenceNames = context.DietaryPreferenceNames,
            FoodDislikes = context.FoodDislikes,
            IsOutdated = changes is null || changes.Count > 0,
            Changes = changes ?? Array.Empty<NutritionAssessmentChange>()
        };
    }

    private sealed record AssessmentContext(
        DateOnly Today,
        IReadOnlyList<string> MedicalConditionNames,
        IReadOnlyList<string> AllergyNames,
        IReadOnlyList<string> DietaryPreferenceNames,
        IReadOnlyList<string> FoodDislikes,
        bool RequiresDietitianConsultation,
        UserProfile? Profile,
        IReadOnlyList<MissingProfileField> MissingFields,
        NutritionCalculationResult? Current);
}
