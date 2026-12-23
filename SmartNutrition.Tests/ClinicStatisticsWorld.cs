using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-074 test world (in-memory; no database is contacted). The clock is 2026-12-13 10:00 UTC (12:00 in Beirut), so
/// the current month is December 2026 and Asia/Beirut is UTC+2.
/// <para>Clinic A (managed by <see cref="AdminId"/>, who also manages clinic C): current dietitians Alice and Bea,
/// former dietitian Dana (now in no clinic). Clinic B belongs to <see cref="OtherAdminId"/>.</para>
/// <para>December appointments of clinic A (Booking; 60 USD unless stated; deposit 30), with their deposits:</para>
/// <code>
/// A1  Booked     Dec 20  Alice C1  Succeeded 30 (Simulated)
/// A2  Booked     Dec 5   Alice C2  Succeeded 30 (IsolatedTest)              past
/// A3  Cancelled  Dec 8   Dana  C1  Succeeded 30 (no provider: not a test)   user cancellation, deposit kept
/// A4  Cancelled  Dec 9   Alice C3  Refunded 30 (Simulated)                   dietitian cancellation
/// A5  Rescheduled Dec 10 Alice C2  (deposit moved to A6)
/// A6  Booked     Dec 22  Alice C2  Succeeded 30 (Simulated)                  replacement of A5
/// A7  PendingDeposit Dec 23 Alice C3  Failed 30, Pending 30 (Simulated)
/// A8  Cancelled  Dec 11  Alice C1  RefundPending 30, Reversed 30 (Simulated)
/// A9  Completed  Dec 1   Alice C1  (stored Completed)
/// A10 Booked     Dec 18  Dana  C3  4,500,000 LBP, Succeeded 2,250,000 LBP (Simulated)
/// A11 Booked     Dec 19  Alice C2  50 EUR, Succeeded 25 EUR (Simulated)
/// D0  Booked     Nov 30 22:30 UTC = Dec 1 00:30 Beirut, Alice C3            past
/// E0  Booked     Dec 31 21:30 UTC = Dec 31 23:30 Beirut, Alice C1
/// </code>
/// Outside December (clinic A): N1 Booked Nov 30 21:30 UTC = Nov 30 23:30 Beirut (Alice C1, Succeeded 30);
/// E1 Booked Dec 31 22:30 UTC = Jan 1 00:30 Beirut (Alice C1); J1 Booked Jan 5 2027 (Alice C1).
/// Never counted for clinic A: an Unresolved and an Independent booking (with deposits), clinic B's and clinic C's
/// bookings, and a platform-fee payment of clinic A.
/// </summary>
internal sealed class ClinicStatisticsWorld : ITrustedDatabase
{
    public static readonly DateTimeOffset Start = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly InMemoryDatabaseRoot Root = new();
    private readonly string _name = Guid.NewGuid().ToString();

    public DepositPaymentServiceTests.AdjustableClock Clock { get; } = new(Start);
    public bool TrustedConfigured { get; set; } = true;
    public AppointmentBookingServiceTests.QueryCounter? Queries { get; set; }

    public Guid AdminId { get; } = Guid.NewGuid();
    public Guid OtherAdminId { get; } = Guid.NewGuid();
    public Guid PlatformAdminId { get; } = Guid.NewGuid();
    public Guid ClinicId { get; } = Guid.NewGuid();
    public Guid OtherClinicId { get; } = Guid.NewGuid();
    public Guid SecondOwnClinicId { get; } = Guid.NewGuid();
    public Guid AliceId { get; } = Guid.NewGuid();
    public Guid BeaId { get; } = Guid.NewGuid();
    public Guid DanaId { get; } = Guid.NewGuid();
    public Guid OtherClinicDietitianId { get; } = Guid.NewGuid();
    public Guid SecondOwnClinicDietitianId { get; } = Guid.NewGuid();
    public Guid Client1 { get; } = Guid.NewGuid();
    public Guid Client2 { get; } = Guid.NewGuid();
    public Guid Client3 { get; } = Guid.NewGuid();

    public Guid A5 { get; } = Guid.NewGuid();
    public Guid A6 { get; } = Guid.NewGuid();

    bool ITrustedDatabase.IsConfigured => TrustedConfigured;

    Task<UserDatabaseScope> ITrustedDatabase.BeginAsync(CancellationToken cancellationToken) =>
        Task.FromResult(UserDatabaseScope.ForTests(Context()));

    public ClinicStatisticsService Service() => new(this, Clock);

