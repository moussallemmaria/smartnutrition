using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-029 Progress Analytics + FR-049 Progress Tracking + FR-050 daily nutrition series for visualization.
/// Free Basic / Premium Detailed via PlanAccess.ProgressAnalytics.
/// Tracking history (weight, measurements, assessments, steps, workouts, meals, nutrition, water)
/// is returned for entitled users on both tiers. Detailed analytics remain Premium-only.
/// Never invents measurements or fills gaps with fabricated values.
/// </summary>
public sealed class ProgressAnalyticsService
{
    public const int DefaultWindowDays = 7;
    public const int MaxWindowDays = 90;
    public const int MaxWeightHistoryPoints = 60;
    public const int MaxActivityPoints = 30;
    public const int MaxAssessmentPoints = 20;
    public static readonly int[] SupportedWindowDays = [7, 30, 90];

    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;

    public ProgressAnalyticsService(
        IUserDatabase database,
        TimeProvider clock,
        IPlanAccessLoader planAccess)
    {
        _database = database;
        _clock = clock;
        _planAccess = planAccess;
    }

    public async Task<MealPlanResult<ProgressAccessResponse>> GetAccessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<ProgressAccessResponse>.Fail(gate.Value);
        }

        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<ProgressAccessResponse>.Ok(access);
    }

    public async Task<MealPlanResult<ProgressAnalyticsResponse>> GetAnalyticsAsync(
        Guid userId,
        int? windowDays,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        // NFR-002: every statement is a network round trip. The user and profile come first, then the plan; everything
        // else is independent of each other and travels in one message.
        var owner = await db.Users.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => new
            {
                item.Role,
                Profile = db.UserProfiles.FirstOrDefault(row => row.UserID == item.UserID),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (GateFor(owner is not null, owner?.Role) is { } gate)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<ProgressAnalyticsResponse>.Fail(gate);
        }

        var profile = owner!.Profile;
        var timeZone = string.IsNullOrWhiteSpace(profile?.TimeZone) ? "UTC" : profile!.TimeZone!;
        var zone = FindZone(timeZone);
        var today = Today(zone);
        var planAccess = await _planAccess.LoadAsync(db, userId, today, cancellationToken);
        var feature = planAccess.For(DomainRules.Features.ProgressAnalytics);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<ProgressAnalyticsResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Progress analytics is not available on your current plan.");
        }

        var days = NormalizeWindowDays(windowDays);
        var access = AccessOf(planAccess);
        var isDetailed = access.IsDetailed;
        var windowStart = today.AddDays(-(days - 1));
        var windowEnd = today;

        // Pad the UTC query by one day, then keep rows whose local calendar date falls in the window.
        var utcPadStart = windowStart.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var utcPadEnd = windowEnd.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var batch = new QueryBatch(db);
        var ownProgress = db.ProgressRecords.AsNoTracking().Where(item => item.UserID == userId);
        var progressRead = batch.Add(ownProgress.OrderBy(item => item.RecordedOn));
        var measurementsRead = batch.Add(db.ProgressMeasurements.AsNoTracking()
            .Where(item => ownProgress.Any(progress => progress.ProgressID == item.ProgressID)));
        var assessmentsRead = batch.Add(db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt));
        var paddedFoodLogs = db.FoodLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ConsumedAt >= utcPadStart
                && item.ConsumedAt < utcPadEnd);
        var foodLogsRead = batch.Add(paddedFoodLogs);
        // FR-043. Plan FoodLogs count only for Completed slots; Manual/AI always count.
        // Unconfirmed food-photo analyses never create countable FoodLogs until confirm.
        var completedSlotsRead = batch.Add(
            ConsumedFoodLogFilter.CompletedPlanSlotIds(db, userId)
                .Where(slotId => paddedFoodLogs.Any(log => log.MealSlotID == slotId)),
            row => row.GetGuid(0));
        var waterLogsRead = batch.Add(db.WaterLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ConsumedAt >= utcPadStart
                && item.ConsumedAt < utcPadEnd));
        var activityLogsRead = batch.Add(db.ActivityLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ActivityDate >= windowStart
                && item.ActivityDate <= windowEnd)
            .OrderByDescending(item => item.ActivityDate)
            .ThenByDescending(item => item.ActivityID));

        var planDays =
            from plan in db.MealPlans.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on plan.PlanID equals day.PlanID
            where plan.UserID == userId
                && day.PlanDate >= windowStart
                && day.PlanDate <= windowEnd
                && day.PlanDate <= today
                // FR-082. An expired plan's days from its expiry day on are not schedule any more,
                // except an expiry day that already has logged meals (the replacement starts tomorrow).
                && (plan.Status != "Expired"
                    || plan.ExpiredOn == null
                    || day.PlanDate < plan.ExpiredOn
                    || (day.PlanDate == plan.ExpiredOn
                        && db.MealSlots.Any(logged => logged.PlanDayID == day.PlanDayID
                            && (logged.Status == "Completed" || logged.Status == "Skipped"))))
            select day;
        var planDaysRead = batch.Add(planDays);
        // FR-057. Free days have no meal schedule, so they never count as missed meals.
        var slotsRead = batch.Add(db.MealSlots.AsNoTracking()
            .Where(slot => planDays.Any(day => day.PlanDayID == slot.PlanDayID && !day.IsFlexibleDay)));

        var ownBodies = db.BodyAssessments.AsNoTracking().Where(item => item.UserID == userId);
        var bodiesRead = batch.Add(ownBodies
            .OrderByDescending(item => item.CreatedAt)
            .Take(MaxAssessmentPoints));
        var photoCountsRead = batch.Add(
            db.MediaFiles.AsNoTracking()
                .Where(item => item.BodyAssessmentID != null
                    && ownBodies.Any(body => body.BodyAssessmentID == item.BodyAssessmentID)
                    && item.MediaType == "BodyPhoto")
                .GroupBy(item => item.BodyAssessmentID!.Value)
                .Select(group => new CountById(group.Key, group.Count())),
            row => new CountById(row.GetGuid(0), row.GetInt32(1)));
        var pendingCleanupCountsRead = batch.Add(
            db.BodyPhotoStorageCleanups.AsNoTracking()
                .Where(item => ownBodies.Any(body => body.BodyAssessmentID == item.BodyAssessmentID)
                    && item.Status == BodyPhotoCleanupStatuses.Pending)
                .GroupBy(item => item.BodyAssessmentID)
                .Select(group => new CountById(group.Key, group.Count())),
            row => new CountById(row.GetGuid(0), row.GetInt32(1)));

        // FR-081: the user's own goal changes (user-scoped database and an explicit owner filter).
        var goalChangesRead = batch.Add(db.GoalChanges.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderBy(item => item.ChangedAt));
        var totalsRead = batch.Add(
            db.Users.AsNoTracking()
                .Where(item => item.UserID == userId)
                .Select(item => new LogTotals(
                    db.FoodLogs.Count(log => log.UserID == userId),
                    db.WaterLogs.Count(log => log.UserID == userId),
                    db.ActivityLogs.Count(log => log.UserID == userId))),
            row => new LogTotals(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2)));

        await batch.ExecuteAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var progressRecords = progressRead.Rows;
        var measurements = measurementsRead.Rows;
        var assessments = assessmentsRead.Rows;
        var assessment = assessments.FirstOrDefault();
        var foodLogsInWindow = foodLogsRead.Rows
            .Where(item =>
            {
                var local = LocalDate(item.ConsumedAt, zone);
                return local >= windowStart && local <= windowEnd;
            })
            .ToList();
        var foodLogs = ConsumedFoodLogFilter.FilterCountable(foodLogsInWindow, completedSlotsRead.Rows.ToHashSet()).ToList();
        var waterLogs = waterLogsRead.Rows
            .Where(item =>
            {
                var local = LocalDate(item.ConsumedAt, zone);
                return local >= windowStart && local <= windowEnd;
            })
            .ToList();
        var activityLogs = activityLogsRead.Rows;
        var planDateByDayId = planDaysRead.Rows.ToDictionary(item => item.PlanDayID, item => item.PlanDate);
        var adherenceRows = slotsRead.Rows
            .Where(slot => planDateByDayId.ContainsKey(slot.PlanDayID))
            .Select(slot => (PlanDate: planDateByDayId[slot.PlanDayID], slot.Status))
            .ToList();
        var waterTargetByDate = planDaysRead.Rows
            .GroupBy(item => item.PlanDate)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => item.WaterTargetMl).FirstOrDefault(value => value is not null));
        var bodyAssessments = bodiesRead.Rows;
        var photoCounts = photoCountsRead.Rows.ToDictionary(item => item.Id, item => item.Count);
        var pendingCleanupCounts = pendingCleanupCountsRead.Rows.ToDictionary(item => item.Id, item => item.Count);
        var goalChanges = goalChangesRead.Rows;
        var (foodLogCountAll, waterLogCountAll, activityLogCountAll) = totalsRead.Rows.SingleOrDefault() ?? new LogTotals(0, 0, 0);

        var goal = profile?.Goal;
        var notes = new List<string>
        {
            $"Analytics window is the last {days} local day(s) ending {windowEnd:yyyy-MM-dd} ({timeZone}).",
            "Only recorded values are shown. Missing nutrition, activity, water, or progress data is never invented.",
        };

        var basicAdherence = SummarizeAdherence(adherenceRows.Select(item => item.Status));
        var latestProgress = progressRecords.LastOrDefault(item => item.WeightKg is not null)
            ?? progressRecords.LastOrDefault();
        var baselineProgress = progressRecords.FirstOrDefault(item => item.WeightKg is not null);
        var latestWeight = latestProgress?.WeightKg ?? profile?.WeightKg;
        var weightSource = latestProgress?.WeightKg is not null
            ? "progress"
            : profile?.WeightKg is not null ? "profile" : null;
        var baselineWeight = baselineProgress?.WeightKg ?? (weightSource == "profile" ? null : profile?.WeightKg);
        decimal? weightChange = null;
        if (latestWeight is decimal latest && baselineWeight is decimal baseline && latestProgress is not null && baselineProgress is not null
            && latestProgress.ProgressID != baselineProgress.ProgressID)
        {
            weightChange = decimal.Round(latest - baseline, 2, MidpointRounding.AwayFromZero);
        }

        var basicNotes = new List<string>();
        if (latestWeight is null)
        {
            basicNotes.Add("No weight is recorded yet. Add a progress weight or complete your profile weight.");
        }

        if (assessment is null)
        {
            basicNotes.Add("No nutrition assessment is available yet, so targets cannot be shown.");
        }

        if (basicAdherence.TotalSlots == 0)
        {
            basicNotes.Add("No meal-plan slots fall in this window, so meal adherence is empty.");
        }

        if (foodLogCountAll + waterLogCountAll + activityLogCountAll + progressRecords.Count == 0)
        {
            basicNotes.Add("No tracking or progress rows exist for this account yet.");
        }

        var basic = new ProgressBasicSummary
        {
            LatestWeightKg = latestWeight,
            WeightSource = weightSource,
            WeightRecordedOn = latestProgress?.WeightKg is not null ? latestProgress.RecordedOn : null,
            BaselineWeightKg = baselineWeight,
            WeightChangeKg = weightChange,
            LatestAssessment = assessment is null
                ? null
                : new ProgressAssessmentSnapshot
                {
                    AssessedAt = assessment.AssessedAt,
                    EstimatedBmi = assessment.EstimatedBMI,
                    CalorieTarget = assessment.CalorieTarget,
                    ProteinTargetG = assessment.ProteinTargetG,
                    CarbTargetG = assessment.CarbTargetG,
                    FatTargetG = assessment.FatTargetG,
                    WaterTargetMl = assessment.WaterTargetMl,
                    NutritionalDirection = assessment.NutritionalDirection,
                },
            TrackingCounts = new ProgressTrackingCounts
            {
                FoodLogCount = foodLogCountAll,
                WaterLogCount = waterLogCountAll,
                ActivityLogCount = activityLogCountAll,
                ProgressRecordCount = progressRecords.Count,
            },
            MealAdherence = basicAdherence,
            Notes = basicNotes,
        };

        var tracking = BuildTracking(
            progressRecords,
            measurements,
            foodLogs,
            waterLogs,
            waterTargetByDate,
            activityLogs,
            adherenceRows,
            assessments,
            bodyAssessments,
            photoCounts,
            pendingCleanupCounts,
            assessment,
            zone,
            windowStart,
            windowEnd,
            days);

        ProgressDetailedAnalytics? detailed = null;
        if (isDetailed)
        {
            detailed = BuildDetailed(tracking, goal, weightChange, days);
            notes.Add("Premium Detailed includes goal-progress interpretation on top of FR-049 tracking history.");
        }
        else
        {
            notes.Add("Free Basic includes FR-049 recorded progress history. Premium Detailed adds goal-progress interpretation.");
        }

        return MealPlanResult<ProgressAnalyticsResponse>.Ok(new ProgressAnalyticsResponse
        {
            Access = access,
            GeneratedAt = _clock.GetUtcNow(),
            TimeZone = timeZone,
            WindowStart = windowStart,
            WindowEnd = windowEnd,
            WindowDays = days,
            SupportedWindowDays = SupportedWindowDays,
            Goal = goal,
            GoalLabel = GoalLabel(goal),
            Basic = basic,
            Tracking = tracking,
            Detailed = detailed,
            Notes = notes,
            UpgradePrompt = isDetailed
                ? null
                : "Upgrade to Premium for detailed goal-progress interpretation across recorded weight history.",
            GoalProgress = BuildGoalProgress(goal, goalChanges, progressRecords, zone),
        });
    }

    private static ProgressTrackingHistory BuildTracking(
        IReadOnlyList<ProgressRecord> progressRecords,
        IReadOnlyList<ProgressMeasurement> measurements,
        IReadOnlyList<FoodLog> foodLogs,
        IReadOnlyList<WaterLog> waterLogs,
        IReadOnlyDictionary<DateOnly, int?> waterTargetByDate,
        IReadOnlyList<ActivityLog> activityLogs,
        IReadOnlyList<(DateOnly PlanDate, string Status)> slotRows,
        IReadOnlyList<NutritionAssessment> assessments,
        IReadOnlyList<BodyAssessment> bodyAssessments,
        IReadOnlyDictionary<Guid, int> photoCounts,
        IReadOnlyDictionary<Guid, int> pendingCleanupCounts,
        NutritionAssessment? latestAssessment,
        TimeZoneInfo zone,
        DateOnly windowStart,
        DateOnly windowEnd,
        int windowDays)
    {
        var trackingNotes = new List<string>();
        var weightHistory = progressRecords
            .Where(item => item.WeightKg is not null)
            .Select(item => new ProgressWeightPoint
            {
                RecordedOn = item.RecordedOn,
                WeightKg = item.WeightKg!.Value,
            })
            .TakeLast(MaxWeightHistoryPoints)
            .ToList();
        if (weightHistory.Count == 0)
        {
            trackingNotes.Add("No recorded progress weights are available yet.");
        }

        var progressById = progressRecords.ToDictionary(item => item.ProgressID);
        var measurementPoints = measurements
            .Where(item => progressById.ContainsKey(item.ProgressID))
            .Select(item => new ProgressMeasurementPoint
            {
                RecordedOn = progressById[item.ProgressID].RecordedOn,
                MeasurementName = item.MeasurementName,
                ValueCm = item.ValueCm,
            })
            .OrderBy(item => item.RecordedOn)
            .ThenBy(item => item.MeasurementName)
            .ToList();
        if (measurementPoints.Count == 0)
        {
            trackingNotes.Add("No body measurements are recorded yet.");
        }

        var nutritionAssessmentPoints = assessments
            .Where(item =>
            {
                var local = LocalDate(item.AssessedAt, zone);
                return local >= windowStart && local <= windowEnd;
            })
            .Take(MaxAssessmentPoints)
            .Select(item => new ProgressNutritionAssessmentPoint
            {
                AssessmentId = item.AssessmentID,
                AssessedAt = DateTime.SpecifyKind(item.AssessedAt, DateTimeKind.Utc),
                EstimatedBmi = item.EstimatedBMI,
                CalorieTarget = item.CalorieTarget,
                NutritionalDirection = item.NutritionalDirection,
            })
            .ToList();
        if (nutritionAssessmentPoints.Count == 0)
        {
            trackingNotes.Add("No nutrition assessments fall in this window.");
        }

        var bodyAssessmentPoints = bodyAssessments
            .Where(item =>
            {
                var local = LocalDate(item.CreatedAt, zone);
                return local >= windowStart && local <= windowEnd;
            })
            .Select(item =>
            {
                var photoCount = photoCounts.GetValueOrDefault(item.BodyAssessmentID);
                var pending = pendingCleanupCounts.GetValueOrDefault(item.BodyAssessmentID);
                var summary = string.IsNullOrWhiteSpace(item.EstimateSummary) ? null : item.EstimateSummary.Trim();
                return new ProgressBodyAssessmentPoint
                {
                    BodyAssessmentId = item.BodyAssessmentID,
                    CreatedAt = DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc),
                    EstimateSummary = summary,
                    IsSimulated = summary is not null
                        && summary.Contains("SIMULATED", StringComparison.OrdinalIgnoreCase),
                    PhotoRetentionStatus = BodyPhotoRetentionStatuses.Resolve(item, photoCount, pending),
                    HasBodyPhotos = photoCount > 0,
                    PhotoCount = photoCount,
                };
            })
            .ToList();
        if (bodyAssessmentPoints.Count == 0)
        {
            trackingNotes.Add("No body assessments fall in this window.");
        }

        var incompleteNutrition = foodLogs.Any(item =>
            item.EstimatedCalories is null
            || item.ProteinG is null
            || item.CarbsG is null
            || item.FatG is null);
        var daysWithFood = foodLogs
            .Select(item => LocalDate(item.ConsumedAt, zone))
            .Distinct()
            .Count();
        var nutrition = new ProgressNutritionIntake
        {
            DaysWithLogs = daysWithFood,
            FoodLogCount = foodLogs.Count,
            TotalCalories = SumOrNull(foodLogs.Select(item => item.EstimatedCalories)),
            AverageCalories = AvgOrNull(foodLogs.Select(item => item.EstimatedCalories), daysWithFood),
            TotalProteinG = SumOrNull(foodLogs.Select(item => item.ProteinG)),
            AverageProteinG = AvgOrNull(foodLogs.Select(item => item.ProteinG), daysWithFood),
            TotalCarbsG = SumOrNull(foodLogs.Select(item => item.CarbsG)),
            AverageCarbsG = AvgOrNull(foodLogs.Select(item => item.CarbsG), daysWithFood),
            TotalFatG = SumOrNull(foodLogs.Select(item => item.FatG)),
            AverageFatG = AvgOrNull(foodLogs.Select(item => item.FatG), daysWithFood),
            CalorieTarget = latestAssessment?.CalorieTarget,
            ProteinTargetG = latestAssessment?.ProteinTargetG,
            CarbTargetG = latestAssessment?.CarbTargetG,
            FatTargetG = latestAssessment?.FatTargetG,
            HasIncompleteNutritionData = incompleteNutrition || foodLogs.Count == 0,
        };
        if (foodLogs.Count == 0)
        {
            trackingNotes.Add("No countable food logs fall in this window, so nutrition intake is empty.");
        }
        else if (incompleteNutrition)
        {
            trackingNotes.Add("Some food logs are missing calories or macronutrients; totals only include recorded values.");
        }

        var nutritionByDay = foodLogs
            .GroupBy(item => LocalDate(item.ConsumedAt, zone))
            .OrderBy(group => group.Key)
            .Select(group => new ProgressNutritionDay
            {
                Date = group.Key,
                FoodLogCount = group.Count(),
                Calories = SumOrNull(group.Select(item => item.EstimatedCalories)),
                ProteinG = SumOrNull(group.Select(item => item.ProteinG)),
                CarbsG = SumOrNull(group.Select(item => item.CarbsG)),
                FatG = SumOrNull(group.Select(item => item.FatG)),
            })
            .ToList();

        var waterByLocalDay = waterLogs
            .GroupBy(item => LocalDate(item.ConsumedAt, zone))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.AmountMl));
        var waterDays = waterByLocalDay.Count;
        var waterTotal = waterByLocalDay.Values.Sum();
        var water = new ProgressWaterSummary
        {
            TotalMl = waterTotal,
            DaysWithLogs = waterDays,
            AverageMl = waterDays > 0 ? (int)Math.Round(waterTotal / (double)waterDays) : null,
            WaterTargetMl = latestAssessment?.WaterTargetMl,
            IsEmpty = waterLogs.Count == 0,
        };
        var waterByDay = waterByLocalDay.Keys
            .Union(waterTargetByDate.Keys)
            .Where(day => day >= windowStart && day <= windowEnd)
            .OrderBy(day => day)
            .Select(day =>
            {
                var consumed = waterByLocalDay.GetValueOrDefault(day);
                waterTargetByDate.TryGetValue(day, out var target);
                int? remaining = target is int targetMl
                    ? Math.Max(0, targetMl - consumed)
                    : null;
                return new ProgressWaterDay
                {
                    Date = day,
                    ConsumedMl = consumed,
                    TargetMl = target,
                    RemainingMl = remaining,
                };
            })
            .Where(item => item.ConsumedMl > 0 || item.TargetMl is not null)
            .ToList();
        if (water.IsEmpty)
        {
            trackingNotes.Add("No completed water intake falls in this window.");
        }

        var stepLogs = activityLogs
            .Where(item => string.Equals(item.ActivityType, DomainRules.ActivityTypes.Steps, StringComparison.Ordinal))
            .ToList();
        var workouts = activityLogs
            .Where(item => !string.Equals(item.ActivityType, DomainRules.ActivityTypes.Steps, StringComparison.Ordinal))
            .ToList();
        static ProgressActivityPoint MapActivity(ActivityLog item) => new()
        {
            ActivityDate = item.ActivityDate,
            ActivityType = item.ActivityType,
            Source = item.Source,
            DurationMinutes = item.DurationMinutes,
            Steps = item.Steps,
        };
        var activity = new ProgressActivitySummary
        {
            ActivityDayCount = activityLogs.Select(item => item.ActivityDate).Distinct().Count(),
            TotalSteps = stepLogs.Where(item => item.Steps is not null).Sum(item => item.Steps!.Value),
            StepDayCount = stepLogs.Select(item => item.ActivityDate).Distinct().Count(),
            WorkoutCount = workouts.Count,
            RecentSteps = stepLogs.Take(MaxActivityPoints).Select(MapActivity).ToList(),
            RecentWorkouts = workouts.Take(MaxActivityPoints).Select(MapActivity).ToList(),
            RecentActivities = activityLogs.Take(MaxActivityPoints).Select(MapActivity).ToList(),
        };
        if (activityLogs.Count == 0)
        {
            trackingNotes.Add("No activity or workout logs fall in this window.");
        }

        var adherence = SummarizeAdherence(slotRows.Select(item => item.Status));
        var byDay = slotRows
            .GroupBy(item => item.PlanDate)
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                var summary = SummarizeAdherence(group.Select(item => item.Status));
                return new ProgressAdherenceDay
                {
                    PlanDate = group.Key,
                    CompletedSlots = summary.CompletedSlots,
                    SkippedSlots = summary.SkippedSlots,
                    PlannedSlots = summary.PlannedSlots,
                };
            })
            .ToList();
        if (adherence.TotalSlots == 0)
        {
            trackingNotes.Add("No meal-plan slots in this window contribute to adherence.");
        }

        trackingNotes.Add(
            $"Tracking window is the last {windowDays} local day(s). Weight and measurement history may include earlier progress records when available. Body photographs stay private; open AI Assessment for secured photo access.");

        return new ProgressTrackingHistory
        {
            WeightHistory = weightHistory,
            Measurements = measurementPoints,
            NutritionAssessments = nutritionAssessmentPoints,
            BodyAssessments = bodyAssessmentPoints,
            Nutrition = nutrition,
            NutritionByDay = nutritionByDay,
            Water = water,
            WaterByDay = waterByDay,
            Activity = activity,
            MealAdherence = adherence,
            MealAdherenceByDay = byDay,
            Notes = trackingNotes,
        };
    }

    private static ProgressDetailedAnalytics BuildDetailed(
        ProgressTrackingHistory tracking,
        string? goal,
        decimal? weightChange,
        int windowDays)
    {
        var detailedNotes = new List<string>(tracking.Notes);
        var goalInsight = BuildGoalInsight(goal, weightChange);
        if (!goalInsight.HasEnoughData)
        {
            detailedNotes.Add(goalInsight.Interpretation ?? "Goal progress needs more recorded weight history.");
        }

        detailedNotes.Add(
            $"Detailed aggregates use a {windowDays}-day window. Weight history may include earlier progress records when available.");

        return new ProgressDetailedAnalytics
        {
            WeightHistory = tracking.WeightHistory,
            Measurements = tracking.Measurements,
            Nutrition = tracking.Nutrition,
            Water = tracking.Water,
            Activity = tracking.Activity,
            MealAdherence = tracking.MealAdherence,
            MealAdherenceByDay = tracking.MealAdherenceByDay,
            GoalProgress = goalInsight,
            Notes = detailedNotes,
        };
    }

    public const int MaxGoalHistoryPeriods = 20;

    /// <summary>
    /// FR-081. Splits recorded progress weights into goal periods using GoalChanges (local calendar dates). A record on
    /// the day of a change belongs to the new goal. Nothing is estimated: periods without two weights say so.
    /// </summary>
    internal static ProgressGoalProgress BuildGoalProgress(
        string? currentGoal,
        IReadOnlyList<GoalChange> goalChanges,
        IReadOnlyList<ProgressRecord> progressRecords,
        TimeZoneInfo zone)
    {
        var weights = progressRecords
            .Where(item => item.WeightKg is not null)
            .OrderBy(item => item.RecordedOn)
            .ToList();
        var changes = goalChanges.OrderBy(item => item.ChangedAt).ToList();
        var bounds = changes
            .Select(item => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(item.ChangedAt, DateTimeKind.Utc), zone)))
            .ToList();

        var periods = new List<ProgressGoalPeriod>();
        for (var index = 0; index <= changes.Count; index++)
        {
            var isCurrent = index == changes.Count;
            var goal = isCurrent ? currentGoal : (index == 0 ? changes[0].PreviousGoal : changes[index - 1].NewGoal);
            DateOnly? start = index == 0 ? null : bounds[index - 1];
            DateOnly? endExclusive = isCurrent ? null : bounds[index];
            if (!isCurrent && start is not null && endExclusive is not null && endExclusive <= start)
            {
                continue; // Two changes on the same local day: the earlier one held no day of its own.
            }

            periods.Add(BuildPeriod(goal, start, endExclusive, isCurrent, weights));
        }

        var current = periods[^1];
        var history = periods.Take(periods.Count - 1).Reverse().Take(MaxGoalHistoryPeriods).ToList();
        return new ProgressGoalProgress { Current = current, History = history };
    }

    private static ProgressGoalPeriod BuildPeriod(
        string? goal,
        DateOnly? start,
        DateOnly? endExclusive,
        bool isCurrent,
        IReadOnlyList<ProgressRecord> weights)
    {
        var inside = weights
            .Where(item => (start is null || item.RecordedOn >= start) && (endExclusive is null || item.RecordedOn < endExclusive))
            .ToList();
        var before = start is null ? null : weights.LastOrDefault(item => item.RecordedOn < start);
        var startRecord = before ?? inside.FirstOrDefault();
        var latestRecord = inside.LastOrDefault();
        decimal? change = startRecord is not null && latestRecord is not null && startRecord.ProgressID != latestRecord.ProgressID
            ? decimal.Round(latestRecord.WeightKg!.Value - startRecord.WeightKg!.Value, 2, MidpointRounding.AwayFromZero)
            : null;
        var insight = BuildGoalInsight(goal, change);
        return new ProgressGoalPeriod
        {
            Goal = goal,
            GoalLabel = GoalLabel(goal),
            StartedOn = start,
            EndedOn = endExclusive?.AddDays(-1),
            IsCurrent = isCurrent,
            StartWeightKg = startRecord?.WeightKg,
            LatestWeightKg = latestRecord?.WeightKg,
            WeightChangeKg = change,
            WeightRecordCount = inside.Count,
            Interpretation = insight.Interpretation,
            HasEnoughData = insight.HasEnoughData,
        };
    }

    private static ProgressGoalInsight BuildGoalInsight(string? goal, decimal? weightChange)
    {
        var label = GoalLabel(goal);
        if (weightChange is null || string.IsNullOrWhiteSpace(goal))
        {
            return new ProgressGoalInsight
            {
                Goal = goal,
                GoalLabel = label,
                WeightChangeKg = weightChange,
                Interpretation = string.IsNullOrWhiteSpace(goal)
                    ? "Set a nutrition goal on your profile to interpret weight progress."
                    : "At least two recorded progress weights are needed to interpret goal progress.",
                HasEnoughData = false,
            };
        }

        var delta = weightChange.Value;
        var abs = Math.Abs(delta);
        string interpretation = goal switch
        {
            "LoseWeight" when delta < 0 =>
                $"Recorded weight is down {abs:0.##} kg, which aligns with a lose-weight goal.",
            "LoseWeight" when delta > 0 =>
                $"Recorded weight is up {abs:0.##} kg relative to the earliest progress weight.",
            "LoseWeight" => "Recorded weight is unchanged across progress records.",
            "GainWeight" when delta > 0 =>
                $"Recorded weight is up {abs:0.##} kg, which aligns with a gain-weight goal.",
            "GainWeight" when delta < 0 =>
                $"Recorded weight is down {abs:0.##} kg relative to the earliest progress weight.",
            "GainWeight" => "Recorded weight is unchanged across progress records.",
            "MaintainWeight" when abs <= 0.5m =>
                $"Recorded weight changed by {delta:0.##} kg, near maintain-weight stability.",
            "MaintainWeight" =>
                $"Recorded weight changed by {delta:0.##} kg across progress records.",
            "ImproveBodyComposition" =>
                $"Recorded weight changed by {delta:0.##} kg. Body-composition goals also depend on measurements and training logs when present.",
            _ => $"Recorded weight changed by {delta:0.##} kg across progress records.",
        };

        return new ProgressGoalInsight
        {
            Goal = goal,
            GoalLabel = label,
            WeightChangeKg = delta,
            Interpretation = interpretation,
            HasEnoughData = true,
        };
    }

    private static ProgressAdherenceSummary SummarizeAdherence(IEnumerable<string> statuses)
    {
        var list = statuses.ToList();
        var completed = list.Count(status => string.Equals(status, "Completed", StringComparison.Ordinal));
        var skipped = list.Count(status => string.Equals(status, "Skipped", StringComparison.Ordinal));
        var planned = list.Count(status => string.Equals(status, "Planned", StringComparison.Ordinal));
        var total = completed + skipped + planned;
        decimal? rate = total > 0
            ? decimal.Round(100m * completed / total, 1, MidpointRounding.AwayFromZero)
            : null;
        return new ProgressAdherenceSummary
        {
            CompletedSlots = completed,
            SkippedSlots = skipped,
            PlannedSlots = planned,
            TotalSlots = total,
            CompletionRatePercent = rate,
        };
    }

    private static decimal? SumOrNull(IEnumerable<decimal?> values)
    {
        var present = values.Where(item => item is not null).Select(item => item!.Value).ToList();
        return present.Count == 0 ? null : decimal.Round(present.Sum(), 1, MidpointRounding.AwayFromZero);
    }

    private static decimal? AvgOrNull(IEnumerable<decimal?> values, int divisor)
    {
        var present = values.Where(item => item is not null).Select(item => item!.Value).ToList();
        if (present.Count == 0 || divisor <= 0)
        {
            return null;
        }

        return decimal.Round(present.Sum() / divisor, 1, MidpointRounding.AwayFromZero);
    }

    private static int NormalizeWindowDays(int? windowDays)
    {
        if (windowDays is null || windowDays <= 0)
        {
            return DefaultWindowDays;
        }

        return Math.Clamp(windowDays.Value, 1, MaxWindowDays);
    }

    private static string? GoalLabel(string? goal) => goal switch
    {
        "LoseWeight" => "Lose weight",
        "MaintainWeight" => "Maintain weight",
        "GainWeight" => "Gain weight",
        "ImproveBodyComposition" => "Improve body composition",
        _ => string.IsNullOrWhiteSpace(goal) ? null : goal,
    };

    private async Task<ProgressAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var planAccess = await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken);
        return AccessOf(planAccess);
    }

    private static ProgressAccessResponse AccessOf(PlanAccess planAccess)
    {
        var feature = planAccess.For(DomainRules.Features.ProgressAnalytics);
        return new ProgressAccessResponse
        {
            PlanCode = planAccess.PlanCode,
            IsPremium = planAccess.IsPremium,
            AccessMode = feature.AccessMode,
            IsDetailed = string.Equals(feature.AccessMode, DomainRules.AccessModes.Detailed, StringComparison.Ordinal),
        };
    }

    private static async Task<MealPlanOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        return GateFor(user is not null, user?.Role);
    }

    private static MealPlanOutcome? GateFor(bool exists, string? role)
    {
        if (!exists)
        {
            return MealPlanOutcome.NotFound;
        }

        return string.Equals(role, DomainRules.Roles.User, StringComparison.Ordinal) ? null : MealPlanOutcome.NotRegularUser;
    }

    private sealed record CountById(Guid Id, int Count);

    private sealed record LogTotals(int Food, int Water, int Activity);

    private async Task<DateOnly> TodayAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserID == userId)
            .Select(profile => profile.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);
        return Today(FindZone(timeZone));
    }

    private DateOnly Today(TimeZoneInfo zone)
    {
        var localNow = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), zone);
        return DateOnly.FromDateTime(localNow.DateTime);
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
                // Fall through to UTC.
            }
        }

        return TimeZoneInfo.Utc;
    }

    private static DateTime ToUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    private static DateOnly LocalDate(DateTime value, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ToUtc(value), zone));
}
