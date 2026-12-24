namespace SmartNutrition.Data;

// Allowed stored values. These match the SRS and the database design.
// They are not payment-provider integrations.
// FR-004. Unreviewed marks rows that existed before this lifecycle. The processor
// never selects them. Pending and Unreviewed can be cancelled. Processing cannot.
public static class DeletionRequestStatuses
{
    public const string Unreviewed = "Unreviewed";
    public const string Pending = "Pending";
    public const string Cancelled = "Cancelled";
    public const string Processing = "Processing";
    public const string Completed = "Completed";
    public const string Failed = "Failed";

    public static readonly string[] All =
        [Unreviewed, Pending, Cancelled, Processing, Completed, Failed];

    // One of these may exist per user. Cancelled, Completed, and Unreviewed do not block a later request.
    public static readonly string[] Active = [Pending, Processing, Failed];
}

internal static class DomainRules
{
    public static class Roles
    {
        public const string User = "User";
        public const string Dietitian = "Dietitian";
        public const string ClinicAdmin = "ClinicAdmin";
        public const string Admin = "Admin";

        public static readonly string[] All =
            [User, Dietitian, ClinicAdmin, Admin];
    }

    public static class MealTypes
    {
        public static readonly string[] All =
            ["Breakfast", "Lunch", "Dinner", "Snack", "Drink"];
    }

    // FR-006 names these views. It does not name any others.
    public static class BodyViews
    {
        public static readonly string[] All = ["Front", "Side", "Back"];
    }

    // FR-047 names the phone and a connected fitness service. FR-048 names manual entry.
    public static class ActivitySources
    {
        public const string Phone = "Phone";
        public const string FitnessService = "FitnessService";
        public const string Manual = "Manual";

        public static readonly string[] All = [Phone, FitnessService, Manual];

        /// <summary>FR-047 device/service sync sources (not FR-048 manual workouts).</summary>
        public static readonly string[] DeviceOrService = [Phone, FitnessService];
    }

    /// <summary>FR-047 daily step rows use this ActivityType so progress analytics exclude them from workout counts.</summary>
    public static class ActivityTypes
    {
        public const string Steps = "Steps";
    }

    /// <summary>
    /// FR-048 manually recorded workout ActivityType values (not profile lifestyle WorkoutType).
    /// Stored on ActivityLogs with Source = Manual. Distinct from FR-047 Steps.
    /// </summary>
    public static class WorkoutActivityTypes
    {
        public const string Cardio = "Cardio";
        public const string Legs = "Legs";
        public const string UpperBody = "UpperBody";
        public const string FullBody = "FullBody";

        public static readonly string[] All = [Cardio, Legs, UpperBody, FullBody];

        public static string DisplayLabel(string value) => value switch
        {
            UpperBody => "Upper Body",
            FullBody => "Full Body",
            _ => value
        };
    }

    // FR-053. The question text itself is not fixed.
    public static class QuestionKinds
    {
        public const string Core = "Core";
        public const string Dynamic = "Dynamic";

        public static readonly string[] All = [Core, Dynamic];
    }

    public static class PlanStatuses
    {
        public const string Expired = "Expired"; // FR-082 early expiry, not period completion
        public static readonly string[] All = ["Draft", "Active", "Completed", Expired];
    }

    public static class AdaptationLevels
    {
        public static readonly string[] All = ["Basic", "Advanced"];
    }

    public static class SlotStatuses
    {
        public static readonly string[] All = ["Planned", "Completed", "Skipped"];
    }

    public static class PreparationModes
    {
        public static readonly string[] All = ["Home", "Restaurant"];
    }

    public static class FoodLogSources
    {
        public const string Manual = "Manual";
        public const string Plan = "Plan";
        public const string AI = "AI";

        public static readonly string[] All = [Manual, Plan, AI];
    }

    public static class PriceSources
    {
        public const string Recorded = "Recorded";
        public const string Estimate = "Estimate";

        public static readonly string[] All = [Recorded, Estimate];
    }

    public static class WaterScheduleStatuses
    {
        public static readonly string[] All = ["Planned", "Completed"];
    }

    // Features whose Free tier is "limited" without a number in the SRS.
    // Daily meal swaps are excluded because FR-016 already sets that limit at one.
    public static class UsageTrackedFeatures
    {
        public static readonly string[] All =
        [
            Features.AiAssistant,
            Features.FoodPhotoAnalysis,
            Features.RestaurantRecommendations
        ];
    }

