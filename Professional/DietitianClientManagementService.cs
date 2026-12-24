using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-061 Dietitian Client Management. Authenticated Dietitian accounts only.
/// Every client read is gated by an Active ClientAssignment for that dietitian.
/// Nested nutrition/plan/appointment/progress rows are additionally filtered to the
/// authorized client (and appointments also to this dietitian). Never returns email.
/// NFR-005: profile details come from the trusted login, limited to the six fields shown to the dietitian; under
/// RLS a dietitian cannot read UserProfiles directly.
/// Assignment create requires an existing Booked/Completed appointment (domain/RLS rule).
/// </summary>
public sealed class DietitianClientManagementService
{
    // 0 = unknown, 1 = Scripts/ProposedAssignedClientPublicNames.sql installed, -1 = missing.
    private static int _publicNameProjectionState;

    private readonly IUserDatabase _database;
    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public DietitianClientManagementService(IUserDatabase database, ITrustedDatabase trusted, TimeProvider clock)
    {
        _database = database;
        _trusted = trusted;
        _clock = clock;
    }

    public async Task<MealPlanResult<DietitianClientListResponse>> ListAsync(
        Guid dietitianId,
        DietitianClientListQuery? query,
        CancellationToken cancellationToken)
    {
        query ??= new DietitianClientListQuery();
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientListResponse>.Fail(gate.Value);
        }

        var active = ActiveStatus();
        var assignments = await db.ClientAssignments.AsNoTracking()
            .Where(item => item.DietitianID == dietitianId && item.Status == active)
            .OrderByDescending(item => item.AssignedAt)
            .ToListAsync(cancellationToken);

        var clientIds = assignments.Select(item => item.UserID).ToList();
        var profiles = await LoadProfilesAsync(db, dietitianId, clientIds, cancellationToken);
        var names = await LoadDisplayNamesAsync(db, clientIds, cancellationToken);

