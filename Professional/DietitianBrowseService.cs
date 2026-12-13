using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-060 Dietitian Search and Profiles. Regular Users browse verified public profiles only.
/// Selection is not persisted here — the mobile client keeps a temporary UI selection.
/// </summary>
public sealed class DietitianBrowseService
{
    // 0 = unknown, 1 = Scripts/ProposedVerifiedDietitianPublicNames.sql installed, -1 = missing.
    private static int _publicNameProjectionState;

    private readonly IUserDatabase _database;
    private readonly ITrustedDatabase? _trusted;
    private readonly TimeProvider _clock;

    public DietitianBrowseService(
        IUserDatabase database,
        TimeProvider clock,
        ITrustedDatabase? trusted = null)
    {
        _database = database;
        _clock = clock;
        _trusted = trusted;
    }

    public async Task<MealPlanResult<DietitianListResponse>> ListAsync(
        Guid userId,
        DietitianBrowseQuery? query,
        CancellationToken cancellationToken)
    {
        query ??= new DietitianBrowseQuery();
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianListResponse>.Fail(gate.Value);
        }

        if (query.MaxPrice is < 0)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianListResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Max price cannot be negative.");
        }

        var currencyFilter = NormalizeCurrency(query.Currency);
        if (query.Currency is not null && currencyFilter is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianListResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Currency must be a three-letter ISO code when provided.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var verified = DomainRules.VerificationStatuses.All
            .First(status => string.Equals(status, "Verified", StringComparison.Ordinal));

        var dietitians = await db.Dietitians.AsNoTracking()
            .Where(item => item.VerificationStatus == verified)
            .ToListAsync(cancellationToken);

        var dietitianIds = dietitians.Select(item => item.DietitianID).ToList();
        var names = await LoadPublicNamesAsync(db, dietitianIds, cancellationToken);
        var languages = await LoadLanguagesAsync(db, dietitianIds, cancellationToken);
        var clinics = await LoadClinicsAsync(db, dietitians, cancellationToken);
        var blockingByDietitian = await AvailabilityEligibility.LoadBlockingIntervalsByDietitianForEligibilityAsync(
            _trusted, db, dietitianIds, nowUtc, cancellationToken);
        var availability = await LoadEligibleOpenAvailabilityAsync(
            db, dietitianIds, nowUtc, blockingByDietitian, cancellationToken);

        var items = new List<DietitianSummaryResponse>();
        foreach (var dietitian in dietitians.OrderBy(item => names.GetValueOrDefault(item.DietitianID) ?? item.Specialization ?? "")
                     .ThenBy(item => item.DietitianID))
        {
            var langs = languages.GetValueOrDefault(dietitian.DietitianID) ?? [];
            Clinic? clinic = null;
            if (dietitian.ClinicID is Guid clinicId)
            {
                clinics.TryGetValue(clinicId, out clinic);
            }

            var windows = availability.GetValueOrDefault(dietitian.DietitianID) ?? [];
            var next = windows.Count > 0 ? windows[0].StartsAt : (DateTimeOffset?)null;
            var price = PublicPrice(dietitian.ConsultationPrice, dietitian.ConsultationCurrency);

            var summary = new DietitianSummaryResponse
            {
                DietitianId = dietitian.DietitianID,
                FullName = names.GetValueOrDefault(dietitian.DietitianID),
                Specialization = EmptyToNull(dietitian.Specialization),
                Languages = langs,
                ConsultationPrice = price.Price,
                ConsultationCurrency = price.Currency,
                OffersOnline = dietitian.OffersOnline,
                OffersInPerson = dietitian.OffersInPerson,
                ClinicId = clinic?.ClinicID,
                ClinicName = clinic?.ClinicName,
                ClinicAddress = EmptyToNull(clinic?.Address),
                HasOpenAvailability = windows.Count > 0,
                NextAvailableAt = next,
            };

            if (!MatchesFilters(summary, dietitian, query, currencyFilter))
            {
                continue;
            }

            items.Add(summary);
        }

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianListResponse>.Ok(new DietitianListResponse
        {
            Items = items,
            TotalVerified = dietitians.Count,
        });
    }

    public async Task<MealPlanResult<DietitianProfileResponse>> GetAsync(
        Guid userId,
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        if (dietitianId == Guid.Empty)
        {
            return MealPlanResult<DietitianProfileResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A dietitian id is required.");
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianProfileResponse>.Fail(gate.Value);
        }

        var verified = DomainRules.VerificationStatuses.All
            .First(status => string.Equals(status, "Verified", StringComparison.Ordinal));
        var dietitian = await db.Dietitians.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.DietitianID == dietitianId && item.VerificationStatus == verified,
                cancellationToken);
        if (dietitian is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianProfileResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That dietitian profile is not available.");
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var names = await LoadPublicNamesAsync(db, [dietitianId], cancellationToken);
        var languages = await LoadLanguagesAsync(db, [dietitianId], cancellationToken);
        var clinics = await LoadClinicsAsync(db, [dietitian], cancellationToken);
        var blockingByDietitian = await AvailabilityEligibility.LoadBlockingIntervalsByDietitianForEligibilityAsync(
            _trusted, db, [dietitianId], nowUtc, cancellationToken);
        var windows = await LoadEligibleOpenAvailabilityAsync(
            db, [dietitianId], nowUtc, blockingByDietitian, cancellationToken);
        Clinic? clinic = null;
        if (dietitian.ClinicID is Guid clinicId)
        {
            clinics.TryGetValue(clinicId, out clinic);
        }

        var price = PublicPrice(dietitian.ConsultationPrice, dietitian.ConsultationCurrency);
        var upcoming = (windows.GetValueOrDefault(dietitianId) ?? [])
            .Where(window => window.StartsAt.UtcDateTime >= nowUtc)
            .Take(12)
            .Select(window => new DietitianAvailabilityWindowResponse
            {
                StartsAt = window.StartsAt,
                EndsAt = window.EndsAt,
                Mode = window.Mode,
            })
            .ToList();

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianProfileResponse>.Ok(new DietitianProfileResponse
        {
            DietitianId = dietitian.DietitianID,
            FullName = names.GetValueOrDefault(dietitianId),
            Specialization = EmptyToNull(dietitian.Specialization),
            VerificationStatus = dietitian.VerificationStatus,
            Languages = languages.GetValueOrDefault(dietitianId) ?? [],
            ConsultationPrice = price.Price,
            ConsultationCurrency = price.Currency,
            OffersOnline = dietitian.OffersOnline,
            OffersInPerson = dietitian.OffersInPerson,
            ClinicId = clinic?.ClinicID,
            ClinicName = clinic?.ClinicName,
            ClinicAddress = EmptyToNull(clinic?.Address),
            UpcomingAvailability = upcoming,
        });
    }

    private static bool MatchesFilters(
        DietitianSummaryResponse summary,
        Dietitian dietitian,
        DietitianBrowseQuery query,
        string? currencyFilter)
    {
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var q = query.Q.Trim();
            var haystack = string.Join(
                ' ',
                summary.FullName,
                summary.Specialization,
                summary.ClinicName,
                string.Join(' ', summary.Languages));
            if (haystack.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Specialty))
        {
            if (summary.Specialization is null
                || summary.Specialization.IndexOf(query.Specialty.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Language))
        {
            var language = query.Language.Trim();
            if (!summary.Languages.Any(item =>
                    string.Equals(item, language, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Clinic))
        {
            var clinic = query.Clinic.Trim();
            if (Guid.TryParse(clinic, out var clinicId))
            {
                if (summary.ClinicId != clinicId)
                {
                    return false;
                }
            }
            else if (summary.ClinicName is null
                     || summary.ClinicName.IndexOf(clinic, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        if (query.OffersOnline is bool online && dietitian.OffersOnline != online)
        {
            return false;
        }

        if (query.OffersInPerson is bool inPerson && dietitian.OffersInPerson != inPerson)
        {
            return false;
        }

        if (query.HasOpenAvailability is true && !summary.HasOpenAvailability)
        {
            return false;
        }

        if (query.HasOpenAvailability is false && summary.HasOpenAvailability)
        {
            return false;
        }

        if (query.MaxPrice is decimal maxPrice)
        {
            if (summary.ConsultationPrice is null || summary.ConsultationCurrency is null)
            {
                return false;
            }

            if (currencyFilter is not null
                && !string.Equals(summary.ConsultationCurrency, currencyFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (summary.ConsultationPrice > maxPrice)
            {
                return false;
            }
        }
        else if (currencyFilter is not null)
        {
            if (!string.Equals(summary.ConsultationCurrency, currencyFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<Dictionary<Guid, string>> LoadPublicNamesAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid> dietitianIds,
        CancellationToken cancellationToken)
    {
        if (dietitianIds.Count == 0)
        {
            return [];
        }

        // Prefer the SECURITY DEFINER projection (ProposedVerifiedDietitianPublicNames.sql).
        // It returns only DietitianID + FullName for verified dietitians and does not open Users.
        if (db.Database.IsNpgsql() && Volatile.Read(ref _publicNameProjectionState) >= 0)
        {
            try
            {
                var ids = dietitianIds.ToArray();
                var projected = await db.Database
                    .SqlQueryRaw<DietitianPublicNameRow>(
                        """
                        SELECT dietitian_id AS "DietitianId", full_name AS "FullName"
                        FROM public.list_verified_dietitian_public_names()
                        WHERE dietitian_id = ANY({0})
                        """,
                        ids)
                    .ToListAsync(cancellationToken);
                Volatile.Write(ref _publicNameProjectionState, 1);
                return projected.ToDictionary(row => row.DietitianId, row => row.FullName);
            }
            catch (PostgresException exception) when (exception.SqlState is "42883" or "42P01")
            {
                Volatile.Write(ref _publicNameProjectionState, -1);
            }
        }

        // Fallback: FullName only, Dietitian role only. Email is never selected.
        // Works for InMemory fixtures and hosts where Users RLS is not yet restrictive.
        // After proposed users_select RLS is applied, this path cannot see other names —
        // install Scripts/ProposedVerifiedDietitianPublicNames.sql instead of weakening Users RLS.
        return await db.Users.AsNoTracking()
            .Where(user => dietitianIds.Contains(user.UserID)
                && user.Role == DomainRules.Roles.Dietitian)
            .Select(user => new { user.UserID, user.FullName })
            .ToDictionaryAsync(user => user.UserID, user => user.FullName, cancellationToken);
    }

    private sealed class DietitianPublicNameRow
    {
        public Guid DietitianId { get; init; }
        public string FullName { get; init; } = string.Empty;
    }

    private static async Task<Dictionary<Guid, IReadOnlyList<string>>> LoadLanguagesAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid> dietitianIds,
        CancellationToken cancellationToken)
    {
        if (dietitianIds.Count == 0)
        {
            return [];
        }

        var rows = await db.DietitianLanguages.AsNoTracking()
            .Where(item => dietitianIds.Contains(item.DietitianID))
            .OrderBy(item => item.LanguageName)
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(item => item.DietitianID)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.Select(item => item.LanguageName).ToList());
    }

    private static async Task<Dictionary<Guid, Clinic>> LoadClinicsAsync(
        ApplicationDbContext db,
        IReadOnlyList<Dietitian> dietitians,
        CancellationToken cancellationToken)
    {
        var clinicIds = dietitians
            .Where(item => item.ClinicID is not null)
            .Select(item => item.ClinicID!.Value)
            .Distinct()
            .ToList();
        if (clinicIds.Count == 0)
        {
            return [];
        }

        return await db.Clinics.AsNoTracking()
            .Where(clinic => clinicIds.Contains(clinic.ClinicID))
            .ToDictionaryAsync(clinic => clinic.ClinicID, cancellationToken);
    }

    private static async Task<Dictionary<Guid, IReadOnlyList<(DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Mode)>>>
        LoadEligibleOpenAvailabilityAsync(
            ApplicationDbContext db,
            IReadOnlyList<Guid> dietitianIds,
            DateTime nowUtc,
            IReadOnlyDictionary<Guid, IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>> blockingByDietitian,
            CancellationToken cancellationToken)
    {
        if (dietitianIds.Count == 0)
        {
            return [];
        }

        var open = DomainRules.AvailabilityStatuses.All
            .First(status => string.Equals(status, "Open", StringComparison.Ordinal));
        var rows = await db.DietitianAvailability.AsNoTracking()
            .Where(item => dietitianIds.Contains(item.DietitianID)
                && item.Status == open
                && item.EndsAt > nowUtc)
            .OrderBy(item => item.StartsAt)
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(item => item.DietitianID)
            .ToDictionary(
                group => group.Key,
                group =>
                {
                    var blocking = blockingByDietitian.GetValueOrDefault(group.Key)
                        ?? Array.Empty<(DateTime, DateTime)>();
                    return (IReadOnlyList<(DateTimeOffset, DateTimeOffset, string)>)group
                        .Where(item => AvailabilityEligibility.IsEligibleOpenWindow(
                            item.Status,
                            item.StartsAt,
                            item.EndsAt,
                            nowUtc,
                            blocking,
                            item.Mode))
                        .Select(item => (
                            new DateTimeOffset(DateTime.SpecifyKind(item.StartsAt, DateTimeKind.Utc)),
                            new DateTimeOffset(DateTime.SpecifyKind(item.EndsAt, DateTimeKind.Utc)),
                            item.Mode))
                        .ToList();
                });
    }

    // FR-067: a missing, zero or negative price, or a missing currency, is shown as no price.
    private static (decimal? Price, string? Currency) PublicPrice(decimal? price, string? currency)
    {
        if (price is null || price <= 0 || string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3)
        {
            return (null, null);
        }

        return (price, currency.Trim().ToUpperInvariant());
    }

    private static string? NormalizeCurrency(string? currency)
    {
        if (string.IsNullOrWhiteSpace(currency))
        {
            return null;
        }

        var trimmed = currency.Trim();
        return trimmed.Length == 3 ? trimmed.ToUpperInvariant() : null;
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static async Task<MealPlanOutcome?> EnsureRegularUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotRegularUser;
        }

        return null;
    }
}