    public static class ReviewStatuses
    {
        public const string Pending = "Pending";
        public static readonly string[] All = [Pending, "Reviewed"];
    }

    public static class QuestionnaireStatuses
    {
        public static readonly string[] All = ["Pending", "Completed"];
    }

    public static class AnalysisStatuses
    {
        public static readonly string[] All =
            ["PendingConfirmation", "Confirmed", "Discarded"];
    }

    public static class GroceryListTypes
    {
        public static readonly string[] All = ["Basic", "Optimized"];
    }

    public static class MessageSenders
    {
        public static readonly string[] All = ["User", "Assistant"];
    }

    public static class MessageOutcomes
    {
        public static readonly string[] All = ["Answered", "Refused"];
    }

    public static class MediaTypes
    {
        public static readonly string[] All =
            ["BodyPhoto", "FoodPhoto", "ProgressPhoto"];
    }

    public static class VerificationStatuses
    {
        public static readonly string[] All = ["Pending", "Verified", "Rejected"];
    }

    /// <summary>
    /// FR-077 (BR-114): the kinds of resource an administrative audit entry can describe, and the limits the
    /// database enforces on each entry (Scripts/ApplyAdminAuditLog.sql keeps the same values).
    /// </summary>
    /// <summary>FR-077: the stored account status on Users (Scripts/ApplyUserAccountSuspension.sql keeps the same values).</summary>
    public static class AccountStatuses
    {
        public const string Active = "Active";
        public const string Suspended = "Suspended";
        public const int MaxLength = 20;

        public static readonly string[] All = [Active, Suspended];
    }

    // FR-077 catalog retirement. Retired records are kept; they are never offered in new recommendations.
    public static class CatalogStatuses
    {
        public const string Active = "Active";
        public const string Retired = "Retired";
        public const int MaxLength = 20;

        public static readonly string[] All = [Active, Retired];
    }

    public static class AdminAudit
    {
        public const string User = "User";
        public const string Clinic = "Clinic";
        public const string Food = "Food";
        public const string Meal = "Meal";
        public const string Restaurant = "Restaurant";
        public const string RestaurantDish = "RestaurantDish";
        public const string PlatformSetting = "PlatformSetting";
        public static readonly string[] ResourceTypes = [User, Clinic, Food, Meal, Restaurant, RestaurantDish, PlatformSetting];

        /// <summary>Lower-case dotted action names such as <c>user.suspend</c> or <c>catalog.food.retire</c>.</summary>
        public const string ActionPattern = "^[a-z]+(\\.[a-z_]+){1,3}$";
        public const int MaxActionLength = 80;
        public const int MaxResourceIdLength = 100;
        public const int MaxValuesBytes = 16384;

        /// <summary>Keys (any depth, case-insensitive) that are never accepted in before/after values.</summary>
        public const string SensitiveKeyPattern =
            "(password|passwd|secret|token|api[_-]?key|credential|authorization|service[_-]?role|private[_-]?key|connection[_-]?string)";
    }

    /// <summary>FR-076: a dietitian application is Pending until a System Administrator approves or rejects it.</summary>
    public static class DietitianApplicationStatuses
    {
        public const string Pending = "Pending";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public static readonly string[] All = [Pending, Approved, Rejected];
    }

    public static class AvailabilityModes
    {
        public static readonly string[] All = ["Online", "InPerson", "Either"];
    }

    public static class AvailabilityStatuses
    {
        public static readonly string[] All = ["Open", "Removed"];
    }

    public static class AppointmentModes
    {
        public static readonly string[] All = ["Online", "InPerson"];
    }

    public static class AppointmentStatuses
    {
        public static readonly string[] All =
            ["PendingDeposit", "Booked", "Cancelled", "Completed", "Rescheduled"];
    }

    public static class AssignmentStatuses
    {
        public static readonly string[] All = ["Active", "Ended"];
    }

    // FR-073: provenance of Appointments.ClinicID.
    public static class ClinicAttributions
    {
        public const string Booking = "Booking";
        public const string Independent = "Independent";
        public const string Unresolved = "Unresolved";
        public static readonly string[] All = [Booking, Independent, Unresolved];
    }

