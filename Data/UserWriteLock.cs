using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

/// <summary>
/// NFR-006. One user's plan generation, water completion and step sync run one after another, across every API
/// instance that shares the database. Take it first in the transaction, before anything is read: a request that
/// waited then sees what the previous one saved.
/// </summary>
public static class UserWriteLock
{
    /// <summary>Held until the transaction ends. No effect on the in-memory provider used by unit tests.</summary>
    public static async Task AcquireAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        var key = "smartnutrition.user-writes:" + userId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
            cancellationToken);
    }
}
