using SmartNutrition.Assistant;
using SmartNutrition.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

public class FoodPhotoAnalysisProviderMessageTests
{
    [Fact]
    public void Quota_exhausted_codes_use_billing_message()
    {
        var exhausted = new NutritionAssistantUpstreamError(
            429,
            "insufficient_quota",
            "credit_balance_exhausted");

        Assert.True(OpenAiCompatibleFoodPhotoAnalysisProvider.IsQuotaExhausted(exhausted));
        Assert.Equal(
            OpenAiCompatibleFoodPhotoAnalysisProvider.ClientSafeQuotaExhaustedMessage,
            OpenAiCompatibleFoodPhotoAnalysisProvider.ClientSafeMessage(exhausted));
        Assert.DoesNotContain("sk-", OpenAiCompatibleFoodPhotoAnalysisProvider.ClientSafeMessage(exhausted));
    }

    [Fact]
    public void Other_provider_failures_keep_generic_safe_message()
    {
        var other = new NutritionAssistantUpstreamError(500, "server_error", "internal_error");

        Assert.False(OpenAiCompatibleFoodPhotoAnalysisProvider.IsQuotaExhausted(other));
        Assert.Equal(
            OpenAiCompatibleFoodPhotoAnalysisProvider.ClientSafeProviderErrorMessage,
            OpenAiCompatibleFoodPhotoAnalysisProvider.ClientSafeMessage(other));
    }
}