        var search = NormalizeSearch(query.Q);
        var items = new List<DietitianClientSummaryResponse>();
        foreach (var assignment in assignments)
        {
            profiles.TryGetValue(assignment.UserID, out var profile);
            var displayName = DisplayNameFor(assignment.UserID, names);
            if (search is not null && !MatchesSearch(search, displayName, profile))
            {
                continue;
            }

            items.Add(new DietitianClientSummaryResponse
            {
                ClientId = assignment.UserID,
                DisplayName = displayName,
                AssignmentStatus = assignment.Status,
                AssignedAt = ToOffset(assignment.AssignedAt),
                Goal = EmptyToNull(profile?.Goal),
                ActivityLevel = EmptyToNull(profile?.ActivityLevel),
            });
        }

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianClientListResponse>.Ok(
            new DietitianClientListResponse { Items = items });
    }

    public async Task<MealPlanResult<DietitianClientDetailResponse>> GetAsync(
        Guid dietitianId,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientDetailResponse>.Fail(gate.Value);
        }

        var assignment = await FindActiveAssignmentAsync(db, dietitianId, clientId, cancellationToken);
        if (assignment is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientDetailResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That client is not assigned to you.");
        }

        var profiles = await LoadProfilesAsync(db, dietitianId, [clientId], cancellationToken);
        profiles.TryGetValue(clientId, out var profile);
        var names = await LoadDisplayNamesAsync(db, [clientId], cancellationToken);
        var allergies = await LoadAllergyNamesAsync(db, clientId, cancellationToken);
        var preferences = await LoadPreferenceNamesAsync(db, clientId, cancellationToken);
        var cuisines = await LoadCuisineNamesAsync(db, clientId, cancellationToken);

        var overview = new DietitianClientOverviewResponse
        {
            ClientId = clientId,
            DisplayName = DisplayNameFor(clientId, names),
            AssignmentStatus = assignment.Status,
            AssignedAt = ToOffset(assignment.AssignedAt),
            Goal = EmptyToNull(profile?.Goal),
            ActivityLevel = EmptyToNull(profile?.ActivityLevel),
            Gender = EmptyToNull(profile?.Gender),
            HeightCm = profile?.HeightCm,
            WeightKg = profile?.WeightKg,
            PreferredMealsPerDay = profile?.PreferredMealsPerDay,
            Allergies = allergies,
            DietaryPreferences = preferences,
            Cuisines = cuisines,
        };

        var assessmentRows = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == clientId)
            .OrderByDescending(item => item.AssessedAt)
            .Take(20)
            .ToListAsync(cancellationToken);
        var assessments = assessmentRows.Select(item => new DietitianClientAssessmentSummaryResponse
        {
            AssessmentId = item.AssessmentID,
            AssessedAt = ToOffset(item.AssessedAt),
            CalorieTarget = item.CalorieTarget,
            ProteinTargetG = item.ProteinTargetG,
            CarbTargetG = item.CarbTargetG,
            FatTargetG = item.FatTargetG,
            WaterTargetMl = item.WaterTargetMl,
            NutritionalDirection = item.NutritionalDirection,
        }).ToList();

        var planRows = await db.MealPlans.AsNoTracking()
            .Where(item => item.UserID == clientId)
            .OrderByDescending(item => item.StartDate)
            .Take(20)
            .ToListAsync(cancellationToken);
        var plans = planRows.Select(item => new DietitianClientPlanSummaryResponse
        {
            PlanId = item.PlanID,
            StartDate = item.StartDate,
            EndDate = item.EndDate,
            Status = item.Status,
            AdaptationLevel = item.AdaptationLevel,
        }).ToList();

        var appointmentRows = await db.Appointments.AsNoTracking()
            .Where(item => item.DietitianID == dietitianId && item.UserID == clientId)
            .OrderByDescending(item => item.StartsAt)
            .Take(50)
            .ToListAsync(cancellationToken);
        var appointments = appointmentRows.Select(item => new DietitianClientAppointmentSummaryResponse
        {
            AppointmentId = item.AppointmentID,
            StartsAt = ToOffset(item.StartsAt),
            EndsAt = ToOffset(item.EndsAt),
            Mode = item.Mode,
            Status = item.Status,
        }).ToList();

        var progressRows = await db.ProgressRecords.AsNoTracking()
            .Where(item => item.UserID == clientId)
            .OrderByDescending(item => item.RecordedOn)
            .Take(30)
            .ToListAsync(cancellationToken);
        var progress = progressRows.Select(item => new DietitianClientProgressSummaryResponse
        {
            ProgressId = item.ProgressID,
            RecordedOn = item.RecordedOn,
            WeightKg = item.WeightKg,
            Notes = item.Notes,
        }).ToList();

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianClientDetailResponse>.Ok(new DietitianClientDetailResponse
        {
            Overview = overview,
            Assessments = assessments,
            Plans = plans,
            Appointments = appointments,
            Progress = progress,
        });
    }

    /// <summary>
    /// Clients with Booked/Completed appointments for this dietitian who are not yet Active.
    /// Does not invent appointments — only surfaces existing care relationships.
    /// </summary>
    public async Task<MealPlanResult<DietitianAssignableClientListResponse>> ListAssignableAsync(
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAssignableClientListResponse>.Fail(gate.Value);
        }

        var careStatuses = new[] { "Booked", "Completed" };
        var active = ActiveStatus();
        var activeClientIds = await db.ClientAssignments.AsNoTracking()
            .Where(item => item.DietitianID == dietitianId && item.Status == active)
            .Select(item => item.UserID)
            .ToListAsync(cancellationToken);

        var careRows = await db.Appointments.AsNoTracking()
            .Where(item =>
                item.DietitianID == dietitianId
                && item.UserID != null
                && careStatuses.Contains(item.Status))
            .OrderByDescending(item => item.StartsAt)
            .ToListAsync(cancellationToken);

        var latestByClient = new Dictionary<Guid, Appointment>();
        foreach (var row in careRows)
        {
            var clientId = row.UserID!.Value;
            if (activeClientIds.Contains(clientId))
            {
                continue;
            }

            if (!latestByClient.ContainsKey(clientId))
            {
                latestByClient[clientId] = row;
            }
        }

        var clientIds = latestByClient.Keys.ToList();
        var names = await LoadDisplayNamesAsync(db, clientIds, cancellationToken);
        var items = latestByClient
            .OrderByDescending(pair => pair.Value.StartsAt)
            .Select(pair => new DietitianAssignableClientSummaryResponse
            {
                ClientId = pair.Key,
                DisplayName = DisplayNameFor(pair.Key, names),
                LatestCareAt = ToOffset(pair.Value.StartsAt),
                LatestCareStatus = pair.Value.Status,
            })
            .ToList();

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianAssignableClientListResponse>.Ok(
            new DietitianAssignableClientListResponse { Items = items });
    }

    /// <summary>
    /// Creates or reactivates an Active assignment for a client who already has
    /// Booked/Completed care with this dietitian. Never creates appointments or payments.
    /// </summary>
    public async Task<MealPlanResult<DietitianClientAssignmentActionResponse>> CreateAssignmentAsync(
        Guid dietitianId,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientAssignmentActionResponse>.Fail(gate.Value);
        }

        if (clientId == Guid.Empty || clientId == dietitianId)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientAssignmentActionResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A valid client is required.");
        }

        // Do not read public."Users" for the target client. Under proposed users_select RLS,
        // a dietitian JWT can only SELECT their own Users row, so that lookup always 404s
        // for every real assignable client (while ListAssignable still works via Appointments).
        // Eligibility is the existing Booked/Completed care relationship with this dietitian —
        // the same gate the assignable list and protect_client_assignment trigger use.
        // Ids with no visible care (missing, wrong role, or other dietitian's client) share
        // this closed NotFound — do not probe Users.Role under RLS.
        if (!await HasBookedOrCompletedCareAsync(db, dietitianId, clientId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientAssignmentActionResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That client was not found.");
        }

        var active = ActiveStatus();
        var ended = EndedStatus();
        var existing = await db.ClientAssignments
            .FirstOrDefaultAsync(
                item => item.DietitianID == dietitianId && item.UserID == clientId,
                cancellationToken);

        if (existing is not null
            && string.Equals(existing.Status, active, StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientAssignmentActionResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That client is already assigned to you.");
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        if (existing is null)
        {
            db.ClientAssignments.Add(new ClientAssignment
            {
                DietitianID = dietitianId,
                UserID = clientId,
                AssignedAt = now,
                Status = active,
            });
        }
        else
        {
            // Reactivate Ended row for the same pair. Parties stay immutable.
            existing.Status = active;
            existing.AssignedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);

        var names = await LoadDisplayNamesAsync(db, [clientId], cancellationToken);
        var response = new DietitianClientAssignmentActionResponse
        {
            ClientId = clientId,
            DisplayName = DisplayNameFor(clientId, names),
            AssignmentStatus = active,
            AssignedAt = ToOffset(now),
        };

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianClientAssignmentActionResponse>.Ok(response);
    }

    /// <summary>
    /// Ends an Active assignment owned by this dietitian. Preserves the row and all
    /// client plans, appointments, assessments, and progress.
    /// </summary>
    public async Task<MealPlanResult<DietitianClientAssignmentActionResponse>> EndAssignmentAsync(
        Guid dietitianId,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientAssignmentActionResponse>.Fail(gate.Value);
        }

        var assignment = await db.ClientAssignments
            .FirstOrDefaultAsync(
                item => item.DietitianID == dietitianId && item.UserID == clientId,
                cancellationToken);
        if (assignment is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientAssignmentActionResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That client is not assigned to you.");
        }

        var ended = EndedStatus();
        if (string.Equals(assignment.Status, ended, StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianClientAssignmentActionResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That assignment is already ended.");
        }

        assignment.Status = ended;
        await db.SaveChangesAsync(cancellationToken);

        var names = await LoadDisplayNamesAsync(db, [clientId], cancellationToken);
        var response = new DietitianClientAssignmentActionResponse
        {
            ClientId = clientId,
            DisplayName = DisplayNameFor(clientId, names),
            AssignmentStatus = ended,
            AssignedAt = ToOffset(assignment.AssignedAt),
        };

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianClientAssignmentActionResponse>.Ok(response);
    }

    private static async Task<MealPlanOutcome?> EnsureDietitianAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.Dietitian, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotDietitian;
        }

        // FR-076 (BR-097): provider tools only for a Verified dietitian; Pending or Rejected stay refused server-side.
        var verified = await db.Dietitians.AsNoTracking()
            .AnyAsync(item => item.DietitianID == userId && item.VerificationStatus == "Verified", cancellationToken);
        return verified ? null : MealPlanOutcome.DietitianNotVerified;
    }

    private static async Task<ClientAssignment?> FindActiveAssignmentAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        var active = ActiveStatus();
        return await db.ClientAssignments.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.DietitianID == dietitianId
                    && item.UserID == clientId
                    && item.Status == active,
                cancellationToken);
    }

    private static async Task<bool> HasBookedOrCompletedCareAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        var careStatuses = new[] { "Booked", "Completed" };
        return await db.Appointments.AsNoTracking()
            .AnyAsync(
                item => item.DietitianID == dietitianId
                    && item.UserID == clientId
                    && careStatuses.Contains(item.Status),
                cancellationToken);
    }

    // The only profile fields a dietitian is shown. Birth date, budget and planning notes are never read here.
    private sealed record ClientCareProfile(
        Guid UserID,
        string? Goal,
        string? ActivityLevel,
        string? Gender,
        decimal? HeightCm,
        decimal? WeightKg,
        short? PreferredMealsPerDay);

    private async Task<Dictionary<Guid, ClientCareProfile>> LoadProfilesAsync(
        ApplicationDbContext userDb,
        Guid dietitianId,
        IReadOnlyList<Guid> clientIds,
        CancellationToken cancellationToken)
    {
        if (clientIds.Count == 0)
        {
            return new Dictionary<Guid, ClientCareProfile>();
        }

        if (!_trusted.IsConfigured)
        {
            return await QueryCareProfilesAsync(userDb, dietitianId, clientIds, cancellationToken);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var profiles = await QueryCareProfilesAsync(scope.Db, dietitianId, clientIds, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return profiles;
        }
        catch (NpgsqlException exception)
        {
            throw new UserDatabaseUnavailableException("Client profile details could not be read.", exception);
        }
    }

    // The trusted login is not limited by RLS, so the Active assignment is checked again in the query itself.
    private static async Task<Dictionary<Guid, ClientCareProfile>> QueryCareProfilesAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        IReadOnlyList<Guid> clientIds,
        CancellationToken cancellationToken)
    {
        var active = ActiveStatus();
        return await db.UserProfiles.AsNoTracking()
            .Where(item => clientIds.Contains(item.UserID)
                && db.ClientAssignments.Any(assignment => assignment.UserID == item.UserID
                    && assignment.DietitianID == dietitianId
                    && assignment.Status == active))
            .Select(item => new ClientCareProfile(
                item.UserID,
                item.Goal,
                item.ActivityLevel,
                item.Gender,
                item.HeightCm,
                item.WeightKg,
                item.PreferredMealsPerDay))
            .ToDictionaryAsync(item => item.UserID, cancellationToken);
    }

    /// <summary>
    /// Prefer Scripts/ProposedAssignedClientPublicNames.sql under live Users RLS.
    /// Falls back to a FullName-only Users query for InMemory / pre-RLS hosts.
    /// Never selects Email.
    /// </summary>
    private static async Task<Dictionary<Guid, string>> LoadDisplayNamesAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid> clientIds,
        CancellationToken cancellationToken)
    {
        if (clientIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        if (db.Database.IsNpgsql() && Volatile.Read(ref _publicNameProjectionState) >= 0)
        {
            try
            {
                var ids = clientIds.ToArray();
                var projected = await db.Database
                    .SqlQueryRaw<ClientPublicNameRow>(
                        """
                        SELECT client_id AS "ClientId", full_name AS "FullName"
                        FROM public.list_care_relationship_client_public_names()
                        WHERE client_id = ANY({0})
                        """,
                        ids)
                    .ToListAsync(cancellationToken);
                Volatile.Write(ref _publicNameProjectionState, 1);
                return projected
                    .Where(row => !string.IsNullOrWhiteSpace(row.FullName))
                    .ToDictionary(row => row.ClientId, row => row.FullName.Trim());
            }
            catch (PostgresException exception) when (exception.SqlState is "42883" or "42P01")
            {
                Volatile.Write(ref _publicNameProjectionState, -1);
            }
        }

        // Fallback: FullName only. After proposed users_select RLS, install
        // Scripts/ProposedAssignedClientPublicNames.sql instead of weakening Users RLS.
        return await db.Users.AsNoTracking()
            .Where(item => clientIds.Contains(item.UserID))
            .Select(item => new { item.UserID, item.FullName })
            .ToDictionaryAsync(
                item => item.UserID,
                item => item.FullName,
                cancellationToken);
    }

    private sealed class ClientPublicNameRow
    {
        public Guid ClientId { get; init; }
        public string FullName { get; init; } = string.Empty;
    }

    private static async Task<IReadOnlyList<string>> LoadAllergyNamesAsync(
        ApplicationDbContext db,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        return await (
            from link in db.UserAllergies.AsNoTracking()
            join allergen in db.Allergens.AsNoTracking()
                on link.AllergenID equals allergen.AllergenID
            where link.UserID == clientId
            orderby allergen.Name
            select allergen.Name).ToListAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> LoadPreferenceNamesAsync(
        ApplicationDbContext db,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        return await (
            from link in db.UserDietaryPreferences.AsNoTracking()
            join preference in db.DietaryPreferences.AsNoTracking()
                on link.DietaryPreferenceID equals preference.DietaryPreferenceID
            where link.UserID == clientId
            orderby preference.Name
            select preference.Name).ToListAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> LoadCuisineNamesAsync(
        ApplicationDbContext db,
        Guid clientId,
        CancellationToken cancellationToken)
    {
        return await (
            from link in db.UserCuisines.AsNoTracking()
            join cuisine in db.Cuisines.AsNoTracking()
                on link.CuisineID equals cuisine.CuisineID
            where link.UserID == clientId
            orderby cuisine.Name
            select cuisine.Name).ToListAsync(cancellationToken);
    }

    private static string ActiveStatus() =>
        DomainRules.AssignmentStatuses.All
            .First(status => string.Equals(status, "Active", StringComparison.Ordinal));

    private static string EndedStatus() =>
        DomainRules.AssignmentStatuses.All
            .First(status => string.Equals(status, "Ended", StringComparison.Ordinal));

    private static string? DisplayNameFor(Guid clientId, IReadOnlyDictionary<Guid, string> names)
    {
        if (names.TryGetValue(clientId, out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        return null;
    }

    private static bool MatchesSearch(string search, string? displayName, ClientCareProfile? profile)
    {
        if (displayName is not null
            && displayName.Contains(search, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (profile?.Goal is string goal
            && goal.Contains(search, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (profile?.ActivityLevel is string activity
            && activity.Contains(search, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string? NormalizeSearch(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTimeOffset ToOffset(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))
            : new DateTimeOffset(value.ToUniversalTime());
}
