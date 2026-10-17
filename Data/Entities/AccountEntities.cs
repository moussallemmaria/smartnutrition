namespace SmartNutrition.Data;

// One profile per user. Gender and workout type come from SRS FR-002.
public class UserProfile
{
    public Guid UserID { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Gender { get; set; }
    public decimal? HeightCm { get; set; }
    public decimal? WeightKg { get; set; }
    public string? ActivityLevel { get; set; }
    public string? WorkoutType { get; set; }
    public string? Goal { get; set; }
    public decimal? DailyBudget { get; set; }

    // Present only together with DailyBudget. No currency is assumed.
    public string? BudgetCurrency { get; set; }
    public short? PreferredMealsPerDay { get; set; }

    // FR-002 names planning preferences and does not list their contents.
    public string? PlanningPreferences { get; set; }

    // IANA time zone. The free meal-swap day is evaluated in this zone.
    // The database default is Asia/Beirut.
    public string TimeZone { get; set; } = "Asia/Beirut";

    public User User { get; set; } = null!;
}

public class Allergen
{
    public Guid AllergenID { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class UserAllergy
{
    public Guid UserID { get; set; }
    public Guid AllergenID { get; set; }
}

public class DietaryPreference
{
    public Guid DietaryPreferenceID { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class UserDietaryPreference
{
    public Guid UserID { get; set; }
    public Guid DietaryPreferenceID { get; set; }
}

public class Cuisine
{
    public Guid CuisineID { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class UserCuisine
{
    public Guid UserID { get; set; }
    public Guid CuisineID { get; set; }
}

// A dislike points at a catalog food or a name that is not in the catalog yet.
public class UserFoodDislike
{
    public Guid DislikeID { get; set; }
    public Guid UserID { get; set; }
    public Guid? FoodID { get; set; }
    public string? CustomName { get; set; }
}

public class MedicalCondition
{
    public Guid ConditionID { get; set; }
    public Guid UserID { get; set; }
    public string ConditionName { get; set; } = string.Empty;
    public string ReviewStatus { get; set; } = "Pending";

    // FR-040. Stays false until a dietitian consultation allows automatic planning.
    // The future plan-generation service is the gate. A row constraint cannot decide that workflow.
    public bool AutomaticPlanningAllowed { get; set; }
    public DateTime RecordedAt { get; set; }
}

// Keeps the previous goal when FR-083 changes the current profile goal.
public class GoalChange
{
    public Guid GoalChangeID { get; set; }
    public Guid UserID { get; set; }
    public string? PreviousGoal { get; set; }
    public string NewGoal { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; }
}

// Admin-managed values such as a future clinic fee amount. No amount is seeded.
public class PlatformSetting
{
    public string SettingKey { get; set; } = string.Empty;
    public string SettingValue { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
}

// FR-004. The request is stored. What is deleted or anonymized waits on the
// retention policy, which the SRS does not define.
public class AccountDeletionRequest
{
    public Guid DeletionRequestID { get; set; }
    public Guid UserID { get; set; }
    public DateTime RequestedAt { get; set; }
}
