using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-030 Weekly Nutrition Report. Premium Included via PlanAccess.WeeklyNutritionReport.
/// Generates a report for a completed Monday–Sunday week in the user's local time zone
/// from real FoodLogs, WaterLogs, ActivityLogs, MealSlots, ProgressRecords, and assessments.
/// Never invents intake, activity, or progress values.
/// </summary>
public sealed class WeeklyNutritionReportService
{
    public const int MaxHistoryItems = 26;
    public const int MaxActivityPoints = 40;

    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;

    public WeeklyNutritionReportService(
        IUserDatabase database,
        TimeProvider clock,
        IPlanAccessLoader planAccess)
    {
        _database = database;
        _clock = clock;
        _planAccess = planAccess;
    }

    public async Task<MealPlanResult<WeeklyReportAccessResponse>> GetAccessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WeeklyReportAccessResponse>.Fail(gate.Value);
        }

        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<WeeklyReportAccessResponse>.Ok(access);
    }

    public async Task<MealPlanResult<WeeklyReportListResponse>> ListReportsAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WeeklyReportListResponse>.Fail(gate.Value);
        }

        var access = await BuildAccessAsync(db, userId, cancellationToken);
        if (!access.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WeeklyReportListResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Weekly nutrition reports are available on Premium.");
        }

        var items = await db.WeeklyNutritionReports.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.WeekStartDate)
            .Take(MaxHistoryItems)
            .Select(item => new WeeklyReportListItem
            {
                ReportId = item.ReportID,
                WeekStartDate = item.WeekStartDate,
                WeekEndDate = item.WeekEndDate,
                Summary = item.Summary,
                CreatedAt = item.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<WeeklyReportListResponse>.Ok(new WeeklyReportListResponse
        {
            Access = access,
            Items = items,
        });
    }

    /// <summary>
    /// Returns the weekly report for the completed week (or an optional completed weekStart).
    /// Aggregates live from tracking data and upserts a short Summary row (idempotent per user+weekStart).
    /// </summary>
    public async Task<MealPlanResult<WeeklyNutritionReportResponse>> GetOrGenerateReportAsync(
        Guid userId,
        DateOnly? weekStart,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WeeklyNutritionReportResponse>.Fail(gate.Value);
        }

        var feature = (await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken))
            .For(DomainRules.Features.WeeklyNutritionReport);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WeeklyNutritionReportResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Weekly nutrition reports are available on Premium.");
        }

        var access = await BuildAccessAsync(db, userId, cancellationToken);
        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var timeZone = string.IsNullOrWhiteSpace(profile?.TimeZone) ? "UTC" : profile!.TimeZone!;
        var today = await TodayAsync(db, userId, cancellationToken);
        var zone = FindZone(timeZone);

        var period = ResolveWeekPeriod(today, weekStart);
        if (period.Error is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<WeeklyNutritionReportResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                period.Error);
        }

        var weekStartDate = period.WeekStart!.Value;
        var weekEndDate = period.WeekEnd!.Value;
        var isCompleted = weekEndDate < today;

        var utcPadStart = weekStartDate.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var utcPadEnd = weekEndDate.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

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
            .Select(item => (Log: item, LocalDate: LocalDate(item.ConsumedAt, zone)))
            .Where(item => item.LocalDate >= weekStartDate && item.LocalDate <= weekEndDate)
            .ToList();
        // FR-043. Plan FoodLogs count only for Completed slots; Manual/AI always count.
        var completedPlanSlots = await ConsumedFoodLogFilter.LoadCompletedPlanSlotIdsAsync(
            db,
            userId,
            foodLogsInWindow.Select(item => item.Log.MealSlotID),
            cancellationToken);
        var foodLogs = foodLogsInWindow
            .Where(item => ConsumedFoodLogFilter.CountsTowardConsumed(item.Log, completedPlanSlots))
            .ToList();
        var waterLogs = waterLogsRaw
            .Select(item => (Log: item, LocalDate: LocalDate(item.ConsumedAt, zone)))
            .Where(item => item.LocalDate >= weekStartDate && item.LocalDate <= weekEndDate)
            .ToList();

        var activityLogs = await db.ActivityLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ActivityDate >= weekStartDate
                && item.ActivityDate <= weekEndDate)
            .OrderBy(item => item.ActivityDate)
            .ToListAsync(cancellationToken);

        var slotRows = (await (
            from plan in db.MealPlans.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on plan.PlanID equals day.PlanID
            join slot in db.MealSlots.AsNoTracking() on day.PlanDayID equals slot.PlanDayID
            where plan.UserID == userId
                && day.PlanDate >= weekStartDate
                && day.PlanDate <= weekEndDate
                && !day.IsFlexibleDay
                // FR-082. An expired plan's days from its expiry day on are not schedule any more,
                // except an expiry day that already has logged meals (the replacement starts tomorrow).
                && (plan.Status != "Expired"
                    || plan.ExpiredOn == null
                    || day.PlanDate < plan.ExpiredOn
                    || (day.PlanDate == plan.ExpiredOn
                        && db.MealSlots.Any(logged => logged.PlanDayID == day.PlanDayID
                            && (logged.Status == "Completed" || logged.Status == "Skipped"))))
            select new { day.PlanDate, slot.Status }
        ).ToListAsync(cancellationToken))
            .Select(item => (item.PlanDate, item.Status))
            .ToList();

        var progressInWeek = await db.ProgressRecords.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.RecordedOn >= weekStartDate
                && item.RecordedOn <= weekEndDate)
            .OrderBy(item => item.RecordedOn)
            .ToListAsync(cancellationToken);

        var assessment = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var existing = await db.WeeklyNutritionReports
            .SingleOrDefaultAsync(
                item => item.UserID == userId && item.WeekStartDate == weekStartDate,
                cancellationToken);

        var nutrition = BuildNutrition(foodLogs, assessment);
        var adherence = SummarizeAdherence(slotRows.Select(item => item.Status));
        var water = BuildWater(waterLogs, assessment);
        var activity = BuildActivity(activityLogs);
        var progress = BuildProgress(progressInWeek, profile?.Goal);
        var days = BuildDays(weekStartDate, weekEndDate, foodLogs, waterLogs, activityLogs, slotRows);
        var notes = BuildNotes(nutrition, adherence, water, activity, progress, foodLogs.Count, waterLogs.Count, activityLogs.Count, isCompleted);
        var summaryText = BuildSummaryText(weekStartDate, weekEndDate, nutrition, adherence, water, activity, progress);

        Guid reportId;
        if (existing is null)
        {
            reportId = Guid.NewGuid();
            db.WeeklyNutritionReports.Add(new WeeklyNutritionReport
            {
                ReportID = reportId,
                UserID = userId,
                WeekStartDate = weekStartDate,
                WeekEndDate = weekEndDate,
                Summary = summaryText,
                CreatedAt = _clock.GetUtcNow().UtcDateTime,
            });
        }
        else
        {
            reportId = existing.ReportID;
            existing.WeekEndDate = weekEndDate;
            existing.Summary = summaryText;
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        return MealPlanResult<WeeklyNutritionReportResponse>.Ok(new WeeklyNutritionReportResponse
        {
            Access = access,
            ReportId = reportId,
            WeekStartDate = weekStartDate,
            WeekEndDate = weekEndDate,
            IsCompletedWeek = isCompleted,
            TimeZone = timeZone,
            GeneratedAt = _clock.GetUtcNow(),
            Goal = profile?.Goal,
            GoalLabel = GoalLabel(profile?.Goal),
            Nutrition = nutrition,
            MealAdherence = adherence,
            Water = water,
            Activity = activity,
            Progress = progress,
            Days = days,
            Summary = summaryText,
            Notes = notes,
        });
    }

    /// <summary>
    /// Monday–Sunday completed week ending before local today.
    /// Optional weekStart must be a Monday whose Sunday end is before today.
    /// </summary>
    public static (DateOnly? WeekStart, DateOnly? WeekEnd, string? Error) ResolveWeekPeriod(
        DateOnly today,
        DateOnly? requestedWeekStart)
    {
        if (requestedWeekStart is null)
        {
            var (start, end) = CompletedWeekContaining(today);
            return (start, end, null);
        }

        var startDate = requestedWeekStart.Value;
        if (startDate.DayOfWeek != DayOfWeek.Monday)
        {
            return (null, null, "weekStart must be a Monday (ISO week start).");
        }

        var endDate = startDate.AddDays(6);
        if (endDate >= today)
        {
            return (null, null, "Only completed weeks (ending before today in your local time zone) can be reported.");
        }

        return (startDate, endDate, null);
    }

    /// <summary>Most recent Monday–Sunday period whose Sunday is strictly before <paramref name="today"/>.</summary>
    public static (DateOnly WeekStart, DateOnly WeekEnd) CompletedWeekContaining(DateOnly today)
    {
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        var currentWeekMonday = today.AddDays(-daysSinceMonday);
        var completedSunday = currentWeekMonday.AddDays(-1);
        var completedMonday = completedSunday.AddDays(-6);
        return (completedMonday, completedSunday);
    }

    private static WeeklyNutritionSection BuildNutrition(
        IReadOnlyList<(FoodLog Log, DateOnly LocalDate)> foodLogs,
        NutritionAssessment? assessment)
    {
        var logs = foodLogs.Select(item => item.Log).ToList();
        var incomplete = logs.Any(item =>
            item.EstimatedCalories is null
            || item.ProteinG is null
            || item.CarbsG is null
            || item.FatG is null);
        var daysWithFood = foodLogs.Select(item => item.LocalDate).Distinct().Count();
        return new WeeklyNutritionSection
        {
            DaysWithFoodLogs = daysWithFood,
            FoodLogCount = logs.Count,
            TotalCalories = SumOrNull(logs.Select(item => item.EstimatedCalories)),
            AverageCaloriesOnLoggedDays = AvgOrNull(logs.Select(item => item.EstimatedCalories), daysWithFood),
            TotalProteinG = SumOrNull(logs.Select(item => item.ProteinG)),
            AverageProteinGOnLoggedDays = AvgOrNull(logs.Select(item => item.ProteinG), daysWithFood),
            TotalCarbsG = SumOrNull(logs.Select(item => item.CarbsG)),
            AverageCarbsGOnLoggedDays = AvgOrNull(logs.Select(item => item.CarbsG), daysWithFood),
            TotalFatG = SumOrNull(logs.Select(item => item.FatG)),
            AverageFatGOnLoggedDays = AvgOrNull(logs.Select(item => item.FatG), daysWithFood),
            CalorieTarget = assessment?.CalorieTarget,
            ProteinTargetG = assessment?.ProteinTargetG,
            CarbTargetG = assessment?.CarbTargetG,
            FatTargetG = assessment?.FatTargetG,
            HasIncompleteNutritionData = incomplete || logs.Count == 0,
        };
    }

    private static WeeklyWaterSection BuildWater(
        IReadOnlyList<(WaterLog Log, DateOnly LocalDate)> waterLogs,
        NutritionAssessment? assessment)
    {
        var days = waterLogs.Select(item => item.LocalDate).Distinct().Count();
        var total = waterLogs.Sum(item => item.Log.AmountMl);
        return new WeeklyWaterSection
        {
            TotalMl = total,
            DaysWithLogs = days,
            AverageMlOnLoggedDays = days > 0 ? (int)Math.Round(total / (double)days) : null,
            WaterTargetMl = assessment?.WaterTargetMl,
        };
    }

    private static WeeklyActivitySection BuildActivity(IReadOnlyList<ActivityLog> activityLogs)
    {
        var workouts = activityLogs
            .Where(item => !string.Equals(item.ActivityType, "Steps", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return new WeeklyActivitySection
        {
            ActivityDayCount = activityLogs.Select(item => item.ActivityDate).Distinct().Count(),
            TotalSteps = activityLogs.Where(item => item.Steps is not null).Sum(item => item.Steps!.Value),
            WorkoutCount = workouts.Count,
            Activities = activityLogs
                .Take(MaxActivityPoints)
                .Select(item => new WeeklyActivityPoint
                {
                    ActivityDate = item.ActivityDate,
                    ActivityType = item.ActivityType,
                    Source = item.Source,
                    DurationMinutes = item.DurationMinutes,
                    Steps = item.Steps,
                })
                .ToList(),
        };
    }

    private static WeeklyProgressSection BuildProgress(IReadOnlyList<ProgressRecord> progressInWeek, string? goal)
    {
        var weighted = progressInWeek.Where(item => item.WeightKg is not null).ToList();
        decimal? start = weighted.FirstOrDefault()?.WeightKg;
        decimal? end = weighted.LastOrDefault()?.WeightKg;
        decimal? change = null;
        if (start is decimal s && end is decimal e && weighted.Count >= 2)
        {
            change = decimal.Round(e - s, 2, MidpointRounding.AwayFromZero);
        }

        string? interpretation;
        if (weighted.Count == 0)
        {
            interpretation = "No progress weight was recorded during this week.";
        }
        else if (weighted.Count == 1)
        {
            interpretation = $"One progress weight ({end:0.##} kg) was recorded during this week. A second weight is needed to compute change.";
        }
        else
        {
            interpretation = BuildGoalInterpretation(goal, change);
        }

        return new WeeklyProgressSection
        {
            StartWeightKg = start,
            EndWeightKg = end,
            WeightChangeKg = change,
            ProgressRecordCount = progressInWeek.Count,
            Interpretation = interpretation,
        };
    }

    private static IReadOnlyList<WeeklyDayBreakdown> BuildDays(
        DateOnly weekStart,
        DateOnly weekEnd,
        IReadOnlyList<(FoodLog Log, DateOnly LocalDate)> foodLogs,
        IReadOnlyList<(WaterLog Log, DateOnly LocalDate)> waterLogs,
        IReadOnlyList<ActivityLog> activityLogs,
        IReadOnlyList<(DateOnly PlanDate, string Status)> slotRows)
    {
        // Materialize anonymous projection for grouping helpers.
        var days = new List<WeeklyDayBreakdown>();
        for (var date = weekStart; date <= weekEnd; date = date.AddDays(1))
        {
            var dayFood = foodLogs.Where(item => item.LocalDate == date).Select(item => item.Log).ToList();
            var dayWater = waterLogs.Where(item => item.LocalDate == date).Select(item => item.Log).ToList();
            var dayActivity = activityLogs.Where(item => item.ActivityDate == date).ToList();
            var daySlots = slotRows.Where(item => item.PlanDate == date).Select(item => item.Status);
            var adherence = SummarizeAdherence(daySlots);
            days.Add(new WeeklyDayBreakdown
            {
                Date = date,
                HasFoodLogs = dayFood.Count > 0,
                Calories = SumOrNull(dayFood.Select(item => item.EstimatedCalories)),
                ProteinG = SumOrNull(dayFood.Select(item => item.ProteinG)),
                CarbsG = SumOrNull(dayFood.Select(item => item.CarbsG)),
                FatG = SumOrNull(dayFood.Select(item => item.FatG)),
                HasWaterLogs = dayWater.Count > 0,
                WaterMl = dayWater.Count > 0 ? dayWater.Sum(item => item.AmountMl) : null,
                HasActivity = dayActivity.Count > 0,
                Steps = dayActivity.Any(item => item.Steps is not null)
                    ? dayActivity.Where(item => item.Steps is not null).Sum(item => item.Steps!.Value)
                    : null,
                CompletedSlots = adherence.CompletedSlots,
                SkippedSlots = adherence.SkippedSlots,
                PlannedSlots = adherence.PlannedSlots,
            });
        }

        return days;
    }

    private static IReadOnlyList<string> BuildNotes(
        WeeklyNutritionSection nutrition,
        WeeklyAdherenceSection adherence,
        WeeklyWaterSection water,
        WeeklyActivitySection activity,
        WeeklyProgressSection progress,
        int foodCount,
        int waterCount,
        int activityCount,
        bool isCompleted)
    {
        var notes = new List<string>
        {
            "Week boundaries use Monday–Sunday in the profile time zone. Only completed weeks (ending before today) are reported by default.",
            "Averages use days with recorded logs only. Missing days are not treated as zero intake.",
            "Food log calories and macros are estimated values when present; they are not laboratory measurements.",
        };

        if (!isCompleted)
        {
            notes.Add("This week has not completed yet in your local time zone.");
        }

        if (foodCount == 0)
        {
            notes.Add("No food logs fall in this week, so nutrition intake is empty.");
        }
        else if (nutrition.HasIncompleteNutritionData)
        {
            notes.Add("Some food logs are missing calories or macronutrients; totals only include recorded values.");
        }

        if (waterCount == 0)
        {
            notes.Add("No water logs fall in this week.");
        }

        if (activityCount == 0)
        {
            notes.Add("No activity or workout logs fall in this week.");
        }

        if (adherence.TotalSlots == 0)
        {
            notes.Add("No meal-plan slots fall in this week, so meal adherence is empty.");
        }

        if (progress.ProgressRecordCount == 0)
        {
            notes.Add("No progress records fall in this week.");
        }

        return notes;
    }

    private static string BuildSummaryText(
        DateOnly weekStart,
        DateOnly weekEnd,
        WeeklyNutritionSection nutrition,
        WeeklyAdherenceSection adherence,
        WeeklyWaterSection water,
        WeeklyActivitySection activity,
        WeeklyProgressSection progress)
    {
        var caloriePart = nutrition.AverageCaloriesOnLoggedDays is decimal avg
            ? $"{avg:0.#} avg kcal on {nutrition.DaysWithFoodLogs} logged day(s)"
            : "no calorie totals";
        var adherencePart = adherence.CompletionRatePercent is decimal rate
            ? $"{rate:0.#}% meal completion"
            : "no meal slots";
        var waterPart = water.DaysWithLogs > 0
            ? $"{water.TotalMl} ml water"
            : "no water logs";
        var activityPart = activity.ActivityDayCount > 0
            ? $"{activity.ActivityDayCount} active day(s), {activity.TotalSteps} steps"
            : "no activity logs";
        var progressPart = progress.WeightChangeKg is decimal delta
            ? $"weight change {delta:0.##} kg"
            : progress.EndWeightKg is decimal w
                ? $"weight {w:0.##} kg"
                : "no week progress weight";
        return $"Week {weekStart:yyyy-MM-dd}–{weekEnd:yyyy-MM-dd}: {caloriePart}; {adherencePart}; {waterPart}; {activityPart}; {progressPart}.";
    }

    private static string BuildGoalInterpretation(string? goal, decimal? weightChange)
    {
        if (weightChange is null)
        {
            return "Weight change could not be computed for this week.";
        }

        var delta = weightChange.Value;
        var abs = Math.Abs(delta);
        return goal switch
        {
            "LoseWeight" when delta < 0 =>
                $"Recorded weight is down {abs:0.##} kg this week, which aligns with a lose-weight goal.",
            "LoseWeight" when delta > 0 =>
                $"Recorded weight is up {abs:0.##} kg this week relative to the first week weight.",
            "LoseWeight" => "Recorded weight is unchanged across this week's progress records.",
            "GainWeight" when delta > 0 =>
                $"Recorded weight is up {abs:0.##} kg this week, which aligns with a gain-weight goal.",
            "GainWeight" when delta < 0 =>
                $"Recorded weight is down {abs:0.##} kg this week relative to the first week weight.",
            "GainWeight" => "Recorded weight is unchanged across this week's progress records.",
            "MaintainWeight" when abs <= 0.5m =>
                $"Recorded weight changed by {delta:0.##} kg this week, near maintain-weight stability.",
            "MaintainWeight" =>
                $"Recorded weight changed by {delta:0.##} kg this week.",
            "ImproveBodyComposition" =>
                $"Recorded weight changed by {delta:0.##} kg this week. Body-composition goals also depend on measurements and training when present.",
            _ => $"Recorded weight changed by {delta:0.##} kg this week.",
        };
    }

    private static WeeklyAdherenceSection SummarizeAdherence(IEnumerable<string> statuses)
    {
        var list = statuses.ToList();
        var completed = list.Count(status => string.Equals(status, "Completed", StringComparison.Ordinal));
        var skipped = list.Count(status => string.Equals(status, "Skipped", StringComparison.Ordinal));
        var planned = list.Count(status => string.Equals(status, "Planned", StringComparison.Ordinal));
        var total = completed + skipped + planned;
        decimal? rate = total > 0
            ? decimal.Round(100m * completed / total, 1, MidpointRounding.AwayFromZero)
            : null;
        return new WeeklyAdherenceSection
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

    private static string? GoalLabel(string? goal) => goal switch
    {
        "LoseWeight" => "Lose weight",
        "MaintainWeight" => "Maintain weight",
        "GainWeight" => "Gain weight",
        "ImproveBodyComposition" => "Improve body composition",
        _ => string.IsNullOrWhiteSpace(goal) ? null : goal,
    };

    private async Task<WeeklyReportAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var planAccess = await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken);
        var feature = planAccess.For(DomainRules.Features.WeeklyNutritionReport);
        return new WeeklyReportAccessResponse
        {
            PlanCode = planAccess.PlanCode,
            IsPremium = planAccess.IsPremium,
            AccessMode = feature.AccessMode,
            IsAvailable = feature.IsAvailable,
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

    private static DateOnly LocalDate(DateTime consumedAt, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ToUtc(consumedAt), zone));
}
