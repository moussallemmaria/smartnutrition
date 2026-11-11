using SmartNutrition.Data;

namespace SmartNutrition.Deletion;

public static class DeletionRules
{
    // A later submission does not open a second request. The earliest one stands.
    public static AccountDeletionRequest KeepEarliest(
        IEnumerable<AccountDeletionRequest> existing,
        AccountDeletionRequest created)
    {
        return existing
            .OrderBy(request => request.RequestedAt)
            .ThenBy(request => request.DeletionRequestID)
            .FirstOrDefault() ?? created;
    }
}
