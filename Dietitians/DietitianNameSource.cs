using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Data;

namespace SmartNutrition.Dietitians;

/// <summary>
/// FR-060. Display names of verified dietitians. Regular users cannot read other users'
/// rows (users_select), so names come from public.dietitian_public_names
/// (Scripts/ApplyDietitianPublicNames.sql), which returns names of verified dietitians only.
/// </summary>
public interface IDietitianNameSource
{
    Task<IReadOnlyDictionary<Guid, string>> LoadAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<Guid> dietitianIds,
        CancellationToken cancellationToken);
}

public sealed class PostgresDietitianNameSource : IDietitianNameSource
{
    private readonly ILogger<PostgresDietitianNameSource> _logger;

    public PostgresDietitianNameSource(ILogger<PostgresDietitianNameSource> logger)
    {
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<Guid, string>> LoadAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<Guid> dietitianIds,
        CancellationToken cancellationToken)
    {
        if (dietitianIds.Count == 0 || !db.Database.IsNpgsql())
        {
            return new Dictionary<Guid, string>();
        }

        // A missing function must not abort the request's transaction: isolate it.
        var transaction = db.Database.CurrentTransaction;
        if (transaction is not null)
        {
            await transaction.CreateSavepointAsync("dietitian_names", cancellationToken);
        }

        try
        {
            // Interpolation makes the id list a single uuid[] parameter (no SQL text from input).
            var ids = dietitianIds.ToArray();
            var rows = await db.Database
                .SqlQuery<NameRow>($"SELECT \"DietitianID\", \"FullName\" FROM public.dietitian_public_names({ids})")
                .ToListAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.ReleaseSavepointAsync("dietitian_names", cancellationToken);
            }

            return rows
                .Where(row => !string.IsNullOrWhiteSpace(row.FullName))
                .GroupBy(row => row.DietitianID)
                .ToDictionary(group => group.Key, group => group.First().FullName!.Trim());
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedFunction)
        {
            if (transaction is not null)
            {
                await transaction.RollbackToSavepointAsync("dietitian_names", cancellationToken);
            }

            _logger.LogWarning(
                "Dietitian names are unavailable until Scripts/ApplyDietitianPublicNames.sql is applied.");
            return new Dictionary<Guid, string>();
        }
    }

    private sealed class NameRow
    {
        public Guid DietitianID { get; set; }
        public string? FullName { get; set; }
    }
}
