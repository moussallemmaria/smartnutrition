using SmartNutrition.Data;

namespace SmartNutrition.Deletion;

public static class DeletionPolicy
{
    // Team-approved FR-004 waiting period (SRS FR-004 / BR-029).
    public const int WaitingDays = 30;
    public const int ReminderLeadDays = 7;
    public static readonly TimeSpan ReauthenticationWindow = TimeSpan.FromMinutes(5);

    public const string ReminderMessage =
        "Your account deletion is scheduled in 7 days. You can cancel it from your profile until processing starts.";

    public static readonly string[] ProcessingSteps =
        ["PersonalData", "Storage", "RetainedRecords", "AuthAccount", "Finalize"];

    public static DateTime ScheduleDeletion(DateTime requestedAtUtc) =>
        DateTime.SpecifyKind(requestedAtUtc, DateTimeKind.Utc).AddDays(WaitingDays);

    public static bool IsRecentSignIn(DateTimeOffset? issuedAt, DateTimeOffset now)
    {
        if (issuedAt is null)
        {
            return false;
        }

        var age = now - issuedAt.Value;
        return age >= TimeSpan.Zero && age <= ReauthenticationWindow;
    }

    public static bool CanCancel(string status) =>
        string.Equals(status, DeletionRequestStatuses.Pending, StringComparison.Ordinal)
        || string.Equals(status, DeletionRequestStatuses.Unreviewed, StringComparison.Ordinal);

    // Marks the row Cancelled. A legacy Unreviewed row keeps its empty schedule
    // and stays ineligible for the processor.
    public static bool TryCancel(AccountDeletionRequest request, DateTime cancelledAtUtc)
    {
        if (!CanCancel(request.Status))
        {
            return false;
        }

        request.Status = DeletionRequestStatuses.Cancelled;
        request.CancelledAt = DateTime.SpecifyKind(cancelledAtUtc, DateTimeKind.Utc);
        return true;
    }

    public static AccountDeletionRequest? SelectCancellable(
        IEnumerable<AccountDeletionRequest> requests,
        Guid userId) =>
        requests
            .Where(request => request.UserID == userId && CanCancel(request.Status))
            .OrderBy(request => request.RequestedAt)
            .FirstOrDefault();

    public static bool IsActive(string status) =>
        DeletionRequestStatuses.Active.Contains(status, StringComparer.Ordinal);

    public static bool IsDueForProcessing(
        string status,
        bool reviewedForProcessing,
        DateTime? scheduledDeletionAtUtc,
        DateTimeOffset now,
        bool permanentProcessingEnabled)
    {
        if (!permanentProcessingEnabled || !reviewedForProcessing)
        {
            return false;
        }

        if (!string.Equals(status, DeletionRequestStatuses.Pending, StringComparison.Ordinal))
        {
            return false;
        }

        return scheduledDeletionAtUtc is not null
            && scheduledDeletionAtUtc.Value <= now.UtcDateTime;
    }

    public static bool IsReminderDue(
        string status,
        bool reviewedForProcessing,
        DateTime? scheduledDeletionAtUtc,
        DateTime? reminderSentAtUtc,
        DateTimeOffset now)
    {
        if (!reviewedForProcessing || reminderSentAtUtc is not null)
        {
            return false;
        }

        if (!string.Equals(status, DeletionRequestStatuses.Pending, StringComparison.Ordinal)
            || scheduledDeletionAtUtc is null)
        {
            return false;
        }

        var remindAt = scheduledDeletionAtUtc.Value.AddDays(-ReminderLeadDays);
        return now.UtcDateTime >= remindAt && now.UtcDateTime < scheduledDeletionAtUtc.Value;
    }

    public static string? NextStep(string? completedCheckpoint)
    {
        if (string.IsNullOrEmpty(completedCheckpoint))
        {
            return ProcessingSteps[0];
        }

        var index = Array.IndexOf(ProcessingSteps, completedCheckpoint);
        if (index < 0 || index + 1 >= ProcessingSteps.Length)
        {
            return null;
        }

        return ProcessingSteps[index + 1];
    }
}