    // FR-073: DietitianClinicChanges.Source.
    public static class ClinicChangeSources
    {
        public const string ClinicAdmin = "ClinicAdmin";
        public const string Baseline = "Baseline";
        public static readonly string[] All = [ClinicAdmin, Baseline];
    }

    // FR-073: DietitianAvailabilityChanges.Action and ActorType.
    public static class AvailabilityChangeActions
    {
        public static readonly string[] All = ["Created", "Edited", "Removed", "Deleted"];
    }

    public static class AvailabilityChangeActors
    {
        public static readonly string[] All = ["Dietitian", "ClinicAdmin", "Admin", "Backend", "Database"];
    }

    public static class SubscriptionStatuses
    {
        // FR-083 (proposed): Pending = checkout opened, not paid; never grants Premium.
        public const string Pending = "Pending";
        public const string Active = "Active";
        public const string Expired = "Expired";
        public const string Cancelled = "Cancelled";

        public static readonly string[] All = [Active, Expired, Cancelled, Pending];
    }

    // FR-083 (proposed, owner-approved business rules 2026-12-23): one Premium option, one calendar
    // month, USD 25, simulated providers only, 7-day manual renewal window, 15-minute checkout.
    public static class SubscriptionPricing
    {
        public const decimal PremiumMonthlyAmount = 25.00m;
        public const string Currency = "USD";
        public const int RenewalWindowDays = 7;
        public static readonly TimeSpan CheckoutLifetime = TimeSpan.FromMinutes(15);
    }

    public static class SubscriptionPeriodSources
    {
        public const string Paid = "Paid";
        public const string Granted = "Granted";

        public static readonly string[] All = [Paid, Granted];
    }

    public static class PaymentMethods
    {
        public const string Card = "Card";
        public const string Whish = "Whish";
        public const string Omt = "OMT";

        public static readonly string[] All = [Card, Whish, Omt];
    }

    public static class PaymentPurposes
    {
        public const string AppointmentDeposit = "AppointmentDeposit";
        public const string Subscription = "Subscription";
        public const string ClinicPlatformFee = "ClinicPlatformFee";

        public static readonly string[] All =
            [AppointmentDeposit, Subscription, ClinicPlatformFee];
    }

    public static class PaymentStatuses
    {
        public const string Pending = "Pending";
        public const string Succeeded = "Succeeded";
        public const string Failed = "Failed";
        /// <summary>FR-065: a settled deposit returned after a dietitian cancellation.</summary>
        public const string Refunded = "Refunded";
        /// <summary>
        /// FR-069 (BR-060): the provider confirmed a payment that cannot be used (late, duplicate or
        /// wrong amount). It must be voided or refunded; the appointment is never confirmed by it.
        /// </summary>
        public const string RefundPending = "RefundPending";
        /// <summary>FR-069 (BR-060): a RefundPending payment that the provider voided or refunded.</summary>
        public const string Reversed = "Reversed";

        public static readonly string[] All =
            [Pending, Succeeded, Failed, Refunded, RefundPending, Reversed];
    }

    /// <summary>FR-069: why a payment attempt ended as Failed or RefundPending.</summary>
    /// <summary>FR-070: state of a payment confirmation email (PaymentConfirmationEmails.Status).</summary>
    public static class PaymentConfirmationEmailStatuses
    {
        public const string Sending = "Sending";
        public const string Sent = "Sent";
        public const string Failed = "Failed";

        public static readonly string[] All = [Sending, Sent, Failed];
    }

    public static class PaymentStatusReasons
    {
        public const string Declined = "Declined";
        public const string Abandoned = "Abandoned";
        public const string Expired = "Expired";
        public const string Superseded = "Superseded";
        public const string ProviderRecordLost = "ProviderRecordLost";
        public const string ProviderUnavailable = "ProviderUnavailable";
        public const string AppointmentCancelled = "AppointmentCancelled";
        public const string LateAfterHold = "LateAfterHold";
        public const string Duplicate = "Duplicate";
        public const string AmountMismatch = "AmountMismatch";

        public static readonly string[] All =
        [
            Declined, Abandoned, Expired, Superseded, ProviderRecordLost, ProviderUnavailable,
            AppointmentCancelled, LateAfterHold, Duplicate, AmountMismatch,
        ];
    }

