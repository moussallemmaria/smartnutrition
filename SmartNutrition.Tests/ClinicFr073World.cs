using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-073 test world on the in-memory FR-069 fixture (no database is contacted).
/// Clinic A (managed by <see cref="AdminId"/>): the fixture's dietitian (online only) and <see cref="SecondDietitianId"/>.
/// <see cref="FormerDietitianId"/> left clinic A and is now independent; <see cref="OtherClinicDietitianId"/> is in clinic B.
/// Appointments carry the clinic recorded at booking (Booking), none (Independent) or none (Unresolved).
/// </summary>
internal sealed class ClinicFr073World
{
    public static readonly DateTime Created = DepositPaymentServiceTests.Start.UtcDateTime.AddDays(-30);
    public static readonly DateTime Now = DepositPaymentServiceTests.Start.UtcDateTime;

    public DepositPaymentServiceTests.Fx Fx { get; private init; } = null!;
    public Guid AdminId { get; } = Guid.NewGuid();
    public Guid OtherAdminId { get; } = Guid.NewGuid();
    public Guid TwoClinicAdminId { get; } = Guid.NewGuid();
    public Guid PlatformAdminId { get; } = Guid.NewGuid();
    public Guid ClinicId { get; } = Guid.NewGuid();
    public Guid OtherClinicId { get; } = Guid.NewGuid();
    public Guid SecondDietitianId { get; } = Guid.NewGuid();
    public Guid FormerDietitianId { get; } = Guid.NewGuid();
    public Guid OtherClinicDietitianId { get; } = Guid.NewGuid();

    // Appointments of interest.
    public Guid UpcomingBookedId { get; } = Guid.NewGuid();
    public Guid UpcomingFormerId { get; } = Guid.NewGuid();
    public Guid PastCompletedId { get; } = Guid.NewGuid();
    public Guid PastCancelledId { get; } = Guid.NewGuid();
    public Guid DeletedClientId { get; } = Guid.NewGuid();
    public Guid UnresolvedId { get; } = Guid.NewGuid();
    public Guid OtherClinicAppointmentId { get; } = Guid.NewGuid();
    public Guid IndependentId { get; } = Guid.NewGuid();

    public ClinicAppointmentService Appointments() => new(Fx, Fx.Clock);

    public ClinicAvailabilityService Availability() => new(Fx, Fx.Clock);

    public static async Task<ClinicFr073World> CreateAsync()
    {
        var world = new ClinicFr073World { Fx = await DepositPaymentServiceTests.Fx.CreateAsync() };
        await using var db = world.Fx.Context();
        db.Users.AddRange(
            User(world.AdminId, "ClinicAdmin", "Clinic Admin"),
            User(world.OtherAdminId, "ClinicAdmin", "Other Admin"),
            User(world.TwoClinicAdminId, "ClinicAdmin", "Two Clinic Admin"),
            User(world.PlatformAdminId, "Admin", "Platform Admin"),
            User(world.SecondDietitianId, "Dietitian", "Second Dietitian"),
            User(world.FormerDietitianId, "Dietitian", "Former Dietitian"),
            User(world.OtherClinicDietitianId, "Dietitian", "Elsewhere Dietitian"));
        db.Clinics.AddRange(
            new Clinic { ClinicID = world.ClinicId, ClinicName = "Clinic A", Address = "Beirut", ManagerUserID = world.AdminId },
            new Clinic { ClinicID = world.OtherClinicId, ClinicName = "Clinic B", Address = "Jounieh", ManagerUserID = world.OtherAdminId },
            new Clinic { ClinicID = Guid.NewGuid(), ClinicName = "Empty Clinic", ManagerUserID = world.TwoClinicAdminId });

        var fixtureDietitian = await db.Dietitians.SingleAsync(item => item.DietitianID == world.Fx.DietitianId);
        fixtureDietitian.ClinicID = world.ClinicId;
        db.Dietitians.AddRange(
            new Dietitian { DietitianID = world.SecondDietitianId, VerificationStatus = "Verified", ClinicID = world.ClinicId, OffersOnline = true, OffersInPerson = true },
            new Dietitian { DietitianID = world.FormerDietitianId, VerificationStatus = "Verified", ClinicID = null, OffersOnline = true },
            new Dietitian { DietitianID = world.OtherClinicDietitianId, VerificationStatus = "Verified", ClinicID = world.OtherClinicId, OffersOnline = true });

        db.Appointments.AddRange(
            Appointment(world.UpcomingBookedId, world.Fx.UserId, world.Fx.DietitianId, "Booked", Now.AddDays(1), world.ClinicId),
            Appointment(world.UpcomingFormerId, world.Fx.OtherUserId, world.FormerDietitianId, "Booked", Now.AddDays(3), world.ClinicId),
            Appointment(world.PastCompletedId, world.Fx.UserId, world.SecondDietitianId, "Completed", Now.AddDays(-2), world.ClinicId),
            Appointment(world.PastCancelledId, world.Fx.UserId, world.Fx.DietitianId, "Cancelled", Now.AddDays(-1), world.ClinicId),
            Appointment(world.DeletedClientId, null, world.Fx.DietitianId, "Completed", Now.AddDays(-5), world.ClinicId),
            // Booked before ownership was recorded: no clinic, although the dietitian is in clinic A now.
            Appointment(world.UnresolvedId, world.Fx.UserId, world.Fx.DietitianId, "Booked", Now.AddDays(5), null),
            Appointment(world.OtherClinicAppointmentId, world.Fx.OtherUserId, world.OtherClinicDietitianId, "Booked", Now.AddDays(2), world.OtherClinicId),
            Appointment(world.IndependentId, world.Fx.OtherUserId, world.FormerDietitianId, "Booked", Now.AddDays(6), null, independent: true));
        await db.SaveChangesAsync();
        return world;
    }

    public static Appointment Appointment(
        Guid id,
        Guid? userId,
        Guid dietitianId,
        string status,
        DateTime starts,
        Guid? clinicId,
        bool independent = false) => new()
    {
        AppointmentID = id,
        UserID = userId,
        DietitianID = dietitianId,
        StartsAt = starts,
        EndsAt = starts.AddHours(1),
        Mode = "Online",
        Status = status,
        ConsultationPriceSnapshot = 55m,
        ConsultationCurrency = "USD",
        RequiredDepositAmount = 27.50m,
        CreatedAt = Created,
        ClinicID = clinicId,
        ClinicAttribution = clinicId is not null ? "Booking" : independent ? "Independent" : "Unresolved",
    };

    public async Task<Guid> AddWindowAsync(Guid dietitianId, DateTime starts, DateTime ends, string mode = "Online", string status = "Open")
    {
        await using var db = Fx.Context();
        var id = Guid.NewGuid();
        db.DietitianAvailability.Add(new DietitianAvailability
        {
            AvailabilityID = id,
            DietitianID = dietitianId,
            StartsAt = starts,
            EndsAt = ends,
            Mode = mode,
            Status = status,
        });
        await db.SaveChangesAsync();
        return id;
    }

    public async Task<DietitianAvailability> WindowAsync(Guid availabilityId)
    {
        await using var db = Fx.Context();
        return await db.DietitianAvailability.AsNoTracking().SingleAsync(item => item.AvailabilityID == availabilityId);
    }

    private static User User(Guid id, string role, string name) =>
        new() { UserID = id, FullName = name, Email = $"{id:N}@fr073.test", Role = role, CreatedAt = Created };
}
