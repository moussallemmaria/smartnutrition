namespace SmartNutrition.Data;

public class NutritionAssessment
{
    public Guid AssessmentID { get; set; }
    public Guid UserID { get; set; }
    public DateTime AssessedAt { get; set; }
    public decimal EstimatedBMI { get; set; }

    // FR-005 requires BMR alongside BMI and TDEE.
    public decimal EstimatedBMR { get; set; }
    public decimal EstimatedTDEE { get; set; }
    public decimal CalorieTarget { get; set; }
    public decimal ProteinTargetG { get; set; }
    public decimal CarbTargetG { get; set; }
    public decimal FatTargetG { get; set; }
    public int WaterTargetMl { get; set; }

    // FR-005. The assessment service writes the direction. No wording is seeded.
    public string? NutritionalDirection { get; set; }
}

public class BodyAssessment
{
    public Guid BodyAssessmentID { get; set; }
    public Guid UserID { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? EstimateSummary { get; set; }

    // FR-007 / BR-024. False at create means undecided until PhotoRetentionDecidedAt is set.
    public bool PhotoRetentionChoice { get; set; }

    // Null until the user records Save or Delete after the assessment.
    public DateTime? PhotoRetentionDecidedAt { get; set; }
}

// Computed photo-retention presentation for FR-007. Not a database enum.
public static class BodyPhotoRetentionStatuses
{
    public const string NotApplicable = "NotApplicable";
    public const string DecisionRequired = "DecisionRequired";
    public const string Retained = "Retained";
    public const string DeletionPending = "DeletionPending";
    public const string Deleted = "Deleted";

    public static string Resolve(
        BodyAssessment assessment,
        int mediaCount,
        int pendingCleanupCount)
    {
        if (assessment.PhotoRetentionDecidedAt is null)
        {
            if (string.IsNullOrWhiteSpace(assessment.EstimateSummary))
            {
                return NotApplicable;
            }

            return DecisionRequired;
        }

        if (assessment.PhotoRetentionChoice)
        {
            return Retained;
        }

        return pendingCleanupCount > 0 ? DeletionPending : Deleted;
    }
}

// Stores the private storage path, not the photo bytes.
public class MediaFile
{
    public Guid MediaID { get; set; }
    public Guid UserID { get; set; }
    public Guid? BodyAssessmentID { get; set; }
    public Guid? ProgressRecordID { get; set; }
    public string StoragePath { get; set; } = string.Empty;
    public string MediaType { get; set; } = string.Empty;

    // FR-006. Front, side, or back, and only on a body photograph.
    public string? BodyView { get; set; }
    public DateTime CreatedAt { get; set; }
}

// FR-006. Durable queue when a MediaFiles row was removed but Storage delete is still pending.
public class BodyPhotoStorageCleanup
{
    public Guid CleanupID { get; set; }
    public Guid UserID { get; set; }
    public Guid BodyAssessmentID { get; set; }
    public string Bucket { get; set; } = MediaPathGuard.BucketName;
    public string StoragePath { get; set; } = string.Empty;
    public string? BodyView { get; set; }
    public string Status { get; set; } = BodyPhotoCleanupStatuses.Pending;
    public string? LastFailureCode { get; set; }
    public int AttemptCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public static class BodyPhotoCleanupStatuses
{
    public const string Pending = "Pending";
    public const string Completed = "Completed";

    public static readonly string[] All = [Pending, Completed];
}

public class FoodLog
{
    public Guid FoodLogID { get; set; }
    public Guid UserID { get; set; }
    public Guid? MealID { get; set; }

    // Restaurant consumption. A log references a meal or a dish, not both.
    public Guid? DishID { get; set; }

    // FR-014 and FR-043. Links this intake to the scheduled occasion.
    // The proposed SQL trigger requires the slot's plan owner to be this user.
    // EF cannot express that cross-table rule.
    public Guid? MealSlotID { get; set; }
    public DateTime ConsumedAt { get; set; }
    public decimal QuantityGrams { get; set; }
    public decimal? EstimatedCalories { get; set; }

    // FR-049. Macronutrient intake. Absent when the record only has calories.
    public decimal? ProteinG { get; set; }
    public decimal? CarbsG { get; set; }
    public decimal? FatG { get; set; }
    public string Source { get; set; } = "Manual";

