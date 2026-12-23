namespace SmartNutrition.Models.Professional;

/// <summary>
/// FR-067 Dietitian Pricing. The signed-in dietitian's single consultation price (BR-018:
/// one price for online and in-person). Price and currency are both null when no price is set.
/// </summary>
public sealed class DietitianPricingResponse
{
    public decimal? ConsultationPrice { get; init; }
    public string? ConsultationCurrency { get; init; }
    public bool HasPrice { get; init; }

    /// <summary>50% of the price (BR-019 / FR-068), same rounding as booking. Null without a price.</summary>
    public decimal? RequiredDepositAmount { get; init; }
    public int DepositPercent { get; init; } = 50;

    public bool AppliesToOnline { get; init; } = true;
    public bool AppliesToInPerson { get; init; } = true;

    /// <summary>Pending, Verified or Rejected. Users see the price only while Verified.</summary>
    public string VerificationStatus { get; init; } = string.Empty;
    public bool VisibleToUsers { get; init; }

    public IReadOnlyList<ConsultationCurrencyRule> SupportedCurrencies { get; init; } = [];
}

public sealed class ConsultationCurrencyRule
{
    public string Code { get; init; } = string.Empty;
    public decimal MaxPrice { get; init; }
    public int DecimalPlaces { get; init; }
}

/// <summary>
/// Set, update or clear the price. Both null clears it; both present sets it.
/// There is deliberately no dietitian id: the caller's own profile is always the target.
/// </summary>
public sealed class UpdateDietitianPricingRequest
{
    public decimal? ConsultationPrice { get; init; }
    public string? ConsultationCurrency { get; init; }
}