    public ApplicationDbContext Context()
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name, Root);
        if (Queries is not null)
        {
            builder.UseMemoryCache(AppointmentBookingServiceTests.QueryCounter.NoQueryCache).AddInterceptors(Queries);
        }

        return new ApplicationDbContext(builder.Options);
    }

    public static DateTime Dec(int day, int hour = 10) => new(2026, 12, day, hour, 0, 0, DateTimeKind.Utc);

    public static async Task<ClinicStatisticsWorld> CreateAsync()
    {
        var world = new ClinicStatisticsWorld();
        await using var db = world.Context();
        db.Users.AddRange(
            User(world.AdminId, "ClinicAdmin", "Clinic Admin"),
            User(world.OtherAdminId, "ClinicAdmin", "Other Admin"),
            User(world.PlatformAdminId, "Admin", "Platform Admin"),
            User(world.AliceId, "Dietitian", "Alice Current"),
            User(world.BeaId, "Dietitian", "Bea Current"),
            User(world.DanaId, "Dietitian", "Dana Former"),
            User(world.OtherClinicDietitianId, "Dietitian", "Elsewhere Dietitian"),
            User(world.SecondOwnClinicDietitianId, "Dietitian", "Clinic C Dietitian"),
            User(world.Client1, "User", "Secret Client One"),
            User(world.Client2, "User", "Secret Client Two"),
            User(world.Client3, "User", "Secret Client Three"));
        db.Clinics.AddRange(
            new Clinic { ClinicID = world.ClinicId, ClinicName = "Clinic A", ManagerUserID = world.AdminId },
            new Clinic { ClinicID = world.SecondOwnClinicId, ClinicName = "Clinic C", ManagerUserID = world.AdminId },
            new Clinic { ClinicID = world.OtherClinicId, ClinicName = "Clinic B", ManagerUserID = world.OtherAdminId });
        db.Dietitians.AddRange(
            Dietitian(world.AliceId, world.ClinicId),
            Dietitian(world.BeaId, world.ClinicId),
            Dietitian(world.DanaId, null),
            Dietitian(world.OtherClinicDietitianId, world.OtherClinicId),
            Dietitian(world.SecondOwnClinicDietitianId, world.SecondOwnClinicId));

        var a = world.ClinicId;
        void Add(Guid id, Guid? client, Guid dietitian, string status, DateTime starts, Guid? clinic,
            string attribution = "Booking", decimal price = 60m, string currency = "USD", Guid? rescheduledFrom = null) =>
            db.Appointments.Add(new Appointment
            {
                AppointmentID = id,
                UserID = client,
                DietitianID = dietitian,
                StartsAt = starts,
                EndsAt = starts.AddHours(1),
                Mode = "Online",
                Status = status,
                ConsultationPriceSnapshot = price,
                ConsultationCurrency = currency,
                RequiredDepositAmount = price / 2,
                CreatedAt = Start.UtcDateTime.AddDays(-40),
                ClinicID = clinic,
                ClinicAttribution = attribution,
                RescheduledFromAppointmentID = rescheduledFrom,
            });
        void Pay(Guid appointment, string status, decimal amount = 30m, string currency = "USD",
            string? provider = "Simulated", string purpose = "AppointmentDeposit", Guid? clinic = null) =>
            db.Payments.Add(new Payment
            {
                PaymentID = Guid.NewGuid(),
                UserID = world.Client1,
                AppointmentID = appointment == Guid.Empty ? null : appointment,
                ClinicID = clinic,
                Amount = amount,
                Currency = currency,
                Method = "Card",
                Purpose = purpose,
                Provider = provider,
                Status = status,
                CreatedAt = Start.UtcDateTime.AddDays(-30),
            });

        var (a1, a2, a3, a4, a7, a8, a9, a10, a11, d0, e0) =
            (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
             Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Add(a1, world.Client1, world.AliceId, "Booked", Dec(20), a);
        Pay(a1, "Succeeded");
        Add(a2, world.Client2, world.AliceId, "Booked", Dec(5), a);
        Pay(a2, "Succeeded", provider: "IsolatedTest");
        Add(a3, world.Client1, world.DanaId, "Cancelled", Dec(8), a);
        Pay(a3, "Succeeded", provider: null);
        Add(a4, world.Client3, world.AliceId, "Cancelled", Dec(9), a);
        Pay(a4, "Refunded");
        Add(world.A5, world.Client2, world.AliceId, "Rescheduled", Dec(10), a);
        Add(world.A6, world.Client2, world.AliceId, "Booked", Dec(22), a, rescheduledFrom: world.A5);
        Pay(world.A6, "Succeeded");
        Add(a7, world.Client3, world.AliceId, "PendingDeposit", Dec(23), a);
        Pay(a7, "Failed");
        Pay(a7, "Pending");
        Add(a8, world.Client1, world.AliceId, "Cancelled", Dec(11), a);
        Pay(a8, "RefundPending");
        Pay(a8, "Reversed");
        Add(a9, world.Client1, world.AliceId, "Completed", Dec(1), a);
        Add(a10, world.Client3, world.DanaId, "Booked", Dec(18), a, price: 4_500_000m, currency: "LBP");
        Pay(a10, "Succeeded", amount: 2_250_000m, currency: "LBP");
        Add(a11, world.Client2, world.AliceId, "Booked", Dec(19), a, price: 50m, currency: "EUR");
        Pay(a11, "Succeeded", amount: 25m, currency: "EUR");
        Add(d0, world.Client3, world.AliceId, "Booked", new DateTime(2026, 11, 30, 22, 30, 0, DateTimeKind.Utc), a);
        Add(e0, world.Client1, world.AliceId, "Booked", new DateTime(2026, 12, 31, 21, 30, 0, DateTimeKind.Utc), a);

        // Outside December.
        var n1 = Guid.NewGuid();
        Add(n1, world.Client1, world.AliceId, "Booked", new DateTime(2026, 11, 30, 21, 30, 0, DateTimeKind.Utc), a);
        Pay(n1, "Succeeded");
        Add(Guid.NewGuid(), world.Client1, world.AliceId, "Booked", new DateTime(2026, 12, 31, 22, 30, 0, DateTimeKind.Utc), a);
        Add(Guid.NewGuid(), world.Client1, world.AliceId, "Booked", new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc), a);

        // Never counted for clinic A.
        var unresolved = Guid.NewGuid();
        Add(unresolved, world.Client1, world.AliceId, "Booked", Dec(15), null, attribution: "Unresolved");
        Pay(unresolved, "Succeeded");
        var independent = Guid.NewGuid();
        Add(independent, world.Client2, world.DanaId, "Booked", Dec(16), null, attribution: "Independent");
        Pay(independent, "Succeeded");
        var otherClinic = Guid.NewGuid();
        Add(otherClinic, world.Client2, world.OtherClinicDietitianId, "Booked", Dec(14), world.OtherClinicId);
        Pay(otherClinic, "Succeeded");
        var clinicC = Guid.NewGuid();
        Add(clinicC, world.Client3, world.SecondOwnClinicDietitianId, "Booked", Dec(14), world.SecondOwnClinicId);
        Pay(clinicC, "Succeeded");
        // FR-075 platform fees of clinic A: a clinic-level payment and one wrongly pointing at a counted appointment.
        Pay(Guid.Empty, "Succeeded", amount: 100m, purpose: "ClinicPlatformFee", clinic: a);
        Pay(a1, "Succeeded", amount: 100m, purpose: "ClinicPlatformFee", clinic: a);
        db.ClinicPlatformFees.Add(new ClinicPlatformFee
        {
            FeeID = Guid.NewGuid(),
            ClinicID = a,
            PeriodStart = new DateOnly(2026, 12, 1),
            PeriodEnd = new DateOnly(2026, 12, 31),
            Amount = 100m,
            Currency = "USD",
            Status = "Paid",
        });
        await db.SaveChangesAsync();
        return world;
    }

    /// <summary>Adds <paramref name="count"/> more Booked December appointments of clinic A, each with a Succeeded deposit.</summary>
    public async Task AddBookedAsync(int count)
    {
        await using var db = Context();
        for (var index = 0; index < count; index++)
        {
            var id = Guid.NewGuid();
            var client = Guid.NewGuid();
            db.Users.Add(User(client, "User", $"Bulk Client {index}"));
            db.Appointments.Add(new Appointment
            {
                AppointmentID = id,
                UserID = client,
                DietitianID = index % 2 == 0 ? AliceId : DanaId,
                StartsAt = Dec(2 + index % 20).AddMinutes(index),
                EndsAt = Dec(2 + index % 20).AddMinutes(index + 60),
                Mode = "Online",
                Status = "Booked",
                ConsultationPriceSnapshot = 60m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 30m,
                CreatedAt = Start.UtcDateTime.AddDays(-40),
                ClinicID = ClinicId,
                ClinicAttribution = "Booking",
            });
            db.Payments.Add(new Payment
            {
                PaymentID = Guid.NewGuid(),
                UserID = client,
                AppointmentID = id,
                Amount = 30m,
                Currency = "USD",
                Method = "Card",
                Purpose = "AppointmentDeposit",
                Provider = "Simulated",
                Status = "Succeeded",
                CreatedAt = Start.UtcDateTime.AddDays(-30),
            });
        }

        await db.SaveChangesAsync();
    }

    private static User User(Guid id, string role, string name) =>
        new() { UserID = id, FullName = name, Email = $"{id:N}@fr074.example.com", Role = role, CreatedAt = Start.UtcDateTime.AddDays(-60) };

    private static Dietitian Dietitian(Guid id, Guid? clinic) =>
        new() { DietitianID = id, VerificationStatus = "Verified", ClinicID = clinic, OffersOnline = true, ConsultationPrice = 60m, ConsultationCurrency = "USD" };
}
