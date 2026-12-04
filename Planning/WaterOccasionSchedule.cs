namespace SmartNutrition.Planning;

/// <summary>
/// FR-044. How many scheduled water occasions a plan day gets, and how many ml each holds.
/// The SRS does not fix glass size or count; this is the documented product assumption:
/// ~250 ml glasses, count = clamp(ceil(targetMl / 250), 1, 12), remainder distributed across glasses.
/// FR-045 supplies the target; FR-046 reminders are separate.
/// </summary>
public static class WaterOccasionSchedule
{
    public const int GlassMl = 250;
    public const int MinOccasions = 1;
    public const int MaxOccasions = 12;
    public const int FallbackTargetMl = 2000;

    public static int ResolveTargetMl(int? planDayTargetMl, int assessmentTargetMl)
    {
        if (planDayTargetMl is > 0)
        {
            return planDayTargetMl.Value;
        }

        if (assessmentTargetMl > 0)
        {
            return assessmentTargetMl;
        }

        return FallbackTargetMl;
    }

    public static int OccasionCount(int targetMl)
    {
        var target = targetMl > 0 ? targetMl : FallbackTargetMl;
        return Math.Clamp(
            (int)Math.Ceiling(target / (double)GlassMl),
            MinOccasions,
            MaxOccasions);
    }

    /// <summary>Amounts for SortOrder 1..N. Sum equals targetMl (or FallbackTargetMl).</summary>
    public static int[] PortionAmountsMl(int targetMl)
    {
        var target = targetMl > 0 ? targetMl : FallbackTargetMl;
        return PortionAmountsMlForCount(target, OccasionCount(target));
    }

    /// <summary>
    /// Split <paramref name="totalMl"/> across exactly <paramref name="count"/> glasses.
    /// Extra millilitres from integer division go to the earliest glasses.
    /// Used after FR-045 recalc so Planned glasses cover only the remaining target.
    /// </summary>
    public static int[] PortionAmountsMlForCount(int totalMl, int count)
    {
        if (count <= 0)
        {
            return Array.Empty<int>();
        }

        var target = Math.Max(0, totalMl);
        var amounts = new int[count];
        if (target == 0)
        {
            return amounts;
        }

        var baseAmount = target / count;
        var remainder = target % count;
        for (var i = 0; i < count; i++)
        {
            amounts[i] = baseAmount + (i < remainder ? 1 : 0);
        }

        return amounts;
    }

    public static int AmountForSortOrder(int targetMl, short sortOrder)
    {
        var amounts = PortionAmountsMl(targetMl);
        var index = sortOrder - 1;
        if (index < 0 || index >= amounts.Length)
        {
            return Math.Max(1, GlassMl);
        }

        return amounts[index];
    }

    /// <summary>
    /// Planned-glass amounts after some intakes are already Completed: remaining ml
    /// is split only across Planned slots so progress can still reach the day target.
    /// </summary>
    public static int PlannedAmountForIndex(int targetMl, int consumedCompletedMl, int plannedCount, int plannedIndex)
    {
        if (plannedCount <= 0 || plannedIndex < 0 || plannedIndex >= plannedCount)
        {
            return 0;
        }

        var remaining = Math.Max(0, (targetMl > 0 ? targetMl : FallbackTargetMl) - Math.Max(0, consumedCompletedMl));
        var amounts = PortionAmountsMlForCount(remaining, plannedCount);
        return amounts[plannedIndex];
    }
}
