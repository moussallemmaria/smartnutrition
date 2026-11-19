using SmartNutrition.Data;

namespace SmartNutrition.Billing;

/// <summary>
/// Loads <see cref="PlanAccess"/> for a user, including the Development-only Premium
/// override when configured. Production callers always get normal subscription resolution.
/// </summary>
public interface IPlanAccessLoader
{
    Task<PlanAccess> LoadAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken);
}