    /// <summary>FR-069 (BR-058): what the backend did with an accepted provider callback.</summary>
    public static class PaymentCallbackOutcomes
    {
        /// <summary>The provider's verified status changed the payment.</summary>
        public const string Applied = "Applied";
        /// <summary>Verified, but the payment already had that status.</summary>
        public const string NoChange = "NoChange";
        /// <summary>The provider did not confirm what the callback claimed; nothing changed.</summary>
        public const string Unverified = "Unverified";
        /// <summary>No payment matches the provider reference; nothing changed.</summary>
        public const string PaymentNotFound = "PaymentNotFound";

        public static readonly string[] All = [Applied, NoChange, Unverified, PaymentNotFound];
    }

    public static class ClinicFeeStatuses
    {
        public static readonly string[] All = ["Due", "Paid", "Waived"];
    }

    public static class NotificationTypes
    {
        public static readonly string[] All =
        [
            "Meal",
            "Water",
            "Drink",
            "Appointment",
            "PlanningReview",
            "PlanGenerated",
            "Progress",
            "AccountDeletion"
        ];
    }

    public static class AccessModes
    {
        public const string Included = "Included";
        public const string Limited = "Limited";
        public const string Unavailable = "Unavailable";
        public const string Basic = "Basic";
        public const string Advanced = "Advanced";
        public const string Optimized = "Optimized";
        public const string Detailed = "Detailed";

        public static readonly string[] All =
        [
            Included,
            Limited,
            Unavailable,
            Basic,
            Advanced,
            Optimized,
            Detailed
        ];
    }

    public static class Features
    {
        public const string NutritionAssessment = "NutritionAssessment";
        public const string BasicMealPlan = "BasicMealPlan";
        public const string DailyMealSwap = "DailyMealSwap";
        public const string MultipleMealSwaps = "MultipleMealSwaps";
        public const string MultiDayPlanEditing = "MultiDayPlanEditing";
        public const string AiAssistant = "AiAssistant";
        public const string FoodPhotoAnalysis = "FoodPhotoAnalysis";
        public const string AdaptiveMealPlan = "AdaptiveMealPlan";
        public const string GroceryList = "GroceryList";
        public const string RestaurantRecommendations = "RestaurantRecommendations";
        public const string BudgetOptimization = "BudgetOptimization";
        public const string ProgressAnalytics = "ProgressAnalytics";
        public const string WeeklyNutritionReport = "WeeklyNutritionReport";

        public static readonly string[] All =
        [
            NutritionAssessment,
            BasicMealPlan,
            DailyMealSwap,
            MultipleMealSwaps,
            MultiDayPlanEditing,
            AiAssistant,
            FoodPhotoAnalysis,
            AdaptiveMealPlan,
            GroceryList,
            RestaurantRecommendations,
            BudgetOptimization,
            ProgressAnalytics,
            WeeklyNutritionReport
        ];
    }

    public static class Plans
    {
        public static readonly Guid Free =
            Guid.Parse("f0000001-0000-4000-8000-000000000000");

        public static readonly Guid Premium =
            Guid.Parse("f0000002-0000-4000-8000-000000000000");
    }
}

internal static class CheckSql
{
    public static string In(string column, params string[] values)
    {
        var list = string.Join(", ", values.Select(value => $"'{value}'"));
        return $"\"{column}\" IN ({list})";
    }

    public static string Positive(string column) => $"\"{column}\" > 0";

    public static string NonNegative(string column) => $"\"{column}\" >= 0";

    public static string NullOrPositive(string column) =>
        $"\"{column}\" IS NULL OR \"{column}\" > 0";

    public static string NullOrNonNegative(string column) =>
        $"\"{column}\" IS NULL OR \"{column}\" >= 0";

    public static string BothNullOrBothPresent(string left, string right) =>
        $"(\"{left}\" IS NULL AND \"{right}\" IS NULL) OR (\"{left}\" IS NOT NULL AND \"{right}\" IS NOT NULL)";

    // Three stored characters, comparable only when the codes are identical.
    // The SRS does not name a currency or a conversion source.
    public static string CurrencyCode(string column) =>
        $"\"{column}\" ~ '^[A-Z]{{3}}$'";

    public static string NullOrCurrencyCode(string column) =>
        $"\"{column}\" IS NULL OR \"{column}\" ~ '^[A-Z]{{3}}$'";
}
