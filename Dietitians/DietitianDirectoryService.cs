using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Dietitians;

/// <summary>
/// FR-060 Dietitian Search and Profiles. Lists verified dietitians with specialty, languages,
/// price, clinic, online / in-person options and upcoming open availability, and filters
/// them. Reads only tables every signed-in user may read (Dietitians, DietitianLanguages,
/// DietitianAvailability, Clinics) through the user-scoped session; names come from
/// <see cref="IDietitianNameSource"/>. Prices are compared only in the same currency.
/// </summary>
public sealed class DietitianDirectoryService
{
    public const int AvailabilityWindowDays = 14;
    private const int MaxAvailableWithinDays = 60;
    private const int MaxProfileSlots = 20;

    private readonly IUserDatabase _database;
    private readonly ITrustedDatabase? _trusted;
    private readonly TimeProvider _clock;
    private readonly IDietitianNameSource _names;

    public DietitianDirectoryService(
        IUserDatabase database,
        TimeProvider clock,
        IDietitianNameSource names,
        ITrustedDatabase? trusted = null)
    {
        _database = database;
        _clock = clock;
        _names = names;
        _trusted = trusted;
    }

    public async Task<MealPlanResult<DietitianSearchResponse>> SearchAsync(
        Guid userId,
        DietitianSearchRequest request,
        CancellationToken cancellationToken)
    {
        if (request.MaxPrice is not null && string.IsNullOrWhiteSpace(request.Currency))
        {
            return MealPlanResult<DietitianSearchResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose a currency to filter by price. Prices are never converted between currencies.");
        }

        var mode = NormalizeMode(request.Mode);
        if (request.Mode is not null && mode is null)
        {
            return MealPlanResult<DietitianSearchResponse>.Fail(MealPlanOutcome.InvalidRequest, "Choose Online or In person.");
        }

        if (request.AvailableWithinDays is < 1 or > MaxAvailableWithinDays)
        {
            return MealPlanResult<DietitianSearchResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                $"Choose availability within 1 to {MaxAvailableWithinDays} days.");
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;
        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianSearchResponse>.Fail(gate.Value);
        }

