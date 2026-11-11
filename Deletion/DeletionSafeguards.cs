namespace SmartNutrition.Deletion;

// A missing application user cannot read protected data. Processing and Completed
// also reject access. Pending still allows the 30-day window. This check is not
// registered on the request pipeline: the Status column is not on the shared
// database until the lifecycle migration is applied.
public static class DeletedAccountAccess
{
    public static bool AllowsProtectedData(bool applicationUserExists, string? deletionStatus)
    {
        if (!applicationUserExists)
        {
            return false;
        }

        return !string.Equals(deletionStatus, Data.DeletionRequestStatuses.Processing, StringComparison.Ordinal)
            && !string.Equals(deletionStatus, Data.DeletionRequestStatuses.Completed, StringComparison.Ordinal);
    }
}

// Backup bytes are outside this API. A restored account with a completed request
// stays inaccessible. This does not claim an existing backup was edited.
public static class BackupReconciliation
{
    public const bool IndividualRecordsVerifiedRemoved = false;

    public static bool MayExposeRestoredAccount(bool deletionCompleted) => !deletionCompleted;
}
