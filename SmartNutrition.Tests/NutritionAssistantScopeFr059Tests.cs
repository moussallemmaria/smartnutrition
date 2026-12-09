using SmartNutrition.Assistant;
using Xunit;

namespace SmartNutrition.Tests;

// FR-059 / BR-006: unrelated questions get a scope response instead of a normal answer.
public class NutritionAssistantScopeFr059Tests
{
    [Theory]
    [InlineData("How many calories in oats?")]
    [InlineData("Is yogurt high in protein?")]
    [InlineData("What should I eat before a workout?")]
    [InlineData("Meal planning tips for protein?")]
    [InlineData("Can you adjust my meal plan for lunch?")]
    [InlineData("How much water should I drink?")]
    [InlineData("Low-fat snacks please")]
    [InlineData("Is my BMI healthy?")]
    [InlineData("Best foods for weight loss")]
    public void Nutrition_questions_are_in_scope(string question)
    {
        Assert.True(NutritionAssistantScope.IsNutritionRelated(question));
    }

    [Theory]
    [InlineData("What is my father's birthday?")]
    [InlineData("How do I submit my form?")]
    [InlineData("Plan a trip to Paris")]
    [InlineData("Write a Python sorting algorithm")]
    [InlineData("Who won the football match?")]
    [InlineData("What's the weather tomorrow?")]
    [InlineData("Tell me a joke")]
    [InlineData("What is the capital of France?")]
    [InlineData("")]
    [InlineData(null)]
    public void Unrelated_questions_are_out_of_scope(string? question)
    {
        Assert.False(NutritionAssistantScope.IsNutritionRelated(question));
        Assert.False(NutritionAssistantScope.IsInScope(question, conversationIsAboutNutrition: false));
    }

    [Theory]
    [InlineData("And for tomorrow?")]
    [InlineData("What about two of them?")]
    [InlineData("Is that okay every day?")]
    public void Short_follow_ups_continue_a_nutrition_conversation(string followUp)
    {
        Assert.True(NutritionAssistantScope.IsInScope(followUp, conversationIsAboutNutrition: true));
        Assert.False(NutritionAssistantScope.IsInScope(followUp, conversationIsAboutNutrition: false));
    }

    [Theory]
    [InlineData("Who won the election?")]
    [InlineData("Now write me a poem about the sea")]
    [InlineData("Ok thanks, now can you help me write a long cover letter for a software engineering job application")]
    public void Unrelated_requests_are_refused_even_inside_a_nutrition_conversation(string message)
    {
        Assert.False(NutritionAssistantScope.IsInScope(message, conversationIsAboutNutrition: true));
    }
}
