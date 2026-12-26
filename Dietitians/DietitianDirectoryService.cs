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
        var directory = await LoadDirectoryAsync(db, userId, null, cancellationToken);
        if (directory.Gate is { } gate)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianSearchResponse>.Fail(gate);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var matches = directory.Entries.Where(entry => Matches(entry, request, mode, now)).ToList();
        var names = matches
            .Where(entry => directory.Names.ContainsKey(entry.Dietitian.DietitianID))
            .ToDictionary(entry => entry.Dietitian.DietitianID, entry => directory.Names[entry.Dietitian.DietitianID]);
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
        var directory = await LoadDirectoryAsync(db, userId, dietitianId, cancellationToken);
        if (directory.Gate is { } gate)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianProfileDto>.Fail(gate);
        }

        var entry = directory.Entries.SingleOrDefault();
        if (entry is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianProfileDto>.Fail(MealPlanOutcome.NotFound, "That dietitian was not found.");
        }

        var names = directory.Names;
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

    private sealed record Directory(
        IReadOnlyList<Entry> Entries,
        IReadOnlyDictionary<Guid, string> Names,
        MealPlanOutcome? Gate = null);

    // NFR-002: every statement is a network round trip. The caller's role and the public rows travel in one message;
    // the names and the blocking appointments, which use different connections, are then read at the same time.
    private async Task<Directory> LoadDirectoryAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid? onlyDietitianId,
        CancellationToken cancellationToken)
    {
        var verified = db.Dietitians.AsNoTracking()
            .Where(item => item.VerificationStatus == "Verified")
            .Where(item => onlyDietitianId == null || item.DietitianID == onlyDietitianId);
        var batch = new QueryBatch(db);
        var roleRead = batch.Add(
            db.Users.AsNoTracking().Where(user => user.UserID == userId).Select(user => user.Role),
            row => row.GetString(0));
        var dietitiansRead = batch.Add(verified);
        var languagesRead = batch.Add(db.DietitianLanguages.AsNoTracking()
            .Where(item => verified.Any(dietitian => dietitian.DietitianID == item.DietitianID)));
        var clinicsRead = batch.Add(db.Clinics.AsNoTracking()
            .Where(item => verified.Any(dietitian => dietitian.ClinicID == item.ClinicID)));
        var availabilityRead = batch.Add(db.DietitianAvailability.AsNoTracking()
            .Where(item => item.Status == "Open"
                && verified.Any(dietitian => dietitian.DietitianID == item.DietitianID)));
        await batch.ExecuteAsync(cancellationToken);

        var noNames = new Dictionary<Guid, string>();
        if (GateFor(roleRead.Rows.SingleOrDefault()) is { } gate)
        {
            return new Directory([], noNames, gate);
        }

        var dietitians = dietitiansRead.Rows;
        var ids = dietitians.Select(item => item.DietitianID).ToList();
        if (ids.Count == 0)
        {
            return new Directory([], noNames);
        }

        var languages = languagesRead.Rows.ToLookup(item => item.DietitianID, item => item.LanguageName);
        var clinics = clinicsRead.Rows.ToDictionary(item => item.ClinicID);
        var availability = availabilityRead.Rows.ToLookup(item => item.DietitianID);
        var (blockingByDietitian, names) = await AvailabilityEligibility.LoadBlockingWithAsync(
            _trusted,
            db,
            ids,
            _clock.GetUtcNow().UtcDateTime,
            () => _names.LoadAsync(db, ids, cancellationToken),
            cancellationToken);

        return new Directory(dietitians
            .Select(item => new Entry(
                item,
                languages[item.DietitianID].Where(name => !string.IsNullOrWhiteSpace(name)).OrderBy(name => name).ToList(),
                item.ClinicID is Guid clinicId ? clinics.GetValueOrDefault(clinicId) : null,
                availability[item.DietitianID].OrderBy(slot => slot.StartsAt).ToList(),
                blockingByDietitian.GetValueOrDefault(item.DietitianID)
                    ?? Array.Empty<(DateTime, DateTime)>()))
            .ToList(), names);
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

    private static MealPlanOutcome? GateFor(string? role)
    {
        if (role is null)
        {
            return MealPlanOutcome.NotFound;
        }

        return string.Equals(role, "User", StringComparison.Ordinal) ? null : MealPlanOutcome.NotRegularUser;
    }
}
