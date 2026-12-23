namespace SmartNutrition.Data;

public class MealPlan
{
    public Guid PlanID { get; set; }
    public Guid UserID { get; set; }
    public Guid AssessmentID { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Status { get; set; } = "Draft";
    public string AdaptationLevel { get; set; } = "Basic";
    public decimal? EstimatedCost { get; set; }

    // Present only together with EstimatedCost. No currency is assumed.
    public string? CostCurrency { get; set; }

    // FR-082. Set together, only when Status is Expired: the plan ended early because a
    // recalculation after a goal change saved new targets. EndDate keeps its original value.
    public DateTime? ExpiredAt { get; set; }
    public DateOnly? ExpiredOn { get; set; }
    public Guid? ExpiredByAssessmentID { get; set; }
}

public class PlanDay
{
    public Guid PlanDayID { get; set; }
    public Guid PlanID { get; set; }
    public DateOnly PlanDate { get; set; }
    public bool IsFlexibleDay { get; set; }

    // Snapshot of the day's water target so the schedule keeps FR-045's figure.
    public int? WaterTargetMl { get; set; }
}

// A scheduled water occasion the user can mark complete. FR-044 (tracking) + FR-045 (target source).
// Occasion count / ml per glass are product assumptions in WaterOccasionSchedule (not in the SRS).
// Completing creates one linked WaterLog (AmountMl = that glass) so daily volume progress updates.
// Undoing deletes that WaterLog. Schedule adherence = completed count; volume = sum of WaterLogs.
public class ScheduledWaterIntake
{
    public Guid ScheduledWaterID { get; set; }
    public Guid PlanDayID { get; set; }
    public short SortOrder { get; set; }
    public string Status { get; set; } = "Planned";
    public DateTime? CompletedAt { get; set; }
    public Guid? WaterLogID { get; set; }
}

// Selecting the first meal or dish is not a MealChanges row.
// A later change counts only when the future service updates this slot and
// inserts one MealChanges row in the same transaction. The database does not
// couple those two writes, and a slot update alone does not consume the quota.
public class MealSlot
{
    public Guid SlotID { get; set; }
    public Guid PlanDayID { get; set; }
    public string SlotType { get; set; } = string.Empty;
    public string PreparationMode { get; set; } = "Home";
    public Guid? SelectedMealID { get; set; }
    public Guid? SelectedDishID { get; set; }
    public string Status { get; set; } = "Planned";
}

public class MealOption
{
    public Guid SlotID { get; set; }
    public Guid MealID { get; set; }
    public short OptionRank { get; set; } = 1;
}

// FR-015 and FR-016. One row is one slot modification.
// The previous and new selection are each either a home meal or a restaurant dish.
// Inserting the row consumes the existing DailyMealSwapQuotas day. There is no second quota.
public class MealChange
{
    public Guid ChangeID { get; set; }
    public Guid SlotID { get; set; }
    public Guid UserID { get; set; }
    public DateTime ChangedAt { get; set; }
    public Guid? PreviousMealID { get; set; }
    public Guid? NewMealID { get; set; }
    public Guid? PreviousDishID { get; set; }
    public Guid? NewDishID { get; set; }

    public Meal? PreviousMeal { get; set; }
    public Meal? NewMeal { get; set; }
}

public class RestaurantSlotOption
{
    public Guid SlotID { get; set; }
    public Guid DishID { get; set; }
    public short OptionRank { get; set; } = 1;
}

// FR-053 through FR-055. Question text is not fixed by the SRS.
// The future plan-generation service must require a completed questionnaire before the next plan
// after a period ends. The first plan has no previous plan. Profile and settings stay available.
// These indexes do not replace that service check.
public class PlanQuestionnaire
{
    public Guid QuestionnaireID { get; set; }
    public Guid UserID { get; set; }
    public Guid? PreviousPlanID { get; set; }
    public Guid? ResultingPlanID { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public MealPlan? PreviousPlan { get; set; }
    public MealPlan? ResultingPlan { get; set; }
}

public class PlanQuestionnaireAnswer
{
    public Guid AnswerID { get; set; }
    public Guid QuestionnaireID { get; set; }
    public string QuestionCode { get; set; } = string.Empty;

    // FR-053. Core, or selected for this plan. No question list is seeded.
    public string QuestionKind { get; set; } = string.Empty;
    public string AnswerText { get; set; } = string.Empty;
}

// One locked row per user per calendar day. Only the swap trigger writes it.
// TimeZone is the IANA zone that opened this day. It stays fixed so a later
// profile timezone change cannot open a second free swap while this day still
// contains the current instant.
public class DailyMealSwapQuota
{
    public Guid UserID { get; set; }
    public DateOnly SwapDate { get; set; }
    public int FreeSwapsUsed { get; set; }
    public int ExtraSwapsUsed { get; set; }
    public string TimeZone { get; set; } = "Asia/Beirut";
}
