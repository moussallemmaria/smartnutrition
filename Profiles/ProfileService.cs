using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using SmartNutrition.Models.Profile;

namespace SmartNutrition.Profiles;

public enum ProfileOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    Invalid
}

public sealed class ProfileResult<T>
    where T : class
{
    private ProfileResult(ProfileOutcome outcome, T? value, IReadOnlyDictionary<string, string>? errors)
    {
        Outcome = outcome;
        Value = value;
        Errors = errors ?? new Dictionary<string, string>();
    }

    public ProfileOutcome Outcome { get; }
    public T? Value { get; }
    public IReadOnlyDictionary<string, string> Errors { get; }

    public static ProfileResult<T> Success(T value) => new(ProfileOutcome.Success, value, null);
    public static ProfileResult<T> Fail(ProfileOutcome outcome) => new(outcome, null, null);
    public static ProfileResult<T> Invalid(IReadOnlyDictionary<string, string> errors) =>
        new(ProfileOutcome.Invalid, null, errors);
}

// Every query runs in a user-scoped session, so row-level security limits it to
// the caller's rows. The explicit UserID filters are a second check, not the only one.
public sealed class ProfileService
{
    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;

    public ProfileService(IUserDatabase database, TimeProvider clock)
    {
        _database = database;
        _clock = clock;
    }

    public async Task<ProfileResult<ProfileOptionsResponse>> GetOptionsAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var options = new ProfileOptionsResponse
        {
            Allergens = await db.Allergens.AsNoTracking()
                .OrderBy(item => item.Name)
                .Select(item => new LookupOption(item.AllergenID, item.Name))
                .ToListAsync(cancellationToken),
            DietaryPreferences = await db.DietaryPreferences.AsNoTracking()
                .OrderBy(item => item.Name)
                .Select(item => new LookupOption(item.DietaryPreferenceID, item.Name))
                .ToListAsync(cancellationToken),
            Cuisines = await db.Cuisines.AsNoTracking()
                .OrderBy(item => item.Name)
                .Select(item => new LookupOption(item.CuisineID, item.Name))
                .ToListAsync(cancellationToken)
        };

