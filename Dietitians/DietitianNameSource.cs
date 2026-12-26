using Microsoft.EntityFrameworkCore;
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

        // A missing function would abort the request's transaction, so look for it first (NFR-002: one trip instead of
        // a savepoint around the call).
        var installed = await db.Database
            .SqlQuery<bool>($"SELECT to_regprocedure('public.dietitian_public_names(uuid[])') IS NOT NULL AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (!installed)
        {
            _logger.LogWarning(
                "Dietitian names are unavailable until Scripts/ApplyDietitianPublicNames.sql is applied.");
            return new Dictionary<Guid, string>();
        }

        // Interpolation makes the id list a single uuid[] parameter (no SQL text from input).
        var ids = dietitianIds.ToArray();
        var rows = await db.Database
            .SqlQuery<NameRow>($"SELECT \"DietitianID\", \"FullName\" FROM public.dietitian_public_names({ids})")
            .ToListAsync(cancellationToken);
        return rows
            .Where(row => !string.IsNullOrWhiteSpace(row.FullName))
            .GroupBy(row => row.DietitianID)
            .ToDictionary(group => group.Key, group => group.First().FullName!.Trim());
    }

    private sealed class NameRow
    {
        public Guid DietitianID { get; set; }
        public string? FullName { get; set; }
    }
}
