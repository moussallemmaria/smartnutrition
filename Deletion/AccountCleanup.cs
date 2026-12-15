namespace SmartNutrition.Deletion;

// One disposable account. Production never constructs this from the shared database.
public sealed class DisposableAccount
{
    public required Guid RequestId { get; init; }
    public required Guid UserId { get; init; }
    public bool AuthUserExists { get; set; } = true;
    public bool ApplicationUserExists { get; set; } = true;
    public bool AuditRetained { get; set; } = true;
    public Guid? AuditUserId { get; set; }
    public List<string> PersonalTables { get; } = new(DeletionOrder.PersonalTables);
    public List<string> StorageObjects { get; } = [];
    public List<HeldRecord> Medical { get; } = [];
    public List<HeldRecord> Billing { get; } = [];
    public List<HeldRecord> ClinicLinks { get; } = [];
    // FR-073 professional audit rows naming this account as the actor. Always retained, never changed.
    public List<HeldRecord> ProfessionalAudit { get; } = [];
    public List<string> SharedRows { get; } = ["SubscriptionPlans", "Clinics", "Dietitians", "Foods"];
    public List<string> Operations { get; } = [];

    public bool HasBlockingUserReference() =>
        Medical.Concat(Billing).Concat(ClinicLinks).Concat(ProfessionalAudit).Any(record => record.UserId == UserId);
}

public sealed class HeldRecord
{
    public required string Table { get; init; }
    public Guid? UserId { get; set; }
    public string? DirectIdentifier { get; set; }
    public string? Amount { get; set; }
    public bool RestrictedAccess { get; set; }
}

// Children are listed before the parents they reference.
public static class DeletionOrder
{
    public static readonly string[] PersonalTables =
    [
        "FoodLogItems",
        "FoodPhotoAnalysisItems",
        "FoodPhotoAnalyses",
        "FoodLogs",
        "GroceryListItems",
        "GroceryLists",
        "AiMessages",
        "AiConversations",
        "MealOptions",
        "MealChanges",
        "RestaurantSlotOptions",
        "ScheduledWaterIntakes",
        "MealSlots",
        "PlanDays",
        "PlanQuestionnaireAnswers",
        "PlanQuestionnaires",
        "DailyMealSwapQuotas",
        "MealPlans",
        "UserFavoriteMeals",
        "ProgressMeasurements",
        "MediaFiles",
        "BodyPhotoStorageCleanups",
        "BodyAssessments",
        "ProgressRecords",
        "WaterLogs",
        "ActivityLogs",
        "NutritionAssessments",
        "WeeklyNutritionReports",
        "UserAllergies",
        "UserDietaryPreferences",
        "UserCuisines",
        "UserFoodDislikes",
        "GoalChanges",
        "Notifications",
        "NotificationPreferences",
        "UserProfiles"
    ];

    // Required UserID columns use ON DELETE RESTRICT. Detaching them needs a later migration.
    public static readonly string[] PostgresRestrictsUserDelete =
    [
        "MedicalConditions",
        "Payments",
        "Subscriptions",
        "FeatureUsageEvents",
        "Appointments",
        "ClientAssignments"
    ];
}

public interface IUserStorageCleanup
{
    Task DeletePrefixAsync(Guid userId, IReadOnlyCollection<string> objectPaths, CancellationToken cancellationToken);

    Task DeleteUserFolderAsync(Guid userId, CancellationToken cancellationToken) =>
        DeletePrefixAsync(userId, [], cancellationToken);
}

public interface IUserAuthCleanup
{
    Task DeleteAsync(Guid userId, CancellationToken cancellationToken);
}

// Applies one checkpoint. Database, storage, and Auth are separate calls.
public static class AccountCleanup
{
    public static async Task ExecuteAsync(
        string step,
        DisposableAccount account,
        RetentionPolicy policy,
        IUserStorageCleanup storage,
        IUserAuthCleanup auth,
        CancellationToken cancellationToken)
    {
        if (policy.BlocksActivation)
        {
            throw new DeletionStepException("retention_approval_required");
        }

        switch (step)
        {
            case "PersonalData":
                DeletePersonalTables(account);
                break;
            case "Storage":
                await DeleteStorageAsync(account, storage, cancellationToken);
                break;
            case "RetainedRecords":
                ApplyHeldRecords(account, policy);
                break;
            case "AuthAccount":
                await DeleteAuthAsync(account, auth, cancellationToken);
                break;
            case "Finalize":
                FinalizeAccount(account);
                break;
            default:
                throw new DeletionStepException("unknown_deletion_step");
        }
    }

    private static void DeletePersonalTables(DisposableAccount account)
    {
        foreach (var table in DeletionOrder.PersonalTables)
        {
            if (account.PersonalTables.Remove(table))
            {
                account.Operations.Add("delete:" + table);
            }
        }
    }

    private static async Task DeleteStorageAsync(
        DisposableAccount account,
        IUserStorageCleanup storage,
        CancellationToken cancellationToken)
    {
        var prefix = account.UserId + "/";
        var owned = account.StorageObjects.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        await storage.DeletePrefixAsync(account.UserId, owned, cancellationToken);
        account.StorageObjects.RemoveAll(path => owned.Contains(path, StringComparer.Ordinal));
        account.Operations.Add("storage");
    }

    private static void ApplyHeldRecords(DisposableAccount account, RetentionPolicy policy)
    {
        Apply("Medical conditions", account.Medical, policy);
        Apply("Billing", account.Billing, policy);
        Apply("Care relationships", account.ClinicLinks, policy);
        if (account.HasBlockingUserReference())
        {
            throw new DeletionStepException("blocking_retention_reference");
        }

        account.Operations.Add("retained");
    }

    private static void Apply(string category, List<HeldRecord> records, RetentionPolicy policy)
    {
        var disposition = policy.For(category);
        if (disposition == RetentionDisposition.RequiresApproval)
        {
            throw new DeletionStepException("retention_approval_required");
        }

        if (disposition == RetentionDisposition.Delete)
        {
            records.Clear();
            return;
        }

        if (disposition == RetentionDisposition.Anonymize)
        {
            if (!policy.AllowAnonymization)
            {
                throw new DeletionStepException("retention_schema_unapproved");
            }

            foreach (var record in records)
            {
                record.DirectIdentifier = null;
                record.UserId = null;
                record.RestrictedAccess = true;
            }

            return;
        }

        if (disposition == RetentionDisposition.RetainRestricted)
        {
            foreach (var record in records)
            {
                record.RestrictedAccess = true;
            }
        }
    }

    private static async Task DeleteAuthAsync(
        DisposableAccount account,
        IUserAuthCleanup auth,
        CancellationToken cancellationToken)
    {
        if (account.HasBlockingUserReference())
        {
            throw new DeletionStepException("blocking_retention_reference");
        }

        await auth.DeleteAsync(account.UserId, cancellationToken);
        account.AuthUserExists = false;
        account.Operations.Add("auth");
    }

    private static void FinalizeAccount(DisposableAccount account)
    {
        if (account.HasBlockingUserReference() || account.AuthUserExists)
        {
            throw new DeletionStepException("blocking_retention_reference");
        }

        account.ApplicationUserExists = false;
        account.AuditUserId = null;
        account.AuditRetained = true;
        account.Operations.Add("finalize");
    }
}