        var directory = await LoadDirectoryAsync(db, null, _trusted, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        var now = _clock.GetUtcNow().UtcDateTime;
        var matches = directory.Entries.Where(entry => Matches(entry, request, mode, now)).ToList();
        var names = await _names.LoadAsync(db, matches.Select(entry => entry.Dietitian.DietitianID).ToList(), cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var summaries = matches
            .Select(entry => ToSummary(entry, names, now))
            .OrderBy(item => item.NextAvailableAt ?? DateTime.MaxValue)
            .ThenBy(item => item.Name ?? "~", StringComparer.OrdinalIgnoreCase)
            .ToList();

        var notes = new List<string>();
        if (directory.Entries.Count == 0)
        {
            notes.Add("No verified dietitians are available yet.");
        }
        else if (summaries.Count == 0)
        {
            notes.Add("No dietitians match these filters. Try removing a filter.");
        }

        if (summaries.Count > 0 && names.Count == 0)
        {
            notes.Add("Dietitian names are not available yet; profiles show their details.");
        }

        return MealPlanResult<DietitianSearchResponse>.Ok(new DietitianSearchResponse
        {
            Dietitians = summaries,
            TotalVerified = directory.Entries.Count,
            Filters = BuildFilters(directory),
            Notes = notes
        });
    }

    public async Task<MealPlanResult<DietitianProfileDto>> GetProfileAsync(
        Guid userId,
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;
        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianProfileDto>.Fail(gate.Value);
        }

        var directory = await LoadDirectoryAsync(db, dietitianId, _trusted, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        var entry = directory.Entries.SingleOrDefault();
        if (entry is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianProfileDto>.Fail(MealPlanOutcome.NotFound, "That dietitian was not found.");
        }

        var names = await _names.LoadAsync(db, [dietitianId], cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var now = _clock.GetUtcNow().UtcDateTime;
        var notes = new List<string>();
        if (entry.Dietitian.ConsultationPrice is null)
        {
            notes.Add("This dietitian has not published a consultation price yet.");
        }

        if (!entry.Dietitian.OffersOnline && !entry.Dietitian.OffersInPerson)
        {
            notes.Add("This dietitian has not said whether they offer online or in-person visits.");
        }

        var upcoming = EligibleUpcomingSlots(entry, now).Take(MaxProfileSlots).ToList();
        if (upcoming.Count == 0)
        {
            notes.Add($"No open times in the next {AvailabilityWindowDays} days.");
        }

        return MealPlanResult<DietitianProfileDto>.Ok(new DietitianProfileDto
        {
            Dietitian = ToSummary(entry, names, now),
            ClinicAddress = entry.Clinic?.Address,
            UpcomingAvailability = upcoming
                .Select(slot => new DietitianAvailabilityDto
                {
                    AvailabilityId = slot.AvailabilityID,
                    StartsAt = slot.StartsAt,
                    EndsAt = slot.EndsAt,
                    Mode = slot.Mode
                })
                .ToList(),
            Notes = notes
        });
    }

    private sealed record Entry(
        Dietitian Dietitian,
        IReadOnlyList<string> Languages,
        Clinic? Clinic,
        IReadOnlyList<DietitianAvailability> Availability,
        IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)> Blocking);

    private sealed record Directory(IReadOnlyList<Entry> Entries);

    private static async Task<Directory> LoadDirectoryAsync(
        ApplicationDbContext db,
        Guid? onlyDietitianId,
        ITrustedDatabase? trusted,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var dietitians = await db.Dietitians.AsNoTracking()
            .Where(item => item.VerificationStatus == "Verified")
            .Where(item => onlyDietitianId == null || item.DietitianID == onlyDietitianId)
            .ToListAsync(cancellationToken);
        var ids = dietitians.Select(item => item.DietitianID).ToList();
        if (ids.Count == 0)
        {
            return new Directory([]);
        }

        var languages = (await db.DietitianLanguages.AsNoTracking()
                .Where(item => ids.Contains(item.DietitianID))
                .ToListAsync(cancellationToken))
            .ToLookup(item => item.DietitianID, item => item.LanguageName);
        var clinicIds = dietitians.Where(item => item.ClinicID != null).Select(item => item.ClinicID!.Value).Distinct().ToList();
        var clinics = await db.Clinics.AsNoTracking()
            .Where(item => clinicIds.Contains(item.ClinicID))
            .ToDictionaryAsync(item => item.ClinicID, cancellationToken);
        var availability = (await db.DietitianAvailability.AsNoTracking()
                .Where(item => ids.Contains(item.DietitianID) && item.Status == "Open")
                .ToListAsync(cancellationToken))
            .ToLookup(item => item.DietitianID);
        var blockingByDietitian = await AvailabilityEligibility.LoadBlockingIntervalsByDietitianForEligibilityAsync(
            trusted, db, ids, nowUtc, cancellationToken);

        return new Directory(dietitians
            .Select(item => new Entry(
                item,
                languages[item.DietitianID].Where(name => !string.IsNullOrWhiteSpace(name)).OrderBy(name => name).ToList(),
                item.ClinicID is Guid clinicId ? clinics.GetValueOrDefault(clinicId) : null,
                availability[item.DietitianID].OrderBy(slot => slot.StartsAt).ToList(),
                blockingByDietitian.GetValueOrDefault(item.DietitianID)
                    ?? Array.Empty<(DateTime, DateTime)>()))
            .ToList());
    }

    private static bool Matches(Entry entry, DietitianSearchRequest request, string? mode, DateTime now)
    {
        var dietitian = entry.Dietitian;
        if (!string.IsNullOrWhiteSpace(request.Specialty)
            && (dietitian.Specialization is null
                || !dietitian.Specialization.Contains(request.Specialty.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(request.Language)
            && !entry.Languages.Any(name => string.Equals(name, request.Language.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (request.MaxPrice is decimal max
            && (dietitian.ConsultationPrice is not decimal price
                || price <= 0
                || !string.Equals(dietitian.ConsultationCurrency, request.Currency!.Trim(), StringComparison.OrdinalIgnoreCase)
                || price > max))
        {
            return false;
        }

        if (request.ClinicId is Guid clinic && dietitian.ClinicID != clinic)
        {
            return false;
        }

        if (mode == "Online" && !dietitian.OffersOnline)
        {
            return false;
        }

        if (mode == "InPerson" && !dietitian.OffersInPerson)
        {
            return false;
        }

        if (request.AvailableWithinDays is int days)
        {
            var until = now.AddDays(days);
            return EligibleUpcomingSlots(entry, now)
                .Any(slot => slot.StartsAt <= until && SlotFitsMode(slot, mode));
        }

        return true;
    }

    private static bool SlotFitsMode(DietitianAvailability slot, string? mode) =>
        AvailabilityEligibility.WindowSupportsMode(slot.Mode, mode);

    private static IEnumerable<DietitianAvailability> EligibleUpcomingSlots(Entry entry, DateTime now)
    {
        var until = now.AddDays(AvailabilityWindowDays);
        return entry.Availability.Where(slot =>
            slot.StartsAt >= now
            && slot.StartsAt <= until
            && AvailabilityEligibility.IsEligibleOpenWindow(
                slot.Status,
                slot.StartsAt,
                slot.EndsAt,
                now,
                entry.Blocking,
                slot.Mode));
    }

    private static DietitianSummaryDto ToSummary(Entry entry, IReadOnlyDictionary<Guid, string> names, DateTime now)
    {
        var upcoming = EligibleUpcomingSlots(entry, now).ToList();
        // FR-067: zero or negative is treated as no price, the same rule as browse and booking.
        var hasPrice = entry.Dietitian.ConsultationPrice is > 0 && !string.IsNullOrWhiteSpace(entry.Dietitian.ConsultationCurrency);
        return new DietitianSummaryDto
        {
            DietitianId = entry.Dietitian.DietitianID,
            Name = names.GetValueOrDefault(entry.Dietitian.DietitianID),
            Specialization = entry.Dietitian.Specialization,
            Languages = entry.Languages,
            ConsultationPrice = hasPrice ? entry.Dietitian.ConsultationPrice : null,
            ConsultationCurrency = hasPrice ? entry.Dietitian.ConsultationCurrency : null,
            ClinicId = entry.Clinic?.ClinicID,
            ClinicName = entry.Clinic?.ClinicName,
            OffersOnline = entry.Dietitian.OffersOnline,
            OffersInPerson = entry.Dietitian.OffersInPerson,
            NextAvailableAt = upcoming.FirstOrDefault()?.StartsAt,
            OpenSlotsNextTwoWeeks = upcoming.Count
        };
    }

    private static DietitianFiltersDto BuildFilters(Directory directory) => new()
    {
        Specialties = directory.Entries
            .Select(entry => entry.Dietitian.Specialization?.Trim())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value)
            .ToList(),
        Languages = directory.Entries
            .SelectMany(entry => entry.Languages)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value)
            .ToList(),
        Currencies = directory.Entries
            .Select(entry => entry.Dietitian.ConsultationCurrency?.Trim())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.ToUpperInvariant())
            .Distinct()
            .OrderBy(value => value)
            .ToList(),
        Clinics = directory.Entries
            .Where(entry => entry.Clinic is not null)
            .GroupBy(entry => entry.Clinic!.ClinicID)
            .Select(group => new DietitianClinicOption { ClinicId = group.Key, Name = group.First().Clinic!.ClinicName })
            .OrderBy(item => item.Name)
            .ToList()
    };

    private static string? NormalizeMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "online" => "Online",
        "inperson" or "in-person" or "in person" => "InPerson",
        _ => null
    };

    private static async Task<MealPlanOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => user.Role)
            .FirstOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return MealPlanOutcome.NotFound;
        }

        return string.Equals(role, "User", StringComparison.Ordinal) ? null : MealPlanOutcome.NotRegularUser;
    }
}
