using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-029 Progress Analytics. Free Basic / Premium Detailed via PlanAccess.ProgressAnalytics.
/// Uses real ProgressRecords, FoodLogs, WaterLogs, ActivityLogs, meal-slot status, and assessments.
/// Never invents measurements or fills gaps with fabricated values.
/// </summary>
public sealed class ProgressAnalyticsService
{
    public const int DefaultWindowDays = 7;
    public const int MaxWindowDays = 90;
    public const int MaxWeightHistoryPoints = 60;
    public const int MaxActivityPoints = 20;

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

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<ProgressAnalyticsResponse>.Fail(gate.Value);
        }

        var feature = (await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken))
            .For(DomainRules.Features.ProgressAnalytics);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<ProgressAnalyticsResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Progress analytics is not available on your current plan.");
        }

        var days = NormalizeWindowDays(windowDays);
        var isDetailed = string.Equals(feature.AccessMode, DomainRules.AccessModes.Detailed, StringComparison.Ordinal);
        var access = await BuildAccessAsync(db, userId, cancellationToken);

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var timeZone = string.IsNullOrWhiteSpace(profile?.TimeZone) ? "UTC" : profile!.TimeZone!;
        var today = await TodayAsync(db, userId, cancellationToken);
        var windowStart = today.AddDays(-(days - 1));
        var windowEnd = today;

        var progressRecords = await db.ProgressRecords.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderBy(item => item.RecordedOn)
            .ToListAsync(cancellationToken);
        var progressIds = progressRecords.Select(item => item.ProgressID).ToList();
        var measurements = progressIds.Count == 0
            ? []
            : await db.ProgressMeasurements.AsNoTracking()
                .Where(item => progressIds.Contains(item.ProgressID))
                .ToListAsync(cancellationToken);

        var assessment = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .FirstOrDefaultAsync(cancellationToken);

        // Pad the UTC query by one day, then keep rows whose local calendar date falls in the window.
        var zone = FindZone(timeZone);
        var utcPadStart = windowStart.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var utcPadEnd = windowEnd.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var foodLogsRaw = await db.FoodLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ConsumedAt >= utcPadStart
                && item.ConsumedAt < utcPadEnd)
            .ToListAsync(cancellationToken);
        var waterLogsRaw = await db.WaterLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ConsumedAt >= utcPadStart
                && item.ConsumedAt < utcPadEnd)
            .ToListAsync(cancellationToken);
        var foodLogsInWindow = foodLogsRaw
            .Where(item =>
            {
                var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ToUtc(item.ConsumedAt), zone));
                return local >= windowStart && local <= windowEnd;
            })
            .ToList();
        // FR-043. Plan FoodLogs count only for Completed slots; Manual/AI always count.
        var completedPlanSlots = await ConsumedFoodLogFilter.LoadCompletedPlanSlotIdsAsync(
            db,
            userId,
            foodLogsInWindow.Select(item => item.MealSlotID),
            cancellationToken);
        var foodLogs = ConsumedFoodLogFilter.FilterCountable(foodLogsInWindow, completedPlanSlots).ToList();
        var waterLogs = waterLogsRaw
            .Where(item =>
            {
                var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ToUtc(item.ConsumedAt), zone));
                return local >= windowStart && local <= windowEnd;
            })
            .ToList();
        var activityLogs = await db.ActivityLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ActivityDate >= windowStart
                && item.ActivityDate <= windowEnd)
            .OrderByDescending(item => item.ActivityDate)
            .ToListAsync(cancellationToken);

        var slotRows = await (
            from plan in db.MealPlans.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on plan.PlanID equals day.PlanID
            join slot in db.MealSlots.AsNoTracking() on day.PlanDayID equals slot.PlanDayID
            where plan.UserID == userId
                && day.PlanDate >= windowStart
                && day.PlanDate <= windowEnd
                && day.PlanDate <= today
            select new { day.PlanDate, slot.Status }
        ).ToListAsync(cancellationToken);

        var foodLogCountAll = await db.FoodLogs.CountAsync(item => item.UserID == userId, cancellationToken);
        var waterLogCountAll = await db.WaterLogs.CountAsync(item => item.UserID == userId, cancellationToken);
        var activityLogCountAll = await db.ActivityLogs.CountAsync(item => item.UserID == userId, cancellationToken);

        await scope.CommitAsync(cancellationToken);

        var goal = profile?.Goal;
        var notes = new List<string>
        {
            $"Analytics window is the last {days} local day(s) ending {windowEnd:yyyy-MM-dd} ({timeZone}).",
            "Only recorded values are shown. Missing nutrition, activity, water, or progress data is never invented.",
        };

        var basicAdherence = SummarizeAdherence(slotRows.Select(item => item.Status));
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

        ProgressDetailedAnalytics? detailed = null;
        if (isDetailed)
        {
            detailed = BuildDetailed(
                progressRecords,
                measurements,
                foodLogs,
                waterLogs,
                activityLogs,
                slotRows.Select(item => (item.PlanDate, item.Status)).ToList(),
                assessment,
                goal,
                weightChange,
                days);
            notes.Add("Premium Detailed includes nutrition, water, activity, adherence, and goal-progress breakdowns for the window.");
        }
        else
        {
            notes.Add("Free Basic shows a progress snapshot. Premium Detailed adds supported analytics for nutrition, activity, adherence, and goal progress.");
        }

        return MealPlanResult<ProgressAnalyticsResponse>.Ok(new ProgressAnalyticsResponse
        {
            Access = access,
            GeneratedAt = _clock.GetUtcNow(),
            TimeZone = timeZone,
            WindowStart = windowStart,
            WindowEnd = windowEnd,
            WindowDays = days,
            Goal = goal,
            GoalLabel = GoalLabel(goal),
            Basic = basic,
            Detailed = detailed,
            Notes = notes,
            UpgradePrompt = isDetailed
                ? null
                : "Upgrade to Premium for detailed progress analytics across nutrition intake, activity, meal adherence, and goal progress when that data exists.",
        });
    }

    private static ProgressDetailedAnalytics BuildDetailed(
        IReadOnlyList<ProgressRecord> progressRecords,
        IReadOnlyList<ProgressMeasurement> measurements,
        IReadOnlyList<FoodLog> foodLogs,
        IReadOnlyList<WaterLog> waterLogs,
        IReadOnlyList<ActivityLog> activityLogs,
        IReadOnlyList<(DateOnly PlanDate, string Status)> slotRows,
        NutritionAssessment? assessment,
        string? goal,
        decimal? weightChange,
        int windowDays)
    {
        var detailedNotes = new List<string>();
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
            detailedNotes.Add("No recorded progress weights are available for charts.");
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
            detailedNotes.Add("No body measurements are recorded yet.");
        }

        var incompleteNutrition = foodLogs.Any(item =>
            item.EstimatedCalories is null
            || item.ProteinG is null
            || item.CarbsG is null
            || item.FatG is null);
        var daysWithFood = foodLogs
            .Select(item => DateOnly.FromDateTime(DateTime.SpecifyKind(item.ConsumedAt, DateTimeKind.Utc)))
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
            CalorieTarget = assessment?.CalorieTarget,
            ProteinTargetG = assessment?.ProteinTargetG,
            CarbTargetG = assessment?.CarbTargetG,
            FatTargetG = assessment?.FatTargetG,
            HasIncompleteNutritionData = incompleteNutrition || foodLogs.Count == 0,
        };
        if (foodLogs.Count == 0)
        {
            detailedNotes.Add("No food logs fall in this window, so nutrition intake analytics are empty.");
        }
        else if (incompleteNutrition)
        {
            detailedNotes.Add("Some food logs are missing calories or macronutrients; totals only include recorded values.");
        }

        var waterDays = waterLogs
            .Select(item => DateOnly.FromDateTime(item.ConsumedAt))
            .Distinct()
            .Count();
        var waterTotal = waterLogs.Sum(item => item.AmountMl);
        var water = new ProgressWaterSummary
        {
            TotalMl = waterTotal,
            DaysWithLogs = waterDays,
            AverageMl = waterDays > 0 ? (int)Math.Round(waterTotal / (double)waterDays) : null,
            WaterTargetMl = assessment?.WaterTargetMl,
        };
        if (waterLogs.Count == 0)
        {
            detailedNotes.Add("No water logs fall in this window.");
        }

        var workouts = activityLogs
            .Where(item => !string.Equals(item.ActivityType, "Steps", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var activity = new ProgressActivitySummary
        {
            ActivityDayCount = activityLogs.Select(item => item.ActivityDate).Distinct().Count(),
            TotalSteps = activityLogs.Where(item => item.Steps is not null).Sum(item => item.Steps!.Value),
            WorkoutCount = workouts.Count,
            RecentActivities = activityLogs
                .Take(MaxActivityPoints)
                .Select(item => new ProgressActivityPoint
                {
                    ActivityDate = item.ActivityDate,
                    ActivityType = item.ActivityType,
                    Source = item.Source,
                    DurationMinutes = item.DurationMinutes,
                    Steps = item.Steps,
                })
                .ToList(),
        };
        if (activityLogs.Count == 0)
        {
            detailedNotes.Add("No activity or workout logs fall in this window.");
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
            detailedNotes.Add("No meal-plan slots in this window contribute to adherence analytics.");
        }

        var goalInsight = BuildGoalInsight(goal, weightChange);
        if (!goalInsight.HasEnoughData)
        {
            detailedNotes.Add(goalInsight.Interpretation ?? "Goal progress needs more recorded weight history.");
        }

        detailedNotes.Add(
            $"Detailed aggregates use a {windowDays}-day window. Weight history may include earlier progress records when available.");

        return new ProgressDetailedAnalytics
        {
            WeightHistory = weightHistory,
            Measurements = measurementPoints,
            Nutrition = nutrition,
            Water = water,
            Activity = activity,
            MealAdherence = adherence,
            MealAdherenceByDay = byDay,
            GoalProgress = goalInsight,
            Notes = detailedNotes,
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

    private async Task<DateOnly> TodayAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserID == userId)
            .Select(profile => profile.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);
        var zone = FindZone(timeZone);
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
}
