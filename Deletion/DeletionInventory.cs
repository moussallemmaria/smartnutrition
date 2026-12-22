namespace SmartNutrition.Deletion;

public enum DeletionAction
{
    Delete,
    Anonymize,
    Retain,
    Unresolved
}

public sealed record DeletionInventoryItem(
    string Category,
    string Location,
    bool PersonalOrSensitive,
    DeletionAction ProposedAction,
    string Dependencies,
    string ApprovalNote,
    bool BlocksDeletion = false);

// FR-004 inventory. Activation is blocked only while any category stays Unresolved.
public static class DeletionInventory
{
    public static IReadOnlyList<string> ActivationBlockers =>
        Items.Where(item => item.ProposedAction == DeletionAction.Unresolved)
            .Select(item => item.Category)
            .ToArray();

    public static bool AllowsPermanentProcessing(bool featureFlagEnabled) =>
        featureFlagEnabled
        && ActivationBlockers.Count == 0
        && !DeletionRetention.Production.BlocksActivation;

    public static readonly IReadOnlyList<DeletionInventoryItem> Items =
    [
        new("Account", "public.Users", true, DeletionAction.Delete, "Removed last, after child rows. Request FK is ON DELETE SET NULL.", "Deleted when permanent processing runs."),
        new("Profile", "public.UserProfiles, UserAllergies, UserDietaryPreferences, UserCuisines, UserFoodDislikes, GoalChanges", true, DeletionAction.Delete, "UserID FK to Users. MedicalConditions are handled separately.", "Eligible personal data."),
        new("Nutrition plans and tracking", "Meal plans, plan days, slots, food, water, and activity logs, progress, assessments, favorites, grocery lists, conversations", true, DeletionAction.Delete, "Delete children before parent plans, then Users.", "Eligible personal data. FR-005 assessment rows are removed with the account."),
        new("Photos", "public body-assessment file rows and storage bucket nutrition-photos/{userId}/", true, DeletionAction.Delete, "Storage is outside PostgreSQL and needs a server credential.", "Deleted with the account. Backup copies follow the backup rule. Planned FR-006 consent columns BodyAssessments.AiConsentGrantedAt / AiConsentVersion (prepared, not applied) live on the assessment row and are deleted with it; no step changes."),
        new("Medical conditions", "public.MedicalConditions", true, DeletionAction.Anonymize, "UserID is cleared. The clinical row stays without the account link.", "Anonymize so a future Users delete is not blocked."),
        new("Billing", "public.Payments, Subscriptions, FeatureUsageEvents, ClinicPlatformFees", true, DeletionAction.Anonymize, "UserID and payment provider and reversal references are cleared, after any pending payment or reversal is resolved. Shared plan catalogs stay.", "Keep a minimized financial trail without the user link."),
        new("Care relationships", "public.Appointments, ClientAssignments", true, DeletionAction.Anonymize, "Appointment UserID is cleared. ClientAssignments for the user are removed. Clinics and dietitians stay.", "Clinic history stays without identifying the client account."),
        new("Professional audit", "public.DietitianClinicChanges (ChangedByUserID), public.DietitianAvailabilityChanges (ActorUserID)", true, DeletionAction.Retain, "FR-073 append-only histories. The actor FK to Users is ON DELETE RESTRICT and the rows are never updated or deleted, so an account recorded as an actor is not removed.", "Retain unchanged for audit integrity. Deletion stops with blocking_retention_reference before Auth or the Users row is touched.", BlocksDeletion: true),
        new("Notifications", "public.Notifications", false, DeletionAction.Delete, "UserID FK. Reminder text must not contain the email or health details.", "Deleted with the account."),
        new("Auth", "Supabase auth.users", true, DeletionAction.Delete, "Separate from PostgreSQL. Requires a server-only admin key.", "Removed after application data steps succeed."),
        new("Backups", "Supabase project backups", true, DeletionAction.Retain, "Not reachable from this API.", "Operator keeps the dashboard backup schedule. After restore, SubjectFingerprint blocks access until reconciled."),
        new("Audit", "public.AccountDeletionRequests with UserID null after the user row is removed", false, DeletionAction.Retain, "ON DELETE SET NULL keeps the row without the user id.", "Keep status and timestamps only.")
    ];
}
