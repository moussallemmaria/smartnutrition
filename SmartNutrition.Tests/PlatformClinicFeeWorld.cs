using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.PlatformFees;
using SmartNutrition.Payments;
using SmartNutrition.PlatformFees;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-075 test world on the FR-069 in-memory payment fixture (simulated provider, adjustable clock). The clock starts
/// on 2026-12-13 10:00 UTC (12:00 in Beirut), so the current billing month is December 2026, already past its due
/// date. Accounts: two clinic administrators with one clinic each, a third clinic that starts billing in January, a
/// System Administrator, plus the fixture's Regular User and Dietitian.
/// </summary>
internal sealed class PlatformClinicFeeWorld
{
    public static readonly DateOnly December = new(2026, 12, 1);
    public static readonly DateOnly January = new(2027, 1, 1);
    public static readonly DateOnly February = new(2027, 2, 1);

    private PlatformClinicFeeWorld(DepositPaymentServiceTests.Fx fx)
    {
        Fx = fx;
    }

    public DepositPaymentServiceTests.Fx Fx { get; }
    public Guid ManagerId { get; } = Guid.NewGuid();
    public Guid OtherManagerId { get; } = Guid.NewGuid();
    public Guid SystemAdminId { get; } = Guid.NewGuid();
    public Guid ClinicId { get; } = Guid.NewGuid();
    public Guid OtherClinicId { get; } = Guid.NewGuid();
    public Guid LaterClinicId { get; } = Guid.NewGuid();

    public static async Task<PlatformClinicFeeWorld> CreateAsync()
    {
        var world = new PlatformClinicFeeWorld(await DepositPaymentServiceTests.Fx.CreateAsync());
        await using var db = world.Fx.Context();
        var created = DepositPaymentServiceTests.Start.UtcDateTime.AddDays(-30);
        db.Users.AddRange(
            new User { UserID = world.ManagerId, FullName = "Clinic Manager", Email = $"{world.ManagerId:N}@clinic.test", Role = "ClinicAdmin", CreatedAt = created },
            new User { UserID = world.OtherManagerId, FullName = "Other Manager", Email = $"{world.OtherManagerId:N}@clinic.test", Role = "ClinicAdmin", CreatedAt = created },
            new User { UserID = world.SystemAdminId, FullName = "Platform Admin", Email = $"{world.SystemAdminId:N}@admin.test", Role = "Admin", CreatedAt = created });
        db.Clinics.AddRange(
            new Clinic { ClinicID = world.ClinicId, ClinicName = "Alpha Clinic", ManagerUserID = world.ManagerId, BillingStartMonth = December },
            new Clinic { ClinicID = world.OtherClinicId, ClinicName = "Beta Clinic", ManagerUserID = world.OtherManagerId, BillingStartMonth = December },
            new Clinic { ClinicID = world.LaterClinicId, ClinicName = "Gamma Clinic", ManagerUserID = world.OtherManagerId, BillingStartMonth = January });
        await db.SaveChangesAsync();
        return world;
    }

    public PlatformFeeService Fees() => new(Fx, Fx.Clock);

    public ClinicFeePaymentService Payments() => new(Fx, Fx.Catalog(), Fx.Clock);

    public DepositPaymentService Deposits(bool withFees = true) =>
        new(Fx, Fx, Fx.Catalog(), Fx.Clock, logger: null, fees: withFees ? Payments() : null);

    public void At(int year, int month, int day, int hourUtc = 10) =>
        Fx.Clock.Set(new DateTimeOffset(year, month, day, hourUtc, 0, 0, TimeSpan.Zero));

    public async Task<PlatformFeeScheduleResponse> PriceAsync(decimal amount, DateOnly month)
    {
        var result = await Fees().ConfigureAsync(
            SystemAdminId, new ConfigurePlatformFeeRequest { Amount = amount, EffectiveMonth = month.ToString("yyyy-MM") }, default);
        Assert.True(result.Outcome == ClinicManagementOutcome.Ok, result.Message);
        return result.Value!;
    }

    public async Task<ClinicPlatformFeesResponse> ClinicViewAsync(Guid? clinicId = null, Guid? viewer = null)
    {
        var result = await Fees().GetClinicFeesAsync(viewer ?? ManagerId, clinicId ?? ClinicId, default);
        Assert.True(result.Outcome == ClinicManagementOutcome.Ok, result.Message);
        return result.Value!;
    }

    /// <summary>The first price (25 USD from December) and the clinic's December fee.</summary>
    public async Task<PlatformFeeItemResponse> DecemberFeeAsync(decimal amount = 25m)
    {
        await PriceAsync(amount, December);
        return (await ClinicViewAsync()).Current!;
    }

    public async Task<PlatformFeeAttemptResponse> StartAsync(Guid feeId, string method = "Card", Guid? clinicId = null, Guid? user = null)
    {
        var result = await Payments().StartAttemptAsync(user ?? ManagerId, clinicId ?? ClinicId, feeId, method, default);
        Assert.True(result.Outcome == ClinicManagementOutcome.Ok, result.Message);
        return result.Value!;
    }

    /// <summary>Chooses an action on the simulated checkout page; returns the signed callback (a hint only).</summary>
    public async Task<ProviderCallbackEnvelope> SubmitAsync(PlatformFeeAttemptResponse attempt, SimulatedCheckoutAction action)
    {
        var reference = (await PaymentAsync(attempt.PaymentId)).ProviderReference!;
        var submission = Fx.Simulator.Submit(reference, DepositPaymentServiceTests.Fx.Token(attempt.CheckoutPath!), action);
        Assert.True(submission.Accepted, submission.RefusalCode);
        return submission.Callback!;
    }

    public async Task<PlatformFeeAttemptResponse> VerifyAsync(PlatformFeeAttemptResponse attempt)
    {
        var result = await Payments().VerifyAttemptAsync(ManagerId, ClinicId, attempt.FeeId, attempt.PaymentId, default);
        Assert.True(result.Outcome == ClinicManagementOutcome.Ok, result.Message);
        return result.Value!;
    }

    public async Task<Payment> PaymentAsync(Guid paymentId)
    {
        await using var db = Fx.Context();
        return await db.Payments.AsNoTracking().SingleAsync(item => item.PaymentID == paymentId);
    }

    public async Task<ClinicPlatformFee> FeeAsync(Guid feeId)
    {
        await using var db = Fx.Context();
        return await db.ClinicPlatformFees.AsNoTracking().SingleAsync(item => item.FeeID == feeId);
    }

    public async Task<List<ClinicPlatformFee>> AllFeesAsync()
    {
        await using var db = Fx.Context();
        return await db.ClinicPlatformFees.AsNoTracking().OrderBy(item => item.ClinicID).ThenBy(item => item.PeriodStart).ToListAsync();
    }
}
