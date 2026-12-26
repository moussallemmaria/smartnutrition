using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Nutrition;
using SmartNutrition.Models.Planning;
using SmartNutrition.Nutrition;

namespace SmartNutrition.Planning;

public enum MealPlanOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    /// <summary>FR-061. Caller authenticated but is not a Dietitian account.</summary>
    NotDietitian,

    /// <summary>FR-076. A Dietitian account whose Dietitians row is not Verified (or missing): provider tools refused.</summary>
    DietitianNotVerified,
    InvalidRequest,
    Blocked,
    Conflict,
    NoSuitableMeals,
    SubscriptionRequired
}

public sealed class MealPlanResult<T>
    where T : class
{
    private MealPlanResult(
        MealPlanOutcome outcome,
        T? value,
        string? message,
        IReadOnlyList<PlanGenerationBlocker>? blockers,
        IReadOnlyList<string>? unfilled)
    {
        Outcome = outcome;
        Value = value;
        Message = message;
        Blockers = blockers ?? Array.Empty<PlanGenerationBlocker>();
        UnfilledSlotTypes = unfilled ?? Array.Empty<string>();
    }

    public MealPlanOutcome Outcome { get; }
    public T? Value { get; }
    public string? Message { get; }
    public IReadOnlyList<PlanGenerationBlocker> Blockers { get; }
    public IReadOnlyList<string> UnfilledSlotTypes { get; }

    public static MealPlanResult<T> Ok(T value) => new(MealPlanOutcome.Success, value, null, null, null);

    public static MealPlanResult<T> Fail(MealPlanOutcome outcome, string? message = null) =>
        new(outcome, null, message, null, null);

    public static MealPlanResult<T> Blocked(IReadOnlyList<PlanGenerationBlocker> blockers) =>
        new(MealPlanOutcome.Blocked, null, null, blockers, null);

    public static MealPlanResult<T> NoSuitableMeals(IReadOnlyList<string> unfilled) =>
        new(MealPlanOutcome.NoSuitableMeals, null, null, null, unfilled);
}

/// <summary>
/// FR-010 to FR-014. Identity comes from the validated token only, and every read
/// and write goes through the user-scoped database session (row-level security).
/// </summary>
public sealed class MealPlanService
{
    // FR-016 / BR-009. Serializes "new options" per user in this process so two
    // concurrent free swaps cannot both pass the daily-allowance check. On Postgres
    // the meal_changes_enforce_swap trigger is the durable backstop when applied.
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> SwapGates = new();

    // Serializes Home meal confirms per user in one process (with UX_FoodLogs_PlanMealSlot as DB backstop).
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> SelectGates = new();

    private readonly IUserDatabase _database;
    private readonly INutritionAssessmentService _assessments;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;

    public MealPlanService(
        IUserDatabase database,
        INutritionAssessmentService assessments,
        TimeProvider clock,
        IPlanAccessLoader planAccess)
    {
        _database = database;
        _assessments = assessments;
        _clock = clock;
        _planAccess = planAccess;
    }

    public static MealPlanSettingsResponse Settings() => new()
    {
        SupportedPeriods = MealPlanRules.SupportedPeriods,
        DefaultPeriod = MealPlanRules.DefaultPeriod,
        OptionsPerMeal = MealPlanRules.OptionsPerSlot
    };

    public async Task<MealPlanResult<MealPlanResponse>> GenerateAsync(
        Guid userId,
        int days,
        CancellationToken cancellationToken)
    {
        if (!MealPlanRules.IsSupportedPeriod(days))
        {
            return MealPlanResult<MealPlanResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                $"Choose a plan length of {string.Join(", ", MealPlanRules.SupportedPeriods)} days.");
        }

        // FR-009 gate, including BR-004 (dietitian review before automatic planning).
        var readiness = await _assessments.GetReadinessAsync(userId, cancellationToken);
        switch (readiness.Outcome)
        {
            case NutritionAssessmentOutcome.NotRegularUser:
                return MealPlanResult<MealPlanResponse>.Fail(MealPlanOutcome.NotRegularUser);
            case NutritionAssessmentOutcome.NotFound:
                return MealPlanResult<MealPlanResponse>.Blocked(NutritionAssessmentReview.FindPlanBlockers(
                    profileComplete: false,
                    hasAssessment: false,
                    assessmentOutdated: false,
                    requiresDietitianConsultation: false));
        }

        var gate = readiness.Value!;
        if (!gate.CanGeneratePlan || gate.LatestAssessment is null)
        {
            return MealPlanResult<MealPlanResponse>.Blocked(gate.PlanBlockers);
        }

        var assessment = gate.LatestAssessment;

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        await UserWriteLock.AcquireAsync(scope.Db, userId, cancellationToken);
        var db = scope.Db;

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (profile is null)
        {
            return MealPlanResult<MealPlanResponse>.Blocked(gate.PlanBlockers);
        }

        // FR-082. Never build from outdated targets: the gate's assessment must still be the
        // latest one inside this transaction (readiness was read in its own session).
        var latestAssessmentId = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .Select(item => (Guid?)item.AssessmentID)
            .FirstOrDefaultAsync(cancellationToken);
        if (latestAssessmentId != assessment.AssessmentId)
        {
            return MealPlanResult<MealPlanResponse>.Fail(
                MealPlanOutcome.Conflict,
                "Your nutrition assessment changed. Review your latest targets, then generate your plan.");
        }

        var today = Today(profile.TimeZone);
        var start = await ReplacementStartAsync(db, userId, today, cancellationToken);
        var end = start.AddDays(days - 1);

        // One plan at a time. An Expired plan (FR-082) no longer counts. The next plan follows period completion (FR-052 to FR-054).
        // A plan with no days (a broken or hand-made row) is not a usable plan; GetCurrentAsync
        // ignores it too, so it must not block creating a real one.
        var overlapping = await db.MealPlans.AsNoTracking()
            .AnyAsync(
                plan => plan.UserID == userId
                    && plan.Status != "Completed"
                    && plan.Status != DomainRules.PlanStatuses.Expired
                    && plan.StartDate <= end
                    && plan.EndDate >= start
                    && db.PlanDays.Any(day => day.PlanID == plan.PlanID),
                cancellationToken);
        if (overlapping)
        {
            return MealPlanResult<MealPlanResponse>.Fail(
                MealPlanOutcome.Conflict,
                "You already have a meal plan for these dates.");
        }

        var plannerProfile = await BuildPlannerProfileAsync(
            db,
            userId,
            assessment.CalorieTarget,
            assessment.ProteinTargetG,
            assessment.WaterTargetMl,
            profile.PreferredMealsPerDay,
            cancellationToken);

        var catalog = await LoadOfferableCatalogAsync(db, cancellationToken);
        // FR-010. The saved FR-002 budget ranks Home options, from real FoodPrices only.
        var budget = await LoadBudgetRankingAsync(db, profile, catalog, start, cancellationToken);
        var generation = MealPlanGenerator.Generate(
            plannerProfile,
            catalog,
            start,
            days,
            userId.GetHashCode(),
            adaptation: null,
            budget: budget);
        if (!generation.Succeeded)
        {
            return MealPlanResult<MealPlanResponse>.NoSuitableMeals(generation.UnfilledSlotTypes);
        }

        var plan = new MealPlan
        {
            PlanID = Guid.NewGuid(),
            UserID = userId,
            AssessmentID = assessment.AssessmentId,
            StartDate = start,
            EndDate = end,
            Status = "Active",
            AdaptationLevel = "Basic"
        };
        db.MealPlans.Add(plan);

        foreach (var day in generation.Days!)
        {
            var planDay = new PlanDay
            {
                PlanDayID = Guid.NewGuid(),
                PlanID = plan.PlanID,
                PlanDate = day.Date,
                IsFlexibleDay = false,
                WaterTargetMl = day.WaterTargetMl > 0 ? day.WaterTargetMl : null
            };
            db.PlanDays.Add(planDay);

            foreach (var slot in day.Slots)
            {
                var mealSlot = new MealSlot
                {
                    SlotID = Guid.NewGuid(),
                    PlanDayID = planDay.PlanDayID,
                    SlotType = slot.SlotType,
                    PreparationMode = "Home",
                    Status = "Planned"
                };
                db.MealSlots.Add(mealSlot);

                for (var rank = 0; rank < slot.OptionMealIds.Count; rank++)
                {
                    db.MealOptions.Add(new MealOption
                    {
                        SlotID = mealSlot.SlotID,
                        MealID = slot.OptionMealIds[rank],
                        OptionRank = (short)(rank + 1)
                    });
                }
            }

            // FR-044. Seed scheduled water occasions for the day (idempotent unique PlanDayID+SortOrder).
            SeedWaterOccasions(
                db,
                planDay.PlanDayID,
                WaterOccasionSchedule.ResolveTargetMl(planDay.WaterTargetMl, assessment.WaterTargetMl));
        }

        await db.SaveChangesAsync(cancellationToken);
        var response = await BuildResponseAsync(db, plan, profile.TimeZone, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<MealPlanResponse>.Ok(response);
    }

