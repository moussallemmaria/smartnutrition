using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Notifications;

/// <summary>FR-079 request: all four categories must be given as true or false; any other property is refused (400).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NotificationCategoryPreferenceRequest
{
    public bool? MealReminders { get; init; }
    public bool? DrinkReminders { get; init; }
    public bool? NewPlanNotices { get; init; }
    public bool? ProgressNotices { get; init; }
}

public sealed class NotificationCategoryPreferenceResponse
{
    public bool MealReminders { get; init; }
    public bool DrinkReminders { get; init; }
    public bool NewPlanNotices { get; init; }
    public bool ProgressNotices { get; init; }

    /// <summary>True when no category has been saved yet (every value is the default).</summary>
    public bool IsDefault { get; init; }

    public string Note { get; init; } = string.Empty;
}

public enum NotificationCategoryOutcome
{
    Success,
    NotFound,
    UnsupportedRole,
    InvalidRequest,
}

public sealed record NotificationCategoryResult(
    NotificationCategoryOutcome Outcome,
    NotificationCategoryPreferenceResponse? Value,
    string? Message = null);

/// <summary>
/// FR-079 preferences for the notification categories that FR-046 (water), FR-052 (planning period) and FR-066
/// (appointments) did not cover. One existing NotificationPreferences row per category (types Meal, Drink,
/// PlanGenerated, Progress are already in <see cref="DomainRules.NotificationTypes"/>, so no schema change).
/// <list type="bullet">
/// <item>Defaults (no row): timed meal and drink reminders are opt-in, like FR-046 water reminders; new-plan and
/// progress notices are on, like FR-052 and FR-066.</item>
/// <item>Regular Users only (they are the ones with meal plans and progress); others get 403.</item>
/// <item>Runs on the user-scoped database: a user reads and changes only their own rows. The identity comes from the
/// access token alone.</item>
/// <item>Existing Water, Appointment and PlanningReview rows are never read or changed here.</item>
/// </list>
/// The device schedules and shows the local notifications (Expo); nothing is pushed from the server.
/// </summary>
public sealed class NotificationCategoryPreferenceService
{
    public const string Meal = "Meal";
    public const string Drink = "Drink";
    public const string PlanGenerated = "PlanGenerated";
    public const string Progress = "Progress";

    public static readonly IReadOnlyList<string> Categories = [Meal, Drink, PlanGenerated, Progress];

    public static readonly IReadOnlyDictionary<string, bool> Defaults = new Dictionary<string, bool>
    {
        [Meal] = false,
        [Drink] = false,
        [PlanGenerated] = true,
        [Progress] = true,
    };

    public const string InvalidMessage = "Choose on or off for meal reminders, drink reminders, new-plan notices and progress notices.";

    private const string Note =
        "Notifications are scheduled on this device from your current meal plan. They need notification permission, "
        + "and plan changes reach this device the next time the app opens or syncs.";

    private readonly IUserDatabase _database;

    public NotificationCategoryPreferenceService(IUserDatabase database)
    {
        _database = database;
    }

    public async Task<NotificationCategoryResult> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureRegularUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return new NotificationCategoryResult(access.Value, null);
        }

        var rows = await Rows(scope.Db, userId).AsNoTracking().ToListAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return new NotificationCategoryResult(NotificationCategoryOutcome.Success, ToResponse(rows.ToDictionary(row => row.NotificationType, row => row.IsEnabled)));
    }

    public async Task<NotificationCategoryResult> SaveAsync(
        Guid userId,
        NotificationCategoryPreferenceRequest? request,
        CancellationToken cancellationToken)
    {
        if (request?.MealReminders is not { } meal
            || request.DrinkReminders is not { } drink
            || request.NewPlanNotices is not { } newPlan
            || request.ProgressNotices is not { } progress)
        {
            return new NotificationCategoryResult(NotificationCategoryOutcome.InvalidRequest, null, InvalidMessage);
        }

        var wanted = new Dictionary<string, bool>
        {
            [Meal] = meal,
            [Drink] = drink,
            [PlanGenerated] = newPlan,
            [Progress] = progress,
        };

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;
        var access = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return new NotificationCategoryResult(access.Value, null);
        }

        var rows = await Rows(db, userId).ToListAsync(cancellationToken);
        foreach (var (type, enabled) in wanted)
        {
            var row = rows.SingleOrDefault(item => item.NotificationType == type);
            if (row is null)
            {
                db.NotificationPreferences.Add(new NotificationPreference { UserID = userId, NotificationType = type, IsEnabled = enabled });
            }
            else
            {
                row.IsEnabled = enabled;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return new NotificationCategoryResult(NotificationCategoryOutcome.Success, ToResponse(wanted));
    }

    private static IQueryable<NotificationPreference> Rows(ApplicationDbContext db, Guid userId) =>
        db.NotificationPreferences.Where(item =>
            item.UserID == userId
            && (item.NotificationType == Meal
                || item.NotificationType == Drink
                || item.NotificationType == PlanGenerated
                || item.NotificationType == Progress));

    private static NotificationCategoryPreferenceResponse ToResponse(IReadOnlyDictionary<string, bool> stored)
    {
        bool Value(string type) => stored.TryGetValue(type, out var enabled) ? enabled : Defaults[type];
        return new NotificationCategoryPreferenceResponse
        {
            MealReminders = Value(Meal),
            DrinkReminders = Value(Drink),
            NewPlanNotices = Value(PlanGenerated),
            ProgressNotices = Value(Progress),
            IsDefault = Categories.All(type => !stored.ContainsKey(type)),
            Note = Note,
        };
    }

    private static async Task<NotificationCategoryOutcome?> EnsureRegularUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return NotificationCategoryOutcome.NotFound;
        }

        return string.Equals(role, DomainRules.Roles.User, StringComparison.Ordinal)
            ? null
            : NotificationCategoryOutcome.UnsupportedRole;
    }
}