        await scope.CommitAsync(cancellationToken);
        return ProfileResult<ProfileOptionsResponse>.Success(options);
    }

    // NotFound covers both a missing account row and a missing profile, and says nothing about other users.
    public async Task<ProfileResult<ProfileResponse>> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var result = await GetAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return result;
    }

    // Reuses an ambient user-scoped DbContext (FR-003 sync single-session path).
    public async Task<ProfileResult<ProfileResponse>> GetAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var batch = new QueryBatch(db);
        var reads = new ProfileReads(batch, db, userId);
        await batch.ExecuteAsync(cancellationToken);
        return Read(reads);
    }

    /// <summary>NFR-002: the queries behind <see cref="GetAsync(Guid, CancellationToken)"/>, added to a batch.</summary>
    public sealed class ProfileReads(QueryBatch batch, ApplicationDbContext db, Guid userId)
    {
        public QueryBatch.Result<User> User { get; } = batch.Add(db.Users.AsNoTracking().Where(item => item.UserID == userId));

        public QueryBatch.Result<UserProfile> Profile { get; } =
            batch.Add(db.UserProfiles.AsNoTracking().Where(item => item.UserID == userId));

        public ResponseReads Response { get; } = new(batch, db, userId);
    }

    public sealed class ResponseReads(QueryBatch batch, ApplicationDbContext db, Guid userId)
    {
        public QueryBatch.Result<MedicalCondition> Conditions { get; } = batch.Add(db.MedicalConditions.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderBy(item => item.RecordedAt));

        public QueryBatch.Result<Guid> AllergenIds { get; } = batch.Add(
            db.UserAllergies.AsNoTracking().Where(link => link.UserID == userId).Select(link => link.AllergenID),
            row => row.GetGuid(0));

        public QueryBatch.Result<Guid> DietaryPreferenceIds { get; } = batch.Add(
            db.UserDietaryPreferences.AsNoTracking().Where(link => link.UserID == userId).Select(link => link.DietaryPreferenceID),
            row => row.GetGuid(0));

        public QueryBatch.Result<Guid> CuisineIds { get; } = batch.Add(
            db.UserCuisines.AsNoTracking().Where(link => link.UserID == userId).Select(link => link.CuisineID),
            row => row.GetGuid(0));

        public QueryBatch.Result<string> FoodDislikes { get; } = batch.Add(
            db.UserFoodDislikes.AsNoTracking()
                .Where(item => item.UserID == userId && item.CustomName != null)
                .OrderBy(item => item.CustomName)
                .Select(item => item.CustomName!),
            row => row.GetString(0));
    }

    /// <summary>The profile from reads that have run.</summary>
    public ProfileResult<ProfileResponse> Read(ProfileReads reads)
    {
        var user = reads.User.Rows.SingleOrDefault();
        if (user is null)
        {
            return ProfileResult<ProfileResponse>.Fail(ProfileOutcome.NotFound);
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return ProfileResult<ProfileResponse>.Fail(ProfileOutcome.NotRegularUser);
        }

        var profile = reads.Profile.Rows.SingleOrDefault();
        return profile is null
            ? ProfileResult<ProfileResponse>.Fail(ProfileOutcome.NotFound)
            : ProfileResult<ProfileResponse>.Success(BuildResponse(reads.Response, user, profile));
    }

    // tokenEmail is the email claim from the validated access token. It is used only
    // when the account row does not exist yet; the request body cannot change it.
    public async Task<ProfileResult<ProfileResponse>> SaveAsync(
        Guid userId,
        string? tokenEmail,
        ProfileRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var allergenIds = (request.AllergenIds ?? []).Distinct().ToList();
        var preferenceIds = (request.DietaryPreferenceIds ?? []).Distinct().ToList();
        var cuisineIds = (request.CuisineIds ?? []).Distinct().ToList();

        var errors = new Dictionary<string, string>();
        if (await db.Allergens.CountAsync(item => allergenIds.Contains(item.AllergenID), cancellationToken) != allergenIds.Count)
        {
            errors["allergenIds"] = "One or more allergies are not in the list.";
        }

        if (await db.DietaryPreferences.CountAsync(item => preferenceIds.Contains(item.DietaryPreferenceID), cancellationToken) != preferenceIds.Count)
        {
            errors["dietaryPreferenceIds"] = "One or more dietary preferences are not in the list.";
        }

        if (await db.Cuisines.CountAsync(item => cuisineIds.Contains(item.CuisineID), cancellationToken) != cuisineIds.Count)
        {
            errors["cuisineIds"] = "One or more cuisines are not in the list.";
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var fullName = request.FullName!.Trim();
        var user = await db.Users.SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            if (string.IsNullOrWhiteSpace(tokenEmail))
            {
                errors["email"] = "Your account has no email address. Sign in again and retry.";
            }
            else
            {
                // users_insert and protect_user_role only allow the caller's own row with Role 'User'.
                user = new User
                {
                    UserID = userId,
                    FullName = fullName,
                    Email = tokenEmail.Trim(),
                    Role = DomainRules.Roles.User,
                    CreatedAt = now
                };
                db.Users.Add(user);
            }
        }
        else if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return ProfileResult<ProfileResponse>.Fail(ProfileOutcome.NotRegularUser);
        }
        else
        {
            user.FullName = fullName;
        }

        if (errors.Count > 0 || user is null)
        {
            return ProfileResult<ProfileResponse>.Invalid(errors);
        }

        var profile = await db.UserProfiles.SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        // Plan-shaping values before this save (FR-011 meals per day, FR-002 budget, cuisines).
        var planInputsBefore = profile is null
            ? null
            : MealPlanExpiry.PlanInputs(
                profile.PreferredMealsPerDay,
                profile.DailyBudget,
                profile.BudgetCurrency,
                await db.UserCuisines.AsNoTracking().Where(link => link.UserID == userId).Select(link => link.CuisineID).ToListAsync(cancellationToken));
        if (profile is null)
        {
            profile = new UserProfile { UserID = userId };
            db.UserProfiles.Add(profile);
        }
        else if (profile.Goal is not null && !string.Equals(profile.Goal, request.Goal, StringComparison.Ordinal))
        {
            db.GoalChanges.Add(new GoalChange
            {
                GoalChangeID = Guid.NewGuid(),
                UserID = userId,
                PreviousGoal = profile.Goal,
                NewGoal = request.Goal!,
                ChangedAt = now
            });
        }

        profile.DateOfBirth = request.DateOfBirth;
        profile.Gender = request.Gender;
        profile.HeightCm = request.HeightCm;
        profile.WeightKg = request.WeightKg;
        profile.ActivityLevel = request.ActivityLevel;
        profile.WorkoutType = request.WorkoutType;
        profile.Goal = request.Goal;
        profile.DailyBudget = request.DailyBudget;
        profile.BudgetCurrency = request.DailyBudget is null ? null : request.BudgetCurrency;
        profile.PreferredMealsPerDay = request.PreferredMealsPerDay;
        var planning = request.PlanningPreferences?.Trim();
        profile.PlanningPreferences = string.IsNullOrEmpty(planning) ? null : planning;
        if (request.TimeZone is not null)
        {
            profile.TimeZone = request.TimeZone;
        }

        await SyncLinksAsync(
            db.UserAllergies,
            db.UserAllergies.Where(link => link.UserID == userId),
            link => link.AllergenID,
            allergenIds,
            id => new UserAllergy { UserID = userId, AllergenID = id },
            cancellationToken);
        await SyncLinksAsync(
            db.UserDietaryPreferences,
            db.UserDietaryPreferences.Where(link => link.UserID == userId),
            link => link.DietaryPreferenceID,
            preferenceIds,
            id => new UserDietaryPreference { UserID = userId, DietaryPreferenceID = id },
            cancellationToken);
        await SyncLinksAsync(
            db.UserCuisines,
            db.UserCuisines.Where(link => link.UserID == userId),
            link => link.CuisineID,
            cuisineIds,
            id => new UserCuisine { UserID = userId, CuisineID = id },
            cancellationToken);

        // Keep the chip list the user edited. Explicit food names in planning notes are
        // also applied at meal-plan time via FoodDislikeResolver (BR-003).
        var dislikes = ProfileRules.NormalizeTexts(request.FoodDislikes);
        var existingDislikes = await db.UserFoodDislikes
            .Where(item => item.UserID == userId && item.CustomName != null)
            .ToListAsync(cancellationToken);
        db.UserFoodDislikes.RemoveRange(existingDislikes.Where(item => !ContainsText(dislikes, item.CustomName!)));
        db.UserFoodDislikes.AddRange(dislikes
            .Where(name => !existingDislikes.Any(item => SameText(item.CustomName!, name)))
            .Select(name => new UserFoodDislike { DislikeID = Guid.NewGuid(), UserID = userId, CustomName = name }));

        // Existing conditions keep their review status. New ones start Pending with automatic planning off (FR-039).
        var conditions = ProfileRules.NormalizeTexts(request.MedicalConditions);
        var existingConditions = await db.MedicalConditions
            .Where(item => item.UserID == userId)
            .ToListAsync(cancellationToken);
        db.MedicalConditions.RemoveRange(existingConditions.Where(item => !ContainsText(conditions, item.ConditionName)));
        db.MedicalConditions.AddRange(conditions
            .Where(name => !existingConditions.Any(item => SameText(item.ConditionName, name)))
            .Select(name => new MedicalCondition
            {
                ConditionID = Guid.NewGuid(),
                UserID = userId,
                ConditionName = name,
                ReviewStatus = DomainRules.ReviewStatuses.Pending,
                AutomaticPlanningAllowed = false,
                RecordedAt = now
            }));

        await db.SaveChangesAsync(cancellationToken);

        // The active plan can't follow a new meals-per-day, budget or cuisine choice in place, so it
        // expires (FR-082 history rules) in this same transaction and the user generates a new one.
        // Allergies, preferences and dislikes are already applied in place (FR-037 / FR-038), and
        // goal-driven target changes expire on recalculation (FR-082); neither is handled here.
        var planInputsAfter = MealPlanExpiry.PlanInputs(
            profile.PreferredMealsPerDay,
            profile.DailyBudget,
            profile.BudgetCurrency,
            request.CuisineIds ?? []);
        if (planInputsBefore is not null && planInputsBefore != planInputsAfter)
        {
            await MealPlanExpiry.ExpireAfterProfileChangeAsync(
                db,
                userId,
                UserLocalCalendar.Today(_clock.GetUtcNow(), profile.TimeZone),
                now,
                cancellationToken);
        }

        var response = await BuildResponseAsync(db, user, profile, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ProfileResult<ProfileResponse>.Success(response);
    }

    private async Task<ProfileResponse> BuildResponseAsync(
        ApplicationDbContext db,
        User user,
        UserProfile profile,
        CancellationToken cancellationToken)
    {
        var batch = new QueryBatch(db);
        var reads = new ResponseReads(batch, db, user.UserID);
        await batch.ExecuteAsync(cancellationToken);
        return BuildResponse(reads, user, profile);
    }

    private ProfileResponse BuildResponse(ResponseReads reads, User user, UserProfile profile)
    {
        var conditions = reads.Conditions.Rows;
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

        return new ProfileResponse
        {
            FullName = user.FullName,
            Email = user.Email,
            DateOfBirth = profile.DateOfBirth,
            Age = profile.DateOfBirth is { } dateOfBirth ? ProfileRules.AgeOn(dateOfBirth, today) : null,
            Gender = profile.Gender,
            HeightCm = profile.HeightCm,
            WeightKg = profile.WeightKg,
            ActivityLevel = profile.ActivityLevel,
            WorkoutType = profile.WorkoutType,
            Goal = profile.Goal,
            DailyBudget = profile.DailyBudget,
            BudgetCurrency = profile.BudgetCurrency,
            PreferredMealsPerDay = profile.PreferredMealsPerDay,
            PlanningPreferences = profile.PlanningPreferences,
            TimeZone = profile.TimeZone,
            AllergenIds = reads.AllergenIds.Rows,
            DietaryPreferenceIds = reads.DietaryPreferenceIds.Rows,
            CuisineIds = reads.CuisineIds.Rows,
            FoodDislikes = reads.FoodDislikes.Rows,
            MedicalConditions = conditions
                .Select(item => new MedicalConditionResponse(item.ConditionName, item.ReviewStatus))
                .ToList(),
            RequiresDietitianReview = conditions.Any(item => !item.AutomaticPlanningAllowed)
        };
    }

    private static async Task SyncLinksAsync<TLink>(
        DbSet<TLink> set,
        IQueryable<TLink> existingQuery,
        Func<TLink, Guid> key,
        IReadOnlyCollection<Guid> wanted,
        Func<Guid, TLink> create,
        CancellationToken cancellationToken)
        where TLink : class
    {
        var existing = await existingQuery.ToListAsync(cancellationToken);
        var have = existing.Select(key).ToHashSet();
        set.RemoveRange(existing.Where(link => !wanted.Contains(key(link))));
        set.AddRange(wanted.Where(id => !have.Contains(id)).Select(create));
    }

    private static bool SameText(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static bool ContainsText(IEnumerable<string> values, string value) =>
        values.Any(item => SameText(item, value));
}