    // FR-082. A replacement starts today unless meals were already logged today on a plan that
    // expired today; then it starts tomorrow, so the recorded day keeps a single plan.
    internal static async Task<DateOnly> ReplacementStartAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var loggedToday = await (
            from plan in db.MealPlans.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on plan.PlanID equals day.PlanID
            join slot in db.MealSlots.AsNoTracking() on day.PlanDayID equals slot.PlanDayID
            where plan.UserID == userId
                && plan.Status == DomainRules.PlanStatuses.Expired
                && plan.ExpiredOn == today
                && day.PlanDate == today
                && (slot.Status == "Completed" || slot.Status == "Skipped")
            select slot.SlotID).AnyAsync(cancellationToken);
        return loggedToday ? today.AddDays(1) : today;
    }

    public async Task<MealPlanResult<MealPlanResponse>> GetCurrentAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        // NFR-002: one database trip for the account, time zone and possible plans. The day in the user's time
        // zone is at most one away from the UTC day.
        var earliest = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime).AddDays(-1);
        var active = db.MealPlans.AsNoTracking()
            .Where(item => item.UserID == userId && item.Status == "Active" && item.EndDate >= earliest);
        var batch = new QueryBatch(db);
        var roleRead = batch.Add(
            db.Users.AsNoTracking().Where(item => item.UserID == userId).Select(item => item.Role),
            row => row.GetString(0));
        var timeZoneRead = batch.Add(
            db.UserProfiles.AsNoTracking().Where(item => item.UserID == userId).Select(item => item.TimeZone),
            row => row.IsDBNull(0) ? null : row.GetString(0));
        // A plan with no days cannot be shown; treat it as no plan (same rule as GenerateAsync).
        var plansRead = batch.Add(active.Where(item => db.PlanDays.Any(day => day.PlanID == item.PlanID)));
        var expiredRead = batch.Add(db.MealPlans.AsNoTracking()
            .Where(item => item.UserID == userId && item.Status == "Expired" && item.ExpiredOn >= earliest));
        var withoutWaterRead = batch.Add(
            db.PlanDays.AsNoTracking()
                .Where(day => active.Any(item => item.PlanID == day.PlanID)
                    && !db.ScheduledWaterIntakes.Any(intake => intake.PlanDayID == day.PlanDayID))
                .Select(day => day.PlanID)
                .Distinct(),
            row => row.GetGuid(0));
        await batch.ExecuteAsync(cancellationToken);

        var access = CheckRole(roleRead.Rows.SingleOrDefault());
        if (access is not null)
        {
            return MealPlanResult<MealPlanResponse>.Fail(access.Value);
        }

        var timeZone = timeZoneRead.Rows.SingleOrDefault();
        var today = Today(timeZone);
        var plan = plansRead.Rows
            .Where(item => item.StartDate <= today && item.EndDate >= today)
            .MaxBy(item => item.StartDate);

        // FR-082. A replacement that starts tomorrow (meals were logged on the expiry day) is
        // still the user's plan today, so Home and the plan screen don't offer a second one.
        plan ??= plansRead.Rows.FirstOrDefault(item => item.StartDate == today.AddDays(1)
            && expiredRead.Rows.Any(old => old.ExpiredOn == today && old.ExpiredByAssessmentID == item.AssessmentID));
        if (plan is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<MealPlanResponse>.Fail(MealPlanOutcome.NotFound, "You don't have a meal plan yet.");
        }

        // FR-044. Backfill occasions for plans created before water seeding existed.
        if (withoutWaterRead.Rows.Contains(plan.PlanID))
        {
            await BackfillWaterOccasionsAsync(db, plan, cancellationToken);
        }

        var response = await BuildResponseAsync(db, plan, timeZone, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<MealPlanResponse>.Ok(response);
    }

    /// <summary>
    /// FR-044. Mark a scheduled water intake Completed (creates linked WaterLog) or Planned (undo).
    /// </summary>
    public async Task<MealPlanResult<WaterIntakeStatusResponse>> SetWaterIntakeStatusAsync(
        Guid userId,
        Guid planDayId,
        Guid scheduledWaterId,
        string? status,
        CancellationToken cancellationToken)
    {
        var gate = SelectGates.GetOrAdd(userId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await SetWaterIntakeStatusCoreAsync(
                userId,
                planDayId,
                scheduledWaterId,
                status,
                cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<MealPlanResult<WaterIntakeStatusResponse>> SetWaterIntakeStatusCoreAsync(
        Guid userId,
        Guid planDayId,
        Guid scheduledWaterId,
        string? status,
        CancellationToken cancellationToken)
    {
        var normalized = (status ?? string.Empty).Trim();
        if (!DomainRules.WaterScheduleStatuses.All.Contains(normalized, StringComparer.Ordinal))
        {
            return MealPlanResult<WaterIntakeStatusResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose Completed or Planned for this water intake.");
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        await UserWriteLock.AcquireAsync(scope.Db, userId, cancellationToken);
        var db = scope.Db;

        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WaterIntakeStatusResponse>.Fail(access.Value);
        }

        var owned = await (
            from row in db.ScheduledWaterIntakes
            join planDay in db.PlanDays on row.PlanDayID equals planDay.PlanDayID
            join mealPlan in db.MealPlans on planDay.PlanID equals mealPlan.PlanID
            where row.ScheduledWaterID == scheduledWaterId
                && planDay.PlanDayID == planDayId
                && mealPlan.UserID == userId
            select new { Intake = row, Day = planDay, Plan = mealPlan }).SingleOrDefaultAsync(cancellationToken);
        if (owned is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WaterIntakeStatusResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That water intake was not found in your plan.");
        }

        if (owned.Plan.Status == DomainRules.PlanStatuses.Expired)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WaterIntakeStatusResponse>.Fail(MealPlanOutcome.Conflict, ExpiredPlanReadOnlyMessage);
        }

        var intake = owned.Intake;
        var day = owned.Day;
        var assessmentWater = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.AssessmentID == owned.Plan.AssessmentID)
            .Select(item => item.WaterTargetMl)
            .SingleAsync(cancellationToken);
        var targetMl = WaterOccasionSchedule.ResolveTargetMl(day.WaterTargetMl, assessmentWater);
        var dayIntakes = await db.ScheduledWaterIntakes
            .Where(item => item.PlanDayID == day.PlanDayID)
            .OrderBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);
        var dayLogIds = dayIntakes
            .Where(item => item.WaterLogID is not null && item.ScheduledWaterID != scheduledWaterId)
            .Select(item => item.WaterLogID!.Value)
            .ToList();
        var dayLogs = dayLogIds.Count == 0
            ? new Dictionary<Guid, WaterLog>()
            : await db.WaterLogs.AsNoTracking()
                .Where(item => dayLogIds.Contains(item.WaterLogID) && item.UserID == userId)
                .ToDictionaryAsync(item => item.WaterLogID, cancellationToken);
        var consumedCompletedMl = dayIntakes
            .Where(item =>
                item.ScheduledWaterID != scheduledWaterId
                && item.Status == "Completed"
                && item.WaterLogID is Guid otherLogId
                && dayLogs.ContainsKey(otherLogId))
            .Sum(item => dayLogs[item.WaterLogID!.Value].AmountMl);
        // Split remaining target across still-open glasses (plus this one when completing).
        var plannedOrdered = dayIntakes
            .Where(item => item.Status != "Completed" || item.ScheduledWaterID == scheduledWaterId)
            .OrderBy(item => item.SortOrder)
            .ToList();
        var plannedIndex = plannedOrdered.FindIndex(item => item.ScheduledWaterID == scheduledWaterId);
        var amountMl = WaterOccasionSchedule.PlannedAmountForIndex(
            targetMl,
            consumedCompletedMl,
            plannedOrdered.Count,
            plannedIndex);
        if (amountMl <= 0 && normalized == "Completed")
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WaterIntakeStatusResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This water intake has no valid amount.");
        }

        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);

        if (string.Equals(intake.Status, normalized, StringComparison.Ordinal)
            && (normalized != "Completed" || intake.WaterLogID is not null))
        {
            var unchanged = await BuildDayWaterAsync(db, day, assessmentWater, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WaterIntakeStatusResponse>.Ok(unchanged);
        }

        if (normalized == "Completed")
        {
            if (intake.WaterLogID is Guid existingLogId)
            {
                var existingLog = await db.WaterLogs.SingleOrDefaultAsync(
                    item => item.WaterLogID == existingLogId && item.UserID == userId,
                    cancellationToken);
                if (existingLog is not null)
                {
                    existingLog.AmountMl = amountMl;
                    existingLog.ConsumedAt = ConsumedAtForPlanDay(day.PlanDate, timeZone);
                }
                else
                {
                    var logId = Guid.NewGuid();
                    db.WaterLogs.Add(new WaterLog
                    {
                        WaterLogID = logId,
                        UserID = userId,
                        ConsumedAt = ConsumedAtForPlanDay(day.PlanDate, timeZone),
                        AmountMl = amountMl
                    });
                    intake.WaterLogID = logId;
                }
            }
            else
            {
                var logId = Guid.NewGuid();
                db.WaterLogs.Add(new WaterLog
                {
                    WaterLogID = logId,
                    UserID = userId,
                    ConsumedAt = ConsumedAtForPlanDay(day.PlanDate, timeZone),
                    AmountMl = amountMl
                });
                intake.WaterLogID = logId;
            }

            intake.Status = "Completed";
            intake.CompletedAt = _clock.GetUtcNow().UtcDateTime;
        }
        else
        {
            // Planned — undo. Remove the linked WaterLog so volume is not double-kept.
            if (intake.WaterLogID is Guid logId)
            {
                var log = await db.WaterLogs.SingleOrDefaultAsync(
                    item => item.WaterLogID == logId && item.UserID == userId,
                    cancellationToken);
                intake.WaterLogID = null;
                if (log is not null)
                {
                    db.WaterLogs.Remove(log);
                }
            }

            intake.Status = "Planned";
            intake.CompletedAt = null;
        }

        await db.SaveChangesAsync(cancellationToken);
        var response = await BuildDayWaterAsync(db, day, assessmentWater, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<WaterIntakeStatusResponse>.Ok(response);
    }

    /// <summary>
    /// FR-014. Choosing one of the meal's current options. Choosing again, or
    /// picking a different one of the same options, is free and is not a swap.
    /// Confirming (this write) also upserts one Source=Plan FoodLog for the slot
    /// so the meal's catalog nutrition is linked to the schedule and tracking record.
    /// </summary>
    public async Task<MealPlanResult<SelectMealResponse>> SelectAsync(
        Guid userId,
        Guid slotId,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        var gate = SelectGates.GetOrAdd(userId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await SelectCoreAsync(userId, slotId, mealId, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<MealPlanResult<SelectMealResponse>> SelectCoreAsync(
        Guid userId,
        Guid slotId,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var (access, slot, _) = await FindOwnedSlotAsync(db, userId, slotId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(access.Value, NotFoundMessage(access.Value));
        }

        // FR-057. A free day has no meal schedule to change.
        if (await IsOnFlexibleDayAsync(db, slot!, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This day is a free day with no meal schedule. Switch it back to planned meals first.");
        }

        if (IsRestaurantMode(slot!))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This meal is set to order from a restaurant. Switch it back to cooking at home to choose a home meal.");
        }

        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var planDate = await db.PlanDays.AsNoTracking()
            .Where(day => day.PlanDayID == slot!.PlanDayID)
            .Select(day => day.PlanDate)
            .SingleAsync(cancellationToken);
        if (planDate < Today(timeZone))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Meals on past days can't be changed.");
        }

        var isOption = await db.MealOptions.AsNoTracking()
            .AnyAsync(option => option.SlotID == slotId && option.MealID == mealId, cancellationToken);
        if (!isOption)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose one of the suggested options for this meal.");
        }

        var meal = await db.Meals.AsNoTracking()
            .Where(item => item.MealID == mealId)
            .Select(item => new { item.Calories, item.ProteinG, item.CarbsG, item.FatG, item.CatalogStatus })
            .SingleOrDefaultAsync(cancellationToken);
        if (meal is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose one of the suggested options for this meal.");
        }

        // FR-077 Part 9D: an option whose meal was retired, or one of whose ingredient foods was retired, since it was
        // suggested can't be newly chosen (the database refuses it too). Re-confirming the meal already selected stays
        // possible, so selections made before the retirement are kept.
        if (slot!.SelectedMealID != mealId)
        {
            if (meal.CatalogStatus != DomainRules.CatalogStatuses.Active)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<SelectMealResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "This meal is no longer offered. Choose another option or get new options.");
            }

            var hasRetiredIngredient = await db.MealIngredients.AsNoTracking()
                .Where(item => item.MealID == mealId)
                .Join(db.Foods.AsNoTracking(), item => item.FoodID, food => food.FoodID, (item, food) => food.CatalogStatus)
                .AnyAsync(status => status != DomainRules.CatalogStatuses.Active, cancellationToken);
            if (hasRetiredIngredient)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<SelectMealResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "This meal contains an ingredient that is no longer offered. Choose another option or get new options.");
            }
        }

        // Catalog macros are for one serving; ingredient grams define that serving.
        var quantityGrams = await db.MealIngredients.AsNoTracking()
            .Where(item => item.MealID == mealId)
            .SumAsync(item => (decimal?)item.QuantityGrams, cancellationToken) ?? 0m;
        if (quantityGrams <= 0m)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This meal has no serving quantity and cannot be logged yet.");
        }

        await UpsertPlanFoodLogAsync(
            db,
            userId,
            slotId,
            mealId,
            quantityGrams,
            meal.Calories,
            meal.ProteinG,
            meal.CarbsG,
            meal.FatG,
            ConsumedAtForPlanDay(planDate, timeZone),
            cancellationToken);

        if (slot!.SelectedMealID != mealId)
        {
            slot.SelectedMealID = mealId;
            // FR-043. A new selection is not yet eaten — clear completion/skip.
            if (slot.Status is "Completed" or "Skipped")
            {
                slot.Status = "Planned";
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsPlanFoodLogUniqueViolation(exception))
        {
            // Multi-instance race: another confirm won the unique index. Re-load and update that row.
            foreach (var entry in db.ChangeTracker.Entries<FoodLog>()
                .Where(item => item.State == EntityState.Added)
                .ToList())
            {
                entry.State = EntityState.Detached;
            }

            await UpsertPlanFoodLogAsync(
                db,
                userId,
                slotId,
                mealId,
                quantityGrams,
                meal.Calories,
                meal.ProteinG,
                meal.CarbsG,
                meal.FatG,
                ConsumedAtForPlanDay(planDate, timeZone),
                cancellationToken);
            if (slot.SelectedMealID != mealId)
            {
                slot.SelectedMealID = mealId;
                if (slot.Status is "Completed" or "Skipped")
                {
                    slot.Status = "Planned";
                }
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        var response = await SlotResultAsync(db, userId, slot, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<SelectMealResponse>.Ok(response);
    }

    /// <summary>
    /// FR-043. Mark a scheduled meal Completed, return it to Planned, or mark Skipped.
    /// Selection (FR-014) stays separate. Completing does not create a second FoodLog —
    /// it reuses the Plan FoodLog and sets MealSlot.Status so nutrition tracking counts it once.
    /// </summary>
    public async Task<MealPlanResult<SelectMealResponse>> SetSlotStatusAsync(
        Guid userId,
        Guid slotId,
        string? status,
        CancellationToken cancellationToken)
    {
        var gate = SelectGates.GetOrAdd(userId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await SetSlotStatusCoreAsync(userId, slotId, status, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<MealPlanResult<SelectMealResponse>> SetSlotStatusCoreAsync(
        Guid userId,
        Guid slotId,
        string? status,
        CancellationToken cancellationToken)
    {
        var normalized = (status ?? string.Empty).Trim();
        if (!DomainRules.SlotStatuses.All.Contains(normalized, StringComparer.Ordinal))
        {
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose Completed, Planned, or Skipped for this meal.");
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var (access, slot, _) = await FindOwnedSlotAsync(db, userId, slotId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(access.Value, NotFoundMessage(access.Value));
        }

        // FR-057. A free day has no meal schedule to change.
        if (await IsOnFlexibleDayAsync(db, slot!, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This day is a free day with no meal schedule. Switch it back to planned meals first.");
        }

        if (string.Equals(slot!.Status, normalized, StringComparison.Ordinal))
        {
            var unchanged = await SlotResultAsync(db, userId, slot, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Ok(unchanged);
        }

        if (normalized == "Completed")
        {
            if (IsRestaurantMode(slot))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<SelectMealResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "Mark restaurant meals after switching back to cooking at home with a confirmed meal choice.");
            }

            if (slot.SelectedMealID is not Guid mealId)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<SelectMealResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "Confirm a meal choice for this slot before marking it completed.");
            }

            var meal = await db.Meals.AsNoTracking()
                .Where(item => item.MealID == mealId)
                .Select(item => new { item.Calories, item.ProteinG, item.CarbsG, item.FatG })
                .SingleOrDefaultAsync(cancellationToken);
            if (meal is null)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<SelectMealResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "This meal is no longer available and cannot be marked completed.");
            }

            var quantityGrams = await db.MealIngredients.AsNoTracking()
                .Where(item => item.MealID == mealId)
                .SumAsync(item => (decimal?)item.QuantityGrams, cancellationToken) ?? 0m;
            if (quantityGrams <= 0m)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<SelectMealResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "This meal has no serving quantity and cannot contribute nutrition yet.");
            }

            var timeZone = await db.UserProfiles.AsNoTracking()
                .Where(item => item.UserID == userId)
                .Select(item => item.TimeZone)
                .SingleOrDefaultAsync(cancellationToken);
            var planDate = await db.PlanDays.AsNoTracking()
                .Where(day => day.PlanDayID == slot.PlanDayID)
                .Select(day => day.PlanDate)
                .SingleAsync(cancellationToken);

            // Ensure the FR-014 Plan FoodLog exists/matches; do not insert a second log.
            await UpsertPlanFoodLogAsync(
                db,
                userId,
                slotId,
                mealId,
                quantityGrams,
                meal.Calories,
                meal.ProteinG,
                meal.CarbsG,
                meal.FatG,
                ConsumedAtForPlanDay(planDate, timeZone),
                cancellationToken);

            slot.Status = "Completed";
        }
        else if (normalized == "Skipped")
        {
            slot.Status = "Skipped";
            // Skipped meals must not inflate consumed totals.
            await RemovePlanFoodLogsForSlotAsync(db, userId, slotId, cancellationToken);
        }
        else
        {
            // Planned — undo completion/skip. Keep selection and Plan FoodLog if present;
            // ConsumedFoodLogFilter excludes Plan logs until Status is Completed again.
            slot.Status = "Planned";
            if (slot.SelectedMealID is Guid mealId && !IsRestaurantMode(slot))
            {
                var meal = await db.Meals.AsNoTracking()
                    .Where(item => item.MealID == mealId)
                    .Select(item => new { item.Calories, item.ProteinG, item.CarbsG, item.FatG })
                    .SingleOrDefaultAsync(cancellationToken);
                var quantityGrams = meal is null
                    ? 0m
                    : await db.MealIngredients.AsNoTracking()
                        .Where(item => item.MealID == mealId)
                        .SumAsync(item => (decimal?)item.QuantityGrams, cancellationToken) ?? 0m;
                if (meal is not null && quantityGrams > 0m)
                {
                    var timeZone = await db.UserProfiles.AsNoTracking()
                        .Where(item => item.UserID == userId)
                        .Select(item => item.TimeZone)
                        .SingleOrDefaultAsync(cancellationToken);
                    var planDate = await db.PlanDays.AsNoTracking()
                        .Where(day => day.PlanDayID == slot.PlanDayID)
                        .Select(day => day.PlanDate)
                        .SingleAsync(cancellationToken);
                    await UpsertPlanFoodLogAsync(
                        db,
                        userId,
                        slotId,
                        mealId,
                        quantityGrams,
                        meal.Calories,
                        meal.ProteinG,
                        meal.CarbsG,
                        meal.FatG,
                        ConsumedAtForPlanDay(planDate, timeZone),
                        cancellationToken);
                }
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsPlanFoodLogUniqueViolation(exception))
        {
            foreach (var entry in db.ChangeTracker.Entries<FoodLog>()
                .Where(item => item.State == EntityState.Added)
                .ToList())
            {
                entry.State = EntityState.Detached;
            }

            // Winner already has the Plan log; re-apply status and refresh that row if completing.
            if (normalized == "Completed" && slot.SelectedMealID is Guid raceMealId)
            {
                var meal = await db.Meals.AsNoTracking()
                    .Where(item => item.MealID == raceMealId)
                    .Select(item => new { item.Calories, item.ProteinG, item.CarbsG, item.FatG })
                    .SingleAsync(cancellationToken);
                var quantityGrams = await db.MealIngredients.AsNoTracking()
                    .Where(item => item.MealID == raceMealId)
                    .SumAsync(item => (decimal?)item.QuantityGrams, cancellationToken) ?? 0m;
                var timeZone = await db.UserProfiles.AsNoTracking()
                    .Where(item => item.UserID == userId)
                    .Select(item => item.TimeZone)
                    .SingleOrDefaultAsync(cancellationToken);
                var planDate = await db.PlanDays.AsNoTracking()
                    .Where(day => day.PlanDayID == slot.PlanDayID)
                    .Select(day => day.PlanDate)
                    .SingleAsync(cancellationToken);
                await UpsertPlanFoodLogAsync(
                    db,
                    userId,
                    slotId,
                    raceMealId,
                    quantityGrams,
                    meal.Calories,
                    meal.ProteinG,
                    meal.CarbsG,
                    meal.FatG,
                    ConsumedAtForPlanDay(planDate, timeZone),
                    cancellationToken);
            }

            slot.Status = normalized;
            await db.SaveChangesAsync(cancellationToken);
        }

        var response = await SlotResultAsync(db, userId, slot, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<SelectMealResponse>.Ok(response);
    }

    /// <summary>
    /// FR-034. Switches one meal between cooking at home and ordering from a restaurant.
    /// This is not a meal change (FR-015/016): the home options stay as they are, so
    /// switching back offers the same options and cannot be used to get new ones.
    /// The chosen restaurant dish is not stored (menus are not in the database), and the
    /// home choice is cleared because the database allows only one kind of selection.
    /// Past days stay read-only.
    /// </summary>
    public async Task<MealPlanResult<SelectMealResponse>> SetPreparationModeAsync(
        Guid userId,
        Guid slotId,
        string? mode,
        CancellationToken cancellationToken)
    {
        var normalized = DomainRules.PreparationModes.All
            .FirstOrDefault(item => string.Equals(item, mode?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalized is null)
        {
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose Home or Restaurant.");
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var (access, slot, _) = await FindOwnedSlotAsync(db, userId, slotId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(access.Value, NotFoundMessage(access.Value));
        }

        // FR-057. A free day has no meal schedule to change.
        if (await IsOnFlexibleDayAsync(db, slot!, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This day is a free day with no meal schedule. Switch it back to planned meals first.");
        }

        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var planDate = await db.PlanDays.AsNoTracking()
            .Where(day => day.PlanDayID == slot!.PlanDayID)
            .Select(day => day.PlanDate)
            .SingleAsync(cancellationToken);
        if (planDate < Today(timeZone))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Meals on past days can't be changed.");
        }

        if (!string.Equals(slot!.PreparationMode, normalized, StringComparison.Ordinal))
        {
            slot.PreparationMode = normalized;
            // CK_MealSlots_PreparationMode: Home has no dish, Restaurant has no home meal.
            slot.SelectedMealID = null;
            slot.SelectedDishID = null;
            slot.Status = "Planned";
            await RemovePlanFoodLogsForSlotAsync(db, userId, slotId, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        var response = await SlotResultAsync(db, userId, slot, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<SelectMealResponse>.Ok(response);
    }

    /// <summary>
    /// FR-015 / FR-016 / FR-017. Replaces a meal's suggested options with new ones
    /// chosen under the user's current restrictions. This is the meal change that
    /// counts: one per day is free (BR-009); more need a subscription whose plan
    /// includes MultipleMealSwaps (BR-010). Other days need MultiDayPlanEditing (FR-022 / BR-011).
    /// The options and one MealChanges row are written in one transaction, so a refused
    /// request never partially saves. The database trigger meal_changes_enforce_swap
    /// (when applied) is a second backstop; its 'free_swap_limit' error maps here.
    /// Any earlier choice is cleared, because it is no longer among the options.
    /// </summary>
    public async Task<MealPlanResult<SelectMealResponse>> ReplaceOptionsAsync(
        Guid userId,
        Guid slotId,
        CancellationToken cancellationToken)
    {
        var gate = SwapGates.GetOrAdd(userId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await ReplaceOptionsCoreAsync(userId, slotId, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<MealPlanResult<SelectMealResponse>> ReplaceOptionsCoreAsync(
        Guid userId,
        Guid slotId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var (access, slot, plan) = await FindOwnedSlotAsync(db, userId, slotId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(access.Value, NotFoundMessage(access.Value));
        }

        // FR-057. A free day has no meal schedule to change.
        if (await IsOnFlexibleDayAsync(db, slot!, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This day is a free day with no meal schedule. Switch it back to planned meals first.");
        }

        // FR-034. New home options would use a meal change for a meal being ordered.
        if (IsRestaurantMode(slot!))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This meal is set to order from a restaurant. Switch it back to cooking at home before asking for new home options.");
        }

        // FR-039 / BR-004. New automatic suggestions wait for a dietitian's clearance.
        if (await RequiresDietitianConsultationAsync(db, userId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A dietitian needs to review your medical conditions before SmartNutrition suggests new meals automatically. You can still choose among the options already shown.");
        }

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        // Re-read allowance under the per-user gate so a concurrent free swap is refused.
        var status = await GetSwapStatusAsync(db, userId, profile?.TimeZone, cancellationToken);
        var planDate = await db.PlanDays.AsNoTracking()
            .Where(day => day.PlanDayID == slot!.PlanDayID)
            .Select(day => day.PlanDate)
            .SingleAsync(cancellationToken);
        var mealLabel = SlotLabel(slot!.SlotType);

        if (planDate < status.Today)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Meals on past days can't be changed.");
        }

        // FR-022 / BR-011. Changing meals on a day other than today is multi-day editing.
        if (planDate > status.Today && !status.CanEditOtherDays)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                $"Changing your {mealLabel} on another day of your plan is a Premium feature. You can change today's meals with your free daily meal change.");
        }

        if (!status.FreeSwapAvailable && !status.HasUnlimitedSwaps)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                $"You've used today's free meal change. New options for your {mealLabel} today need a Premium subscription. Premium can't be bought in the app yet.");
        }

        var assessment = await db.NutritionAssessments.AsNoTracking()
            .SingleAsync(item => item.AssessmentID == plan!.AssessmentID, cancellationToken);
        var plannerProfile = await BuildPlannerProfileAsync(
            db,
            userId,
            assessment.CalorieTarget,
            assessment.ProteinTargetG,
            assessment.WaterTargetMl,
            profile?.PreferredMealsPerDay,
            cancellationToken);

        var currentOptions = await db.MealOptions
            .Where(option => option.SlotID == slotId)
            .OrderBy(option => option.OptionRank)
            .ToListAsync(cancellationToken);

        // Meals already suggested elsewhere on the same day are avoided too.
        var sameDayMeals = await (
            from option in db.MealOptions.AsNoTracking()
            join other in db.MealSlots.AsNoTracking() on option.SlotID equals other.SlotID
            where other.PlanDayID == slot.PlanDayID
            select option.MealID).ToListAsync(cancellationToken);

        var catalog = await LoadOfferableCatalogAsync(db, cancellationToken);
        // FR-021: the same saved FR-002 budget and real FoodPrices as new plans (none = unchanged).
        var budget = profile is null ? null : await LoadBudgetRankingAsync(db, profile, catalog, planDate, cancellationToken);
        var replacements = MealPlanGenerator.SuggestReplacements(
            plannerProfile,
            catalog,
            slot.SlotType,
            exclude: sameDayMeals.ToHashSet(),
            seed: HashCode.Combine(userId, slotId, status.SwapsToday),
            budget: budget);
        if (replacements.Count == 0)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.NoSuitableMeals,
                "There are no other meals that fit your restrictions for this slot right now.");
        }

        var previous = slot.SelectedMealID ?? currentOptions.FirstOrDefault()?.MealID;
        db.MealOptions.RemoveRange(currentOptions);
        for (var rank = 0; rank < replacements.Count; rank++)
        {
            db.MealOptions.Add(new MealOption
            {
                SlotID = slotId,
                MealID = replacements[rank],
                OptionRank = (short)(rank + 1)
            });
        }

        if (previous is not null)
        {
            db.MealChanges.Add(new MealChange
            {
                ChangeID = Guid.NewGuid(),
                SlotID = slotId,
                UserID = userId,
                ChangedAt = _clock.GetUtcNow().UtcDateTime,
                PreviousMealID = previous,
                NewMealID = replacements[0]
            });
        }

        slot.SelectedMealID = null;
        slot.Status = "Planned";
        await RemovePlanFoodLogsForSlotAsync(db, userId, slotId, cancellationToken);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsFreeSwapLimit(exception))
        {
            // The transaction is rolled back when the scope is disposed — no partial save.
            return MealPlanResult<SelectMealResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                $"You've used today's free meal change. New options for your {mealLabel} today need a Premium subscription. Premium can't be bought in the app yet.");
        }

        var response = await SlotResultAsync(db, userId, slot, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<SelectMealResponse>.Ok(response);
    }

    /// <summary>
    /// FR-037 / FR-038. After the profile's allergies, dietary preferences, or dislikes change,
    /// today's and upcoming home meals of the active plan must follow them too. Options that
    /// no longer pass <see cref="MealPlanGenerator.IsAllowed"/> are replaced with allowed ones and a
    /// confirmed choice that is no longer allowed is cleared. This is a correction, not a meal
    /// change: no MealChanges row, no swap quota. Past days and restaurant meals are untouched.
    /// </summary>
    public async Task<PlanRestrictionsUpdate> ApplyProfileRestrictionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var today = Today(profile?.TimeZone);
        var plan = await db.MealPlans.AsNoTracking()
            .Where(item => item.UserID == userId && item.Status == "Active" && item.EndDate >= today)
            .OrderByDescending(item => item.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (plan is null)
        {
            await scope.CommitAsync(cancellationToken);
            return new PlanRestrictionsUpdate();
        }

        var assessment = await db.NutritionAssessments.AsNoTracking()
            .SingleAsync(item => item.AssessmentID == plan.AssessmentID, cancellationToken);
        var plannerProfile = await BuildPlannerProfileAsync(
            db,
            userId,
            assessment.CalorieTarget,
            assessment.ProteinTargetG,
            assessment.WaterTargetMl,
            profile?.PreferredMealsPerDay,
            cancellationToken);
        // FR-077 Part 9D: options are rewritten here (kept ones are re-inserted), so only offerable meals are kept or
        // added; a meal the user already selected is checked against the full catalog and stays selected.
        var catalog = await LoadOfferableCatalogAsync(db, cancellationToken);
        var mealsById = catalog.ToDictionary(meal => meal.MealId);
        var everyMeal = (await LoadCatalogAsync(db, cancellationToken)).ToDictionary(meal => meal.MealId);
        bool Allowed(Guid mealId) => mealsById.TryGetValue(mealId, out var meal) && MealPlanGenerator.IsAllowed(meal, plannerProfile);
        bool SelectionAllowed(Guid mealId) => everyMeal.TryGetValue(mealId, out var meal) && MealPlanGenerator.IsAllowed(meal, plannerProfile);

        var days = await db.PlanDays.AsNoTracking()
            .Where(day => day.PlanID == plan.PlanID && day.PlanDate >= today)
            .Select(day => day.PlanDayID)
            .ToListAsync(cancellationToken);
        var slots = await db.MealSlots
            .Where(slot => days.Contains(slot.PlanDayID) && slot.PreparationMode == "Home")
            .ToListAsync(cancellationToken);
        var slotIds = slots.Select(slot => slot.SlotID).ToList();
        var options = await db.MealOptions
            .Where(option => slotIds.Contains(option.SlotID))
            .ToListAsync(cancellationToken);
        var optionsBySlot = options.ToLookup(option => option.SlotID);
        var optionsByDay = slots.ToDictionary(
            slot => slot.SlotID,
            slot => slots.Where(other => other.PlanDayID == slot.PlanDayID).SelectMany(other => optionsBySlot[other.SlotID]));

        var replaced = 0;
        var cleared = 0;
        var empty = 0;
        foreach (var slot in slots)
        {
            var current = optionsBySlot[slot.SlotID].OrderBy(option => option.OptionRank).ToList();
            var keep = current.Where(option => Allowed(option.MealID)).ToList();
            if (slot.SelectedMealID is Guid selected && !SelectionAllowed(selected))
            {
                slot.SelectedMealID = null;
                slot.Status = "Planned";
                await RemovePlanFoodLogsForSlotAsync(db, userId, slot.SlotID, cancellationToken);
                cleared++;
            }

            if (keep.Count == current.Count)
            {
                continue;
            }

            var exclude = optionsByDay[slot.SlotID].Select(option => option.MealID).ToHashSet();
            var additions = MealPlanGenerator.SuggestReplacements(
                    plannerProfile,
                    catalog,
                    slot.SlotType,
                    exclude,
                    seed: HashCode.Combine(userId, slot.SlotID))
                .Take(Math.Max(0, MealPlanRules.OptionsPerSlot - keep.Count))
                .ToList();

            db.MealOptions.RemoveRange(current.Except(keep));
            replaced += current.Count - keep.Count;
            var mealIds = keep.Select(option => option.MealID).Concat(additions).ToList();
            foreach (var option in keep)
            {
                db.MealOptions.Remove(option);
            }

            await db.SaveChangesAsync(cancellationToken);
            for (var rank = 0; rank < mealIds.Count; rank++)
            {
                db.MealOptions.Add(new MealOption { SlotID = slot.SlotID, MealID = mealIds[rank], OptionRank = (short)(rank + 1) });
            }

            if (mealIds.Count == 0)
            {
                empty++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return new PlanRestrictionsUpdate { OptionsReplaced = replaced, SelectionsCleared = cleared, SlotsWithoutOptions = empty };
    }

    // FR-039 / BR-004. Any recorded condition not yet cleared by a dietitian.
    private static Task<bool> RequiresDietitianConsultationAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken) =>
        db.MedicalConditions.AsNoTracking()
            .AnyAsync(item => item.UserID == userId && !item.AutomaticPlanningAllowed, cancellationToken);

    /// <summary>
    /// FR-057 Free Day. Marks an eligible plan day as a free (flexible) day: it shows no meal
    /// schedule, its meal choices are cleared, and water, food-photo and activity tracking
    /// continue. Switching back restores the same meal options (they are kept, not deleted).
    /// Eligibility follows the modification rules (FR-022 / FR-056): today for every user,
    /// other upcoming days with multi-day editing (Premium), never past days, and never a day
    /// with a meal already marked completed. Not a meal change: no swap quota is used.
    /// </summary>
    public async Task<MealPlanResult<MealPlanResponse>> SetFlexibleDayAsync(
        Guid userId,
        Guid planDayId,
        bool isFlexible,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<MealPlanResponse>.Fail(access.Value);
        }

        var match = await (
            from planDay in db.PlanDays
            join plan in db.MealPlans on planDay.PlanID equals plan.PlanID
            where planDay.PlanDayID == planDayId && plan.UserID == userId && plan.Status == "Active"
            select new { Day = planDay, Plan = plan }).SingleOrDefaultAsync(cancellationToken);
        if (match is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<MealPlanResponse>.Fail(MealPlanOutcome.NotFound, "That day was not found in your plan.");
        }

        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var status = await GetSwapStatusAsync(db, userId, timeZone, cancellationToken);
        var day = match.Day;
        if (day.PlanDate < status.Today)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<MealPlanResponse>.Fail(MealPlanOutcome.InvalidRequest, "Past days can't be changed.");
        }

        if (day.PlanDate > status.Today && !status.CanEditOtherDays)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<MealPlanResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Making another day of your plan a free day is a Premium feature. You can make today a free day.");
        }

        if (day.IsFlexibleDay != isFlexible)
        {
            var slots = await db.MealSlots.Where(slot => slot.PlanDayID == day.PlanDayID).ToListAsync(cancellationToken);
            if (isFlexible && slots.Any(slot => slot.Status == "Completed"))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<MealPlanResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "You already completed a meal on this day, so it can't become a free day.");
            }

            day.IsFlexibleDay = isFlexible;
            if (isFlexible)
            {
                foreach (var slot in slots)
                {
                    slot.SelectedMealID = null;
                    slot.SelectedDishID = null;
                    slot.Status = "Planned";
                }
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        var response = await BuildResponseAsync(db, match.Plan, timeZone, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<MealPlanResponse>.Ok(response);
    }

    private static Task<bool> IsOnFlexibleDayAsync(ApplicationDbContext db, MealSlot slot, CancellationToken cancellationToken) =>
        db.PlanDays.AsNoTracking().AnyAsync(day => day.PlanDayID == slot.PlanDayID && day.IsFlexibleDay, cancellationToken);

    private static bool IsRestaurantMode(MealSlot slot) =>
        string.Equals(slot.PreparationMode, "Restaurant", StringComparison.Ordinal);

    /// <summary>
    /// FR-014. One Plan food log per owned slot. Re-confirm updates the same row
    /// (no duplicates). DishID stays null — restaurant confirms are not this path.
    /// </summary>
    private static async Task UpsertPlanFoodLogAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid slotId,
        Guid mealId,
        decimal quantityGrams,
        decimal? calories,
        decimal? proteinG,
        decimal? carbsG,
        decimal? fatG,
        DateTime consumedAtUtc,
        CancellationToken cancellationToken)
    {
        var existing = await db.FoodLogs
            .Where(log => log.UserID == userId
                && log.MealSlotID == slotId
                && log.Source == DomainRules.FoodLogSources.Plan)
            .OrderBy(log => log.FoodLogID)
            .ToListAsync(cancellationToken);

        FoodLog log;
        if (existing.Count == 0)
        {
            log = new FoodLog
            {
                FoodLogID = Guid.NewGuid(),
                UserID = userId,
                MealSlotID = slotId,
                Source = DomainRules.FoodLogSources.Plan,
                ConfirmedByUser = true,
                ConsumedAt = consumedAtUtc
            };
            db.FoodLogs.Add(log);
        }
        else
        {
            log = existing[0];
            if (existing.Count > 1)
            {
                var extras = existing.Skip(1).ToList();
                var extraIds = extras.Select(item => item.FoodLogID).ToList();
                var orphanItems = await db.FoodLogItems
                    .Where(item => extraIds.Contains(item.FoodLogID))
                    .ToListAsync(cancellationToken);
                db.FoodLogItems.RemoveRange(orphanItems);
                db.FoodLogs.RemoveRange(extras);
            }
        }

        log.MealID = mealId;
        log.DishID = null;
        log.QuantityGrams = decimal.Round(quantityGrams, 2, MidpointRounding.AwayFromZero);
        log.EstimatedCalories = calories;
        log.ProteinG = proteinG;
        log.CarbsG = carbsG;
        log.FatG = fatG;
        log.Source = DomainRules.FoodLogSources.Plan;
        log.ConfirmedByUser = true;
        log.MealSlotID = slotId;
        log.UserID = userId;
    }

    private static async Task RemovePlanFoodLogsForSlotAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid slotId,
        CancellationToken cancellationToken)
    {
        var logs = await db.FoodLogs
            .Where(log => log.UserID == userId
                && log.MealSlotID == slotId
                && log.Source == DomainRules.FoodLogSources.Plan)
            .ToListAsync(cancellationToken);
        if (logs.Count == 0)
        {
            return;
        }

        var logIds = logs.Select(log => log.FoodLogID).ToList();
        var items = await db.FoodLogItems
            .Where(item => logIds.Contains(item.FoodLogID))
            .ToListAsync(cancellationToken);
        db.FoodLogItems.RemoveRange(items);
        db.FoodLogs.RemoveRange(logs);
    }

    // Schedule association uses the plan day (user local noon → UTC), not "now",
    // so re-confirming later the same day still attributes intake to that day.
    private static DateTime ConsumedAtForPlanDay(DateOnly planDate, string? timeZoneId)
    {
        var zone = FindZone(timeZoneId);
        var localNoon = planDate.ToDateTime(new TimeOnly(12, 0));
        return TimeZoneInfo.ConvertTimeToUtc(localNoon, zone);
    }

    private static string SlotLabel(string slotType) => slotType switch
    {
        "Breakfast" => "breakfast",
        "Lunch" => "lunch",
        "Dinner" => "dinner",
        "Snack" => "snack",
        "Drink" => "drink",
        _ => "meal"
    };

    // FR-082. An expired plan is history: it can be read, never changed.
    internal const string ExpiredPlanReadOnlyMessage =
        "This meal plan has expired because your nutritional targets changed. Its history can't be changed.";

    private static string? NotFoundMessage(MealPlanOutcome outcome) => outcome switch
    {
        MealPlanOutcome.NotFound => "That meal was not found in your plan.",
        MealPlanOutcome.Conflict => ExpiredPlanReadOnlyMessage,
        _ => null
    };

    // Ownership: the slot's plan must belong to the caller (plus row-level security).
    private static async Task<(MealPlanOutcome? Access, MealSlot? Slot, MealPlan? Plan)> FindOwnedSlotAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid slotId,
        CancellationToken cancellationToken)
    {
        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            return (access, null, null);
        }

        var match = await (
            from item in db.MealSlots
            join day in db.PlanDays on item.PlanDayID equals day.PlanDayID
            join plan in db.MealPlans on day.PlanID equals plan.PlanID
            where item.SlotID == slotId && plan.UserID == userId
            select new { Slot = item, Plan = plan }).SingleOrDefaultAsync(cancellationToken);
        if (match is null)
        {
            return (MealPlanOutcome.NotFound, null, null);
        }

        // FR-082. Expired plans are read-only (offline sync replays are refused the same way).
        return match.Plan.Status == DomainRules.PlanStatuses.Expired
            ? (MealPlanOutcome.Conflict, null, null)
            : (null, match.Slot, match.Plan);
    }

    private async Task<SelectMealResponse> SlotResultAsync(
        ApplicationDbContext db,
        Guid userId,
        MealSlot slot,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var favoriteIds = await FavoriteMealService.LoadFavoriteMealIdsAsync(db, userId, cancellationToken);
        var options = await LoadOptionsAsync(db, slot.SlotID, favoriteIds, cancellationToken);
        return new SelectMealResponse
        {
            Slot = ToSlotResponse(slot, options),
            SwapStatus = await GetSwapStatusAsync(db, userId, timeZone, cancellationToken)
        };
    }

    internal static async Task<PlannerProfile> BuildPlannerProfileAsync(
        ApplicationDbContext db,
        Guid userId,
        decimal calorieTarget,
        decimal proteinTargetG,
        int waterTargetMl,
        short? mealsPerDay,
        CancellationToken cancellationToken) =>
        new(
            CalorieTarget: calorieTarget,
            ProteinTargetG: proteinTargetG,
            WaterTargetMl: waterTargetMl,
            MealsPerDay: mealsPerDay,
            AllergenIds: await db.UserAllergies.AsNoTracking()
                .Where(item => item.UserID == userId)
                .Select(item => item.AllergenID)
                .ToHashSetAsync(cancellationToken),
            DietaryPreferenceIds: await db.UserDietaryPreferences.AsNoTracking()
                .Where(item => item.UserID == userId)
                .Select(item => item.DietaryPreferenceID)
                .ToHashSetAsync(cancellationToken),
            CuisineIds: await db.UserCuisines.AsNoTracking()
                .Where(item => item.UserID == userId)
                .Select(item => item.CuisineID)
                .ToHashSetAsync(cancellationToken),
            Dislikes: await LoadDislikesAsync(db, userId, cancellationToken),
            FavoriteMealIds: await FavoriteMealService.LoadFavoriteMealIdsAsync(db, userId, cancellationToken));

    private static bool IsFreeSwapLimit(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException postgres
        && postgres.MessageText.Contains("free_swap_limit", StringComparison.Ordinal);

    private static bool IsPlanFoodLogUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException postgres
        && postgres.SqlState == "23505"
        && (postgres.ConstraintName?.Contains("UX_FoodLogs_PlanMealSlot", StringComparison.Ordinal) == true
            || postgres.MessageText.Contains("UX_FoodLogs_PlanMealSlot", StringComparison.Ordinal));

    /// <summary>
    /// Today's swaps in the user's time zone. Mirrors the database trigger: each
    /// MealChanges row is one swap, the first of the day is free, and a current
    /// subscription with MultipleMealSwaps allows more.
    /// </summary>
    private async Task<MealSwapStatus> GetSwapStatusAsync(
        ApplicationDbContext db,
        Guid userId,
        string? timeZoneId,
        CancellationToken cancellationToken)
    {
        var (today, startUtc, endUtc) = LocalDay(timeZoneId);
        var swapsToday = await db.MealChanges.AsNoTracking()
            .CountAsync(
                change => change.UserID == userId && change.ChangedAt >= startUtc && change.ChangedAt < endUtc,
                cancellationToken);
        var access = await _planAccess.LoadAsync(db, userId, today, cancellationToken);
        return BuildSwapStatus(access, swapsToday, today);
    }

    private static MealSwapStatus BuildSwapStatus(PlanAccess access, int swapsToday, DateOnly today)
    {
        // FR-020: DailyMealSwap gives the daily allowance (Free: Limited, 1).
        // FR-021: MultipleMealSwaps lifts it. FR-022: MultiDayPlanEditing allows other days.
        var daily = access.For(DomainRules.Features.DailyMealSwap);
        var dailyLimit = daily.IsAvailable ? daily.UsageLimit ?? int.MaxValue : 0;
        return new MealSwapStatus
        {
            FreeSwapAvailable = swapsToday < dailyLimit,
            SwapsToday = swapsToday,
            HasUnlimitedSwaps = access.Allows(DomainRules.Features.MultipleMealSwaps),
            CanEditOtherDays = access.Allows(DomainRules.Features.MultiDayPlanEditing),
            Today = today,
            PlanCode = access.PlanCode
        };
    }

    private (DateOnly Today, DateTime StartUtc, DateTime EndUtc) LocalDay(string? timeZoneId)
    {
        var zone = FindZone(timeZoneId);
        var localNow = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), zone);
        var today = DateOnly.FromDateTime(localNow.DateTime);
        var start = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), zone);
        var end = TimeZoneInfo.ConvertTimeToUtc(today.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);
        return (today, start, end);
    }

    private static TimeZoneInfo FindZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Fall back to UTC below.
            }
        }

        return TimeZoneInfo.Utc;
    }


    private static async Task<MealPlanOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.Role)
            .SingleOrDefaultAsync(cancellationToken);
        return CheckRole(role);
    }

    private static MealPlanOutcome? CheckRole(string? role)
    {
        if (role is null)
        {
            return MealPlanOutcome.NotFound;
        }

        return string.Equals(role, DomainRules.Roles.User, StringComparison.Ordinal)
            ? null
            : MealPlanOutcome.NotRegularUser;
    }

    private DateOnly Today(string? timeZoneId) => LocalDay(timeZoneId).Today;

    private static async Task<IReadOnlyList<string>> LoadDislikesAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var custom = await db.UserFoodDislikes.AsNoTracking()
            .Where(item => item.UserID == userId && item.CustomName != null)
            .Select(item => item.CustomName!)
            .ToListAsync(cancellationToken);
        var linkedFoods = await (
            from dislike in db.UserFoodDislikes.AsNoTracking()
            join food in db.Foods.AsNoTracking() on dislike.FoodID equals food.FoodID
            where dislike.UserID == userId
            select food.Name).ToListAsync(cancellationToken);
        var planningNotes = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserID == userId)
            .Select(profile => profile.PlanningPreferences)
            .FirstOrDefaultAsync(cancellationToken);
        var catalogFoodNames = await db.Foods.AsNoTracking()
            .Select(food => food.Name)
            .ToListAsync(cancellationToken);

        // Structured dislikes + explicit note lists, expanded onto catalog food names (BR-003).
        return FoodDislikeResolver.Resolve(
            [.. custom, .. linkedFoods],
            planningNotes,
            catalogFoodNames);
    }

    /// <summary>
    /// Every meal, retired ones included: for looking up meals that plans already reference and for checks on them.
    /// New suggestions use <see cref="LoadOfferableCatalogAsync"/>.
    /// </summary>
    /// <summary>
    /// FR-010. Budget ranking input from the user's saved FR-002 budget (UserProfiles.DailyBudget and
    /// BudgetCurrency; no second budget source). A meal's cost is the sum over its ingredients of
    /// QuantityGrams / 100 x PricePer100g, using for each food its latest FoodPrices row in the budget's
    /// currency that is effective on <paramref name="onDate"/>. No currency conversion. A meal with any
    /// unpriced ingredient, or with no ingredients, is left out: its cost is unknown, never zero.
    /// Null when no budget is saved.
    /// </summary>
    internal static async Task<BudgetRanking?> LoadBudgetRankingAsync(
        ApplicationDbContext db,
        UserProfile profile,
        IReadOnlyList<PlannerMeal> catalog,
        DateOnly onDate,
        CancellationToken cancellationToken)
    {
        if (profile.DailyBudget is not > 0 || string.IsNullOrWhiteSpace(profile.BudgetCurrency))
        {
            return null;
        }

        var currency = profile.BudgetCurrency.Trim().ToUpperInvariant();
        var mealIds = catalog.Select(meal => meal.MealId).ToList();
        var ingredients = await db.MealIngredients.AsNoTracking()
            .Where(item => mealIds.Contains(item.MealID))
            .Select(item => new { item.MealID, item.FoodID, item.QuantityGrams })
            .ToListAsync(cancellationToken);
        var foodIds = ingredients.Select(item => item.FoodID).Distinct().ToList();
        var priceRows = foodIds.Count == 0
            ? []
            : await db.FoodPrices.AsNoTracking()
                .Where(price => foodIds.Contains(price.FoodID) && price.Currency == currency && price.EffectiveOn <= onDate)
                .Select(price => new { price.FoodID, price.PricePer100g, price.EffectiveOn })
                .ToListAsync(cancellationToken);
        var prices = priceRows
            .GroupBy(price => price.FoodID)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(price => price.EffectiveOn).First().PricePer100g);

        var costs = new Dictionary<Guid, decimal>();
        foreach (var meal in ingredients.GroupBy(item => item.MealID))
        {
            decimal cost = 0m;
            var complete = true;
            foreach (var item in meal)
            {
                if (!prices.TryGetValue(item.FoodID, out var per100g))
                {
                    complete = false;
                    break;
                }

                cost += item.QuantityGrams / 100m * per100g;
            }

            if (complete)
            {
                costs[meal.Key] = Math.Round(cost, 2);
            }
        }

        return new BudgetRanking(profile.DailyBudget.Value, costs);
    }

    public static Task<IReadOnlyList<PlannerMeal>> LoadCatalogAsync(
        ApplicationDbContext db,
        CancellationToken cancellationToken) =>
        LoadCatalogAsync(db, db.Meals.AsNoTracking(), cancellationToken);

    /// <summary>
    /// FR-077 Part 9D: meals that may be suggested as new options (plan generation, swaps, adaptive plans and
    /// replacements): active meals without retired ingredients (<see cref="CatalogAvailability.OfferableMeals"/>).
    /// </summary>
    public static Task<IReadOnlyList<PlannerMeal>> LoadOfferableCatalogAsync(
        ApplicationDbContext db,
        CancellationToken cancellationToken) =>
        LoadCatalogAsync(db, CatalogAvailability.OfferableMeals(db), cancellationToken);

    private static async Task<IReadOnlyList<PlannerMeal>> LoadCatalogAsync(
        ApplicationDbContext db,
        IQueryable<Meal> source,
        CancellationToken cancellationToken)
    {
        var meals = await source.ToListAsync(cancellationToken);
        var ingredients = await (
            from ingredient in db.MealIngredients.AsNoTracking()
            join food in db.Foods.AsNoTracking() on ingredient.FoodID equals food.FoodID
            select new { ingredient.MealID, food.FoodID, food.Name }).ToListAsync(cancellationToken);
        var foodAllergens = await db.FoodAllergens.AsNoTracking().ToListAsync(cancellationToken);
        var preferences = await db.MealDietaryPreferences.AsNoTracking().ToListAsync(cancellationToken);
        var cuisines = await db.MealCuisines.AsNoTracking().ToListAsync(cancellationToken);

        var allergensByFood = foodAllergens
            .GroupBy(link => link.FoodID)
            .ToDictionary(group => group.Key, group => group.Select(link => link.AllergenID).ToList());
        var ingredientsByMeal = ingredients.ToLookup(item => item.MealID);
        var preferencesByMeal = preferences.ToLookup(link => link.MealID, link => link.DietaryPreferenceID);
        var cuisinesByMeal = cuisines.ToLookup(link => link.MealID, link => link.CuisineID);

        return meals
            .Where(meal => meal.Calories is not null)
            .Select(meal => new PlannerMeal(
                MealId: meal.MealID,
                Name: meal.Name,
                MealType: meal.MealType,
                Calories: meal.Calories!.Value,
                ProteinG: meal.ProteinG ?? 0m,
                AllergenIds: ingredientsByMeal[meal.MealID]
                    .SelectMany(item => allergensByFood.GetValueOrDefault(item.FoodID) ?? [])
                    .ToHashSet(),
                DietaryPreferenceIds: preferencesByMeal[meal.MealID].ToHashSet(),
                CuisineIds: cuisinesByMeal[meal.MealID].ToHashSet(),
                IngredientNames: ingredientsByMeal[meal.MealID].Select(item => item.Name).ToList()))
            .ToList();
    }

    private async Task<MealPlanResponse> BuildResponseAsync(
        ApplicationDbContext db,
        MealPlan plan,
        string? timeZoneId,
        CancellationToken cancellationToken)
    {
        var (today, startUtc, endUtc) = LocalDay(timeZoneId);
        var access = await _planAccess.LoadAsync(db, plan.UserID, today, cancellationToken);

        // NFR-002: the plan's content in one database trip.
        var ownDays = db.PlanDays.AsNoTracking().Where(day => day.PlanID == plan.PlanID);
        var ownSlots = ownDays.Join(db.MealSlots.AsNoTracking(), day => day.PlanDayID, slot => slot.PlanDayID, (_, slot) => slot);
        var ownIntakes = ownDays.Join(
            db.ScheduledWaterIntakes.AsNoTracking(), day => day.PlanDayID, item => item.PlanDayID, (_, item) => item);
        var batch = new QueryBatch(db);
        var swapsRead = batch.Add(
            db.MealChanges.AsNoTracking()
                .Where(change => change.UserID == plan.UserID && change.ChangedAt >= startUtc && change.ChangedAt < endUtc)
                .GroupBy(change => change.UserID)
                .Select(group => group.Count()),
            row => row.GetInt32(0));
        var assessmentRead = batch.Add(db.NutritionAssessments.AsNoTracking()
            .Where(item => item.AssessmentID == plan.AssessmentID));
        var daysRead = batch.Add(ownDays.OrderBy(day => day.PlanDate));
        var slotsRead = batch.Add(ownSlots);
        var intakesRead = batch.Add(ownIntakes);
        var waterLogsRead = batch.Add(ownIntakes
            .Join(
                db.WaterLogs.AsNoTracking().Where(log => log.UserID == plan.UserID),
                item => item.WaterLogID,
                log => (Guid?)log.WaterLogID,
                (_, log) => log)
            .Distinct());
        var favoritesRead = batch.Add(
            db.UserFavoriteMeals.AsNoTracking().Where(item => item.UserID == plan.UserID).Select(item => item.MealID),
            row => row.GetGuid(0));
        var optionReads = new OptionReads(
            batch, db, ownSlots.Join(db.MealOptions.AsNoTracking(), slot => slot.SlotID, option => option.SlotID, (_, option) => option));
        // FR-039 / BR-004. Any recorded condition not yet cleared by a dietitian.
        var uncleared = batch.Add(
            db.MedicalConditions.AsNoTracking()
                .Where(item => item.UserID == plan.UserID && !item.AutomaticPlanningAllowed)
                .Select(item => item.UserID)
                .Take(1),
            row => row.GetGuid(0));
        await batch.ExecuteAsync(cancellationToken);

        var swapStatus = BuildSwapStatus(access, swapsRead.Rows.SingleOrDefault(), today);
        var assessment = assessmentRead.Rows.Single();
        var days = daysRead.Rows;
        var waterLogs = waterLogsRead.Rows.ToDictionary(item => item.WaterLogID);
        var options = BuildOptions(optionReads, favoritesRead.Rows.ToHashSet());
        var slotsByDay = slotsRead.Rows.ToLookup(slot => slot.PlanDayID);
        var waterByDay = intakesRead.Rows.ToLookup(item => item.PlanDayID);
        var requiresDietitian = uncleared.Rows.Count > 0;

        return new MealPlanResponse
        {
            PlanId = plan.PlanID,
            StartDate = plan.StartDate,
            EndDate = plan.EndDate,
            Status = plan.Status,
            AdaptationLevel = plan.AdaptationLevel,
            Targets = new MealPlanTargets
            {
                CalorieTarget = assessment.CalorieTarget,
                ProteinTargetG = assessment.ProteinTargetG,
                CarbTargetG = assessment.CarbTargetG,
                FatTargetG = assessment.FatTargetG,
                WaterTargetMl = assessment.WaterTargetMl
            },
            Days = days.Select(day =>
            {
                var targetMl = WaterOccasionSchedule.ResolveTargetMl(day.WaterTargetMl, assessment.WaterTargetMl);
                return new PlanDayResponse
                {
                    PlanDayId = day.PlanDayID,
                    Date = day.PlanDate,
                    IsFlexibleDay = day.IsFlexibleDay,
                    WaterTargetMl = day.WaterTargetMl,
                    Slots = day.IsFlexibleDay
                        ? []
                        : slotsByDay[day.PlanDayID]
                        .OrderBy(slot => SlotOrder(slot.SlotType))
                        .ThenBy(slot => options.GetValueOrDefault(slot.SlotID)?.FirstOrDefault()?.Name)
                        .Select(slot => ToSlotResponse(slot, options))
                        .ToList(),
                    Water = BuildWaterProgress(
                        targetMl,
                        waterByDay[day.PlanDayID].OrderBy(item => item.SortOrder).ToList(),
                        waterLogs)
                };
            }).ToList(),
            SwapStatus = swapStatus,
            RequiresDietitianConsultation = requiresDietitian
        };
    }

    public static void SeedWaterOccasions(ApplicationDbContext db, Guid planDayId, int targetMl)
    {
        var amounts = WaterOccasionSchedule.PortionAmountsMl(targetMl);
        for (short order = 1; order <= amounts.Length; order++)
        {
            db.ScheduledWaterIntakes.Add(new ScheduledWaterIntake
            {
                ScheduledWaterID = Guid.NewGuid(),
                PlanDayID = planDayId,
                SortOrder = order,
                Status = "Planned"
            });
        }
    }

    private static async Task BackfillWaterOccasionsAsync(
        ApplicationDbContext db,
        MealPlan plan,
        CancellationToken cancellationToken)
    {
        var assessmentWater = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.AssessmentID == plan.AssessmentID)
            .Select(item => item.WaterTargetMl)
            .SingleAsync(cancellationToken);
        try
        {
            await EnsureWaterOccasionsForPlanAsync(db, plan.PlanID, assessmentWater, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Concurrent GetCurrent may race on unique (PlanDayID, SortOrder); plan still loads.
            foreach (var entry in db.ChangeTracker.Entries<ScheduledWaterIntake>()
                .Where(item => item.State == EntityState.Added)
                .ToList())
            {
                entry.State = EntityState.Detached;
            }
        }
    }

    private static async Task EnsureWaterOccasionsForPlanAsync(
        ApplicationDbContext db,
        Guid planId,
        int assessmentWaterTargetMl,
        CancellationToken cancellationToken)
    {
        var days = await db.PlanDays
            .Where(day => day.PlanID == planId)
            .ToListAsync(cancellationToken);
        if (days.Count == 0)
        {
            return;
        }

        var dayIds = days.Select(day => day.PlanDayID).ToList();
        var existing = await db.ScheduledWaterIntakes
            .Where(item => dayIds.Contains(item.PlanDayID))
            .Select(item => item.PlanDayID)
            .Distinct()
            .ToListAsync(cancellationToken);
        var withIntakes = existing.ToHashSet();
        foreach (var day in days)
        {
            if (withIntakes.Contains(day.PlanDayID))
            {
                continue;
            }

            SeedWaterOccasions(
                db,
                day.PlanDayID,
                WaterOccasionSchedule.ResolveTargetMl(day.WaterTargetMl, assessmentWaterTargetMl));
        }
    }

    private async Task<WaterIntakeStatusResponse> BuildDayWaterAsync(
        ApplicationDbContext db,
        PlanDay day,
        int assessmentWaterTargetMl,
        CancellationToken cancellationToken)
    {
        var targetMl = WaterOccasionSchedule.ResolveTargetMl(day.WaterTargetMl, assessmentWaterTargetMl);
        var intakes = await db.ScheduledWaterIntakes.AsNoTracking()
            .Where(item => item.PlanDayID == day.PlanDayID)
            .OrderBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);
        var logIds = intakes.Where(item => item.WaterLogID is not null).Select(item => item.WaterLogID!.Value).ToList();
        var logs = logIds.Count == 0
            ? new Dictionary<Guid, WaterLog>()
            : await db.WaterLogs.AsNoTracking()
                .Where(item => logIds.Contains(item.WaterLogID))
                .ToDictionaryAsync(item => item.WaterLogID, cancellationToken);

        return new WaterIntakeStatusResponse
        {
            PlanDayId = day.PlanDayID,
            Date = day.PlanDate,
            Water = BuildWaterProgress(targetMl, intakes, logs)
        };
    }

    private static DayWaterProgressResponse BuildWaterProgress(
        int targetMl,
        IReadOnlyList<ScheduledWaterIntake> intakes,
        IReadOnlyDictionary<Guid, WaterLog> logs)
    {
        var ordered = intakes.OrderBy(item => item.SortOrder).ToList();
        var consumed = ordered
            .Where(item => item.Status == "Completed" && item.WaterLogID is Guid logId && logs.ContainsKey(logId))
            .Sum(item => logs[item.WaterLogID!.Value].AmountMl);
        var planned = ordered.Where(item => item.Status != "Completed").ToList();
        var plannedAmounts = WaterOccasionSchedule.PortionAmountsMlForCount(
            Math.Max(0, targetMl - consumed),
            planned.Count);
        var plannedIndex = 0;
        var rows = ordered.Select(item =>
        {
            int amount;
            if (item.WaterLogID is Guid logId && logs.TryGetValue(logId, out var log))
            {
                amount = log.AmountMl;
            }
            else if (item.Status != "Completed")
            {
                amount = plannedIndex < plannedAmounts.Length ? plannedAmounts[plannedIndex] : 0;
                plannedIndex++;
            }
            else
            {
                amount = WaterOccasionSchedule.AmountForSortOrder(targetMl, item.SortOrder);
            }

            return new ScheduledWaterIntakeResponse
            {
                ScheduledWaterId = item.ScheduledWaterID,
                SortOrder = item.SortOrder,
                Status = item.Status,
                CompletedAt = item.CompletedAt,
                AmountMl = amount,
                WaterLogId = item.WaterLogID
            };
        }).ToList();

        var remaining = Math.Max(0, targetMl - consumed);
        return new DayWaterProgressResponse
        {
            TargetMl = targetMl,
            ConsumedMl = consumed,
            RemainingMl = remaining,
            CompletedCount = rows.Count(item => item.Status == "Completed"),
            TotalCount = rows.Count,
            Intakes = rows
        };
    }

    private static async Task<Dictionary<Guid, List<MealOptionResponse>>> LoadOptionsAsync(
        ApplicationDbContext db,
        Guid slotId,
        IReadOnlySet<Guid> favoriteMealIds,
        CancellationToken cancellationToken)
    {
        var batch = new QueryBatch(db);
        var reads = new OptionReads(batch, db, db.MealOptions.AsNoTracking().Where(option => option.SlotID == slotId));
        await batch.ExecuteAsync(cancellationToken);
        return BuildOptions(reads, favoriteMealIds);
    }

    private sealed record MealCuisineName(Guid MealId, string Name);

    private sealed record MealIngredientCount(Guid MealId, int Count);

    private sealed class OptionReads(QueryBatch batch, ApplicationDbContext db, IQueryable<MealOption> options)
    {
        public QueryBatch.Result<MealOption> Options { get; } = batch.Add(options);

        public QueryBatch.Result<Meal> Meals { get; } = batch.Add(options
            .Join(db.Meals.AsNoTracking(), option => option.MealID, meal => meal.MealID, (_, meal) => meal)
            .Distinct());

        public QueryBatch.Result<MealCuisineName> Cuisines { get; } = batch.Add(
            from mealId in options.Select(option => option.MealID).Distinct()
            join link in db.MealCuisines.AsNoTracking() on mealId equals link.MealID
            join cuisine in db.Cuisines.AsNoTracking() on link.CuisineID equals cuisine.CuisineID
            select new MealCuisineName(link.MealID, cuisine.Name),
            row => new MealCuisineName(row.GetGuid(0), row.GetString(1)));

        public QueryBatch.Result<MealIngredientCount> Ingredients { get; } = batch.Add(
            options.Select(option => option.MealID).Distinct()
                .Join(db.MealIngredients.AsNoTracking().Where(item => item.QuantityGrams > 0), mealId => mealId, item => item.MealID, (_, item) => item)
                .GroupBy(item => item.MealID)
                .Select(group => new MealIngredientCount(group.Key, group.Count())),
            row => new MealIngredientCount(row.GetGuid(0), row.GetInt32(1)));
    }

    private static Dictionary<Guid, List<MealOptionResponse>> BuildOptions(OptionReads reads, IReadOnlySet<Guid> favoriteMealIds)
    {
        var rows = reads.Options.Rows
            .Join(reads.Meals.Rows, option => option.MealID, meal => meal.MealID, (option, meal) => new { option.SlotID, option.OptionRank, Meal = meal });
        var cuisinesByMeal = reads.Cuisines.Rows.ToLookup(item => item.MealId, item => item.Name);
        var withRecipes = HomeCookingService.EligibleMealIds(
            reads.Meals.Rows, reads.Ingredients.Rows.ToDictionary(item => item.MealId, item => item.Count));

        return rows
            .GroupBy(row => row.SlotID)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(row => row.OptionRank)
                    .Select(row => new MealOptionResponse
                    {
                        MealId = row.Meal.MealID,
                        Rank = row.OptionRank,
                        Name = row.Meal.Name,
                        Calories = row.Meal.Calories,
                        ProteinG = row.Meal.ProteinG,
                        CarbsG = row.Meal.CarbsG,
                        FatG = row.Meal.FatG,
                        ServingSize = row.Meal.ServingSize,
                        Cuisines = cuisinesByMeal[row.Meal.MealID].OrderBy(name => name).ToList(),
                        IsFavorite = favoriteMealIds.Contains(row.Meal.MealID),
                        HasRecipe = withRecipes.Contains(row.Meal.MealID)
                    })
                    .ToList());
    }

    private static MealSlotResponse ToSlotResponse(MealSlot slot, Dictionary<Guid, List<MealOptionResponse>> options) => new()
    {
        SlotId = slot.SlotID,
        SlotType = slot.SlotType,
        Status = slot.Status,
        SelectedMealId = slot.SelectedMealID,
        Options = options.GetValueOrDefault(slot.SlotID) ?? [],
        PreparationMode = slot.PreparationMode
    };

    private static int SlotOrder(string slotType) => slotType switch
    {
        "Breakfast" => 0,
        "Lunch" => 2,
        "Snack" => 3,
        "Dinner" => 4,
        "Drink" => 5,
        _ => 6
    };
}