    // FR-041. Source AI can be stored only when the user has confirmed it.
    // Manual and plan logs are entered by the user. The analysis status is the photo confirmation.
    public bool ConfirmedByUser { get; set; }
}

// One detected food inside a confirmed log. The parent quantity is not a second food.
public class FoodLogItem
{
    public Guid FoodLogItemID { get; set; }
    public Guid FoodLogID { get; set; }
    public Guid? FoodID { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal QuantityGrams { get; set; }
    public decimal? EstimatedCalories { get; set; }
    public decimal? ProteinG { get; set; }
    public decimal? CarbsG { get; set; }
    public decimal? FatG { get; set; }
    public int SortOrder { get; set; }
}

// Milliliters actually consumed. This is not a completed schedule count.
// The proposed SQL script rejects a UserID change while a ScheduledWaterIntake
// still points here. EF cannot express that cross-table rule.
public class WaterLog
{
    public Guid WaterLogID { get; set; }
    public Guid UserID { get; set; }
    public DateTime ConsumedAt { get; set; }
    public int AmountMl { get; set; }
}

public class ActivityLog
{
    public Guid ActivityID { get; set; }
    public Guid UserID { get; set; }
    public DateOnly ActivityDate { get; set; }
    public string ActivityType { get; set; } = string.Empty;

    // FR-047 and FR-048. Null when the originating device or manual entry was not stored.
    public string? Source { get; set; }
    public int? DurationMinutes { get; set; }
    public int? Steps { get; set; }
}

public class ProgressRecord
{
    public Guid ProgressID { get; set; }
    public Guid UserID { get; set; }
    public DateOnly RecordedOn { get; set; }
    public decimal? WeightKg { get; set; }
    public string? Notes { get; set; }
}

// The SRS requires body measurements but does not name them.
public class ProgressMeasurement
{
    public Guid MeasurementID { get; set; }
    public Guid ProgressID { get; set; }
    public string MeasurementName { get; set; } = string.Empty;
    public decimal ValueCm { get; set; }
}

// FR-040 through FR-042. An analysis may contain no detected items.
// FoodLogID is set exactly when Status is Confirmed. That is CK_FoodPhotoAnalyses_Confirmed.
// The linked food log must also satisfy CK_FoodLogs_AiConfirmed.
// The proposed SQL trigger repeats those two rules for the link.
public class FoodPhotoAnalysis
{
    public Guid AnalysisID { get; set; }
    public Guid UserID { get; set; }
    public Guid MediaID { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Status { get; set; } = "PendingConfirmation";
    public DateTime? ConfirmedAt { get; set; }
    public Guid? FoodLogID { get; set; }
}

public class FoodPhotoAnalysisItem
{
    public Guid ItemID { get; set; }
    public Guid AnalysisID { get; set; }
    public Guid? FoodID { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal? QuantityGrams { get; set; }
    public decimal? EstimatedCalories { get; set; }
    public decimal? ProteinG { get; set; }
    public decimal? CarbsG { get; set; }
    public decimal? FatG { get; set; }
    public bool IsUserCorrected { get; set; }
    public int SortOrder { get; set; }

    // Set only after the parent analysis is Confirmed.
    // The proposed SQL trigger is the cross-table rule EF cannot model:
    // the food-log item must belong to that analysis's FoodLogID.
    public Guid? FoodLogItemID { get; set; }
}

public class GroceryList
{
    public Guid GroceryListID { get; set; }
    public Guid UserID { get; set; }
    public Guid PlanID { get; set; }
    public string ListType { get; set; } = "Basic";
    public DateTime CreatedAt { get; set; }
}

public class GroceryListItem
{
    public Guid ItemID { get; set; }
    public Guid GroceryListID { get; set; }
    public Guid? FoodID { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal QuantityGrams { get; set; }
    public bool IsChecked { get; set; }
}

public class AiConversation
{
    public Guid ConversationID { get; set; }
    public Guid UserID { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AiMessage
{
    public Guid MessageID { get; set; }
    public Guid ConversationID { get; set; }
    public string Sender { get; set; } = "User";
    public string Outcome { get; set; } = "Answered";
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class WeeklyNutritionReport
{
    public Guid ReportID { get; set; }
    public Guid UserID { get; set; }
    public DateOnly WeekStartDate { get; set; }
    public DateOnly WeekEndDate { get; set; }
    public string? Summary { get; set; }
    public DateTime CreatedAt { get; set; }
}
