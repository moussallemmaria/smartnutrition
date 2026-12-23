using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-067 price rules (approved 2026-12-12). One price per dietitian for online and in-person
/// (BR-018). USD: &gt; 0, at most 1,000, up to 2 decimals. LBP: &gt; 0, at most 100,000,000,
/// whole numbers. No currency conversion.
/// </summary>
public static class ConsultationPriceRules
{
    public static readonly IReadOnlyList<ConsultationCurrencyRule> Currencies =
    [
        new() { Code = "USD", MaxPrice = 1_000m, DecimalPlaces = 2 },
        new() { Code = "LBP", MaxPrice = 100_000_000m, DecimalPlaces = 0 },
    ];

    public sealed record Validation(bool Ok, decimal? Price, string? Currency, string? Field, string? Error)
    {
        public bool Clears => Ok && Price is null;
    }

    /// <summary>Both null clears the price. Otherwise both must be present and valid.</summary>
    public static Validation Validate(decimal? price, string? currency)
    {
        var hasCurrency = !string.IsNullOrWhiteSpace(currency);
        if (price is null && !hasCurrency)
        {
            return new Validation(true, null, null, null, null);
        }

        if (price is null)
        {
            return Fail("consultationPrice", "Enter a price, or clear both the price and the currency.");
        }

        if (!hasCurrency)
        {
            return Fail("consultationCurrency", "Choose USD or LBP for the price.");
        }

        var code = currency!.Trim().ToUpperInvariant();
        var rule = Currencies.FirstOrDefault(item => item.Code == code);
        if (rule is null)
        {
            return Fail("consultationCurrency", "Currency must be USD or LBP.");
        }

        var amount = price.Value;
        if (amount <= 0)
        {
            return Fail("consultationPrice", "The price must be greater than zero.");
        }

        if (amount > rule.MaxPrice)
        {
            return Fail(
                "consultationPrice",
                $"The price cannot be more than {rule.MaxPrice.ToString("N0", CultureInfo.InvariantCulture)} {rule.Code}.");
        }

        if (decimal.Round(amount, rule.DecimalPlaces) != amount)
        {
            return Fail(
                "consultationPrice",
                rule.DecimalPlaces == 0
                    ? $"{rule.Code} prices must be whole numbers."
                    : $"{rule.Code} prices can have at most {rule.DecimalPlaces} decimal places.");
        }

        // Normalise the scale so 80.5 and 80.50 store the same value.
        return new Validation(true, decimal.Round(amount, rule.DecimalPlaces), code, null, null);
    }

    private static Validation Fail(string field, string error) => new(false, null, null, field, error);
}

/// <summary>
/// FR-067 Dietitian Pricing. The signed-in Dietitian reads and sets, updates or clears their own
/// consultation price. Only Dietitians.ConsultationPrice and ConsultationCurrency are written,
/// on the caller's own row, through the user-scoped (RLS) connection. Existing appointments keep
/// their stored price, currency and deposit; FR-060 browse and FR-063 booking read the new price.
/// </summary>
public sealed class DietitianPricingService
{
    private readonly IUserDatabase _database;

    public DietitianPricingService(IUserDatabase database)
    {
        _database = database;
    }

    public async Task<MealPlanResult<DietitianPricingResponse>> GetAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianPricingResponse>.Fail(gate.Value.Outcome, gate.Value.Message);
        }

        var dietitian = await db.Dietitians.AsNoTracking()
            .SingleAsync(item => item.DietitianID == userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianPricingResponse>.Ok(Map(dietitian));
    }

    public async Task<MealPlanResult<DietitianPricingResponse>> UpdateAsync(
        Guid userId,
        UpdateDietitianPricingRequest? request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        // Role first, so a non-dietitian is told it is forbidden rather than how to fix the amount.
        var gate = await EnsureDietitianAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianPricingResponse>.Fail(gate.Value.Outcome, gate.Value.Message);
        }

        var check = ConsultationPriceRules.Validate(request?.ConsultationPrice, request?.ConsultationCurrency);
        if (!check.Ok)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianPricingResponse>.Fail(MealPlanOutcome.InvalidRequest, check.Error);
        }

        // Always the caller's own row; no client-supplied id exists in the request.
        var dietitian = await db.Dietitians
            .SingleAsync(item => item.DietitianID == userId, cancellationToken);
        dietitian.ConsultationPrice = check.Price;
        dietitian.ConsultationCurrency = check.Currency;
        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianPricingResponse>.Ok(Map(dietitian));
    }

    private static DietitianPricingResponse Map(Dietitian dietitian)
    {
        var hasPrice = dietitian.ConsultationPrice is > 0
            && !string.IsNullOrWhiteSpace(dietitian.ConsultationCurrency);
        var price = hasPrice ? dietitian.ConsultationPrice : null;
        var currency = hasPrice ? dietitian.ConsultationCurrency!.Trim().ToUpperInvariant() : null;
        var verified = string.Equals(dietitian.VerificationStatus, "Verified", StringComparison.Ordinal);
        return new DietitianPricingResponse
        {
            ConsultationPrice = price,
            ConsultationCurrency = currency,
            HasPrice = hasPrice,
            RequiredDepositAmount = price is decimal value ? AppointmentBookingService.DepositOf(value) : null,
            VerificationStatus = dietitian.VerificationStatus,
            VisibleToUsers = hasPrice && verified,
            SupportedCurrencies = ConsultationPriceRules.Currencies,
        };
    }

    private static async Task<(MealPlanOutcome Outcome, string Message)?> EnsureDietitianAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return (MealPlanOutcome.NotFound, "Your account was not found.");
        }

        if (!string.Equals(user.Role, DomainRules.Roles.Dietitian, StringComparison.Ordinal))
        {
            return (MealPlanOutcome.NotDietitian, "Consultation pricing is for dietitian accounts.");
        }

        var hasProfile = await db.Dietitians.AsNoTracking()
            .AnyAsync(item => item.DietitianID == userId, cancellationToken);
        if (!hasProfile)
        {
            return (MealPlanOutcome.NotFound, "Your dietitian profile was not found.");
        }

        return null;
    }
}
