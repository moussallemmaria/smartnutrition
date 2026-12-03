using SmartNutrition.Models.Nutrition;

namespace SmartNutrition.Models.Planning;

// FR-025 / FR-051–FR-055. DTOs for adaptive next-plan review.

public sealed class AdaptiveAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required string AdaptationLevel { get; init; }
    public required bool IsAdvanced { get; init; }
    public string? Message { get; init; }
}

public sealed class PlanningReviewStatusResponse
{
    public required bool ReviewRequired { get; init; }
    public required bool MainAppLocked { get; init; }
    public required bool QuestionnaireCompleted { get; init; }
    public required bool CanGenerate { get; init; }
    public Guid? QuestionnaireId { get; init; }
    public Guid? PreviousPlanId { get; init; }
    public DateOnly? PreviousPlanEndDate { get; init; }
    public required AdaptiveAccessResponse Access { get; init; }
    public string? Message { get; init; }
}

public sealed class PlanningQuestionResponse
{
    public required string QuestionCode { get; init; }
    public required string QuestionKind { get; init; }
    public required string Prompt { get; init; }
    public required string InputType { get; init; }
    public IReadOnlyList<string>? Choices { get; init; }
    public string? AnswerText { get; init; }
    public required bool Required { get; init; }
}

public sealed class PlanningQuestionnaireResponse
{
    public required Guid QuestionnaireId { get; init; }
    public required string Status { get; init; }
    public required bool Completed { get; init; }
    public required int CurrentIndex { get; init; }
    public required IReadOnlyList<PlanningQuestionResponse> Questions { get; init; }
    public required AdaptiveAccessResponse Access { get; init; }
    public IReadOnlyList<string> AdaptationReasonsPreview { get; init; } = [];
}

public sealed class AnswerPlanningQuestionRequest
{
    public string AnswerText { get; init; } = string.Empty;
}

public sealed class AdaptiveMealPlanResponse
{
    public required MealPlanResponse Plan { get; init; }
    public required string AdaptationLevel { get; init; }
    public required IReadOnlyList<string> AdaptationReasons { get; init; }
    public required AdaptiveAccessResponse Access { get; init; }
}
