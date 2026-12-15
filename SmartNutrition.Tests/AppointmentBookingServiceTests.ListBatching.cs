using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// Appointment-list batching (found during FR-073 phone testing: 25 appointments took about 106 sequential
/// round trips and the app timed out). Each list must return exactly what the per-appointment mapping returns
/// (compared with the single-appointment endpoints, which still use it), and the number of queries must not
/// grow with the number of appointments.
/// </summary>
public sealed partial class AppointmentBookingServiceTests
{
    [Fact]
    public async Task List_batching_user_list_matches_the_per_appointment_responses()
    {
        var fx = await Fixture.CreateAsync();
        var world = await SeedListWorldAsync(fx);
        var service = fx.CreateService();

        var list = await service.ListMineAsync(fx.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, list.Outcome);
        var items = list.Value!.Items;
        Assert.Equal(world.UserAppointmentIds.Count, items.Count);

        // Same order as before: newest start first.
        Assert.Equal(items.OrderByDescending(item => item.StartsAt).Select(item => item.AppointmentId), items.Select(item => item.AppointmentId));

        foreach (var item in items)
        {
            var single = await service.GetMineAsync(fx.UserId, item.AppointmentId, CancellationToken.None);
            Assert.Equal(MealPlanOutcome.Success, single.Outcome);
            Assert.Equal(Json(single.Value!), Json(item));
        }

        // The specific rules, so equality is not only "both empty".
        var byId = items.ToDictionary(item => item.AppointmentId);
        Assert.Equal(world.SettledPaymentId, byId[world.InPersonBookedId].PaymentId);          // settled wins over a newer failure
        Assert.Equal("Succeeded", byId[world.InPersonBookedId].PaymentStatus);
        Assert.Equal(world.NewestFailedPaymentId, byId[world.PendingOtherDietitianId].PaymentId); // otherwise the newest
        Assert.Null(byId[world.NoPaymentId].PaymentId);
        Assert.Equal("FR063 Demo Dietitian", byId[world.InPersonBookedId].DietitianDisplayName);
        Assert.Equal("List Other Dietitian", byId[world.PendingOtherDietitianId].DietitianDisplayName);
        Assert.Equal(ClinicAddress, byId[world.InPersonBookedId].ClinicAddress);                 // in person: address
        Assert.Null(byId[world.OnlineBookedId].ClinicAddress);                                   // online: never
        Assert.Null(byId[world.PendingOtherDietitianId].ClinicAddress);                          // no clinic
        Assert.Equal(world.ReplacementId, byId[world.RescheduledId].RescheduledToAppointmentId);
        Assert.Equal(world.RescheduledId, byId[world.ReplacementId].RescheduledFromAppointmentId);
        Assert.Equal("RefundRecorded", byId[world.CancelledRefundedId].DepositOutcome);
        Assert.Equal("Retained", byId[world.CancelledRetainedId].DepositOutcome);
        Assert.Equal("TransferredToReplacement", byId[world.RescheduledId].DepositOutcome);
        Assert.Equal("TransferredFromOriginal", byId[world.ReplacementId].DepositOutcome);
        Assert.DoesNotContain(items, item => item.AppointmentId == world.OtherUsersAppointmentId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_batching_dietitian_list_matches_the_per_appointment_responses(bool trustedConfigured)
    {
        var fx = await Fixture.CreateAsync();
        var world = await SeedListWorldAsync(fx);
        fx.TrustedConfigured = trustedConfigured;
        var service = fx.CreateService();

        var list = await service.ListForDietitianAsync(fx.DietitianId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, list.Outcome);
        var items = list.Value!.Items;
        Assert.Equal(world.MainDietitianAppointmentIds.Count, items.Count);
        Assert.Equal(items.OrderByDescending(item => item.StartsAt).Select(item => item.AppointmentId), items.Select(item => item.AppointmentId));

        foreach (var item in items)
        {
            var single = await service.GetForDietitianAsync(fx.DietitianId, item.AppointmentId, CancellationToken.None);
            Assert.Equal(MealPlanOutcome.Success, single.Outcome);
            Assert.Equal(Json(single.Value!), Json(item));
        }

        var byId = items.ToDictionary(item => item.AppointmentId);
        // Dietitians never receive payment records, only the derived outcome.
        Assert.All(items, item => Assert.Null(item.PaymentId));
        Assert.All(items, item => Assert.Null(item.PaymentStatus));
        Assert.Equal("RefundRecorded", byId[world.CancelledRefundedId].DepositOutcome);
        Assert.Equal("Retained", byId[world.CancelledRetainedId].DepositOutcome);
        Assert.Equal("TransferredToReplacement", byId[world.RescheduledId].DepositOutcome);
        Assert.Equal("TransferredFromOriginal", byId[world.ReplacementId].DepositOutcome);
        Assert.Equal("FR063 Demo Regular", byId[world.InPersonBookedId].ClientDisplayName);
        Assert.Equal("List Second Client", byId[world.OtherUsersAppointmentId].ClientDisplayName);
        Assert.Null(byId[world.DeletedClientId].ClientDisplayName);   // client account removed: no name, as before
        Assert.Equal(ClinicAddress, byId[world.InPersonBookedId].ClinicAddress);
        Assert.DoesNotContain(items, item => item.AppointmentId == world.PendingOtherDietitianId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task List_batching_query_count_does_not_grow_with_the_number_of_appointments(bool forDietitian)
    {
        var small = await QueriesForListAsync(appointments: 3, forDietitian);
        var large = await QueriesForListAsync(appointments: 30, forDietitian);

        // The batched list: the same small number of queries for 3 and for 30 appointments.
        Assert.Equal(small.List, large.List);
        Assert.InRange(large.List, 1, 10);

        // The counter does count: the per-appointment mapping on the same data grows with every row.
        Assert.True(large.PerAppointment > small.PerAppointment * 5, $"{small.PerAppointment} -> {large.PerAppointment}");
        Assert.True(large.PerAppointment > large.List * 10, $"list {large.List}, per appointment {large.PerAppointment}");
    }

    private const string ClinicAddress = "12 Batching Street, Demo City";

    private sealed record ListWorld(
        List<Guid> UserAppointmentIds,
        List<Guid> MainDietitianAppointmentIds,
        Guid InPersonBookedId,
        Guid OnlineBookedId,
        Guid PendingOtherDietitianId,
        Guid NoPaymentId,
        Guid CancelledRefundedId,
        Guid CancelledRetainedId,
        Guid RescheduledId,
        Guid ReplacementId,
        Guid OtherUsersAppointmentId,
        Guid DeletedClientId,
        Guid SettledPaymentId,
        Guid NewestFailedPaymentId);

    private static async Task<ListWorld> SeedListWorldAsync(Fixture fx)
    {
        await fx.AttachClinicAsync(ClinicAddress);
        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "List Other Dietitian");
        var secondClient = Guid.NewGuid();
        await fx.SeedRegularUserAsync(secondClient, "List Second Client");

        await using var db = fx.CreateContext();
        var day = Now.UtcDateTime.AddDays(3);
        var userIds = new List<Guid>();
        var dietitianIds = new List<Guid>();

        Guid Add(Guid? userId, Guid dietitianId, int hour, string status, string mode = "Online", Guid? from = null)
        {
            var id = Guid.NewGuid();
            db.Appointments.Add(new Appointment
            {
                AppointmentID = id,
                UserID = userId,
                DietitianID = dietitianId,
                StartsAt = day.AddHours(hour),
                EndsAt = day.AddHours(hour + 1),
                Mode = mode,
                Status = status,
                ConsultationPriceSnapshot = 55m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 27.5m,
                RescheduledFromAppointmentID = from,
                CreatedAt = Now.UtcDateTime.AddMinutes(-5),
            });
            if (userId == fx.UserId)
            {
                userIds.Add(id);
            }

            if (dietitianId == fx.DietitianId)
            {
                dietitianIds.Add(id);
            }

            return id;
        }

        Guid Pay(Guid appointmentId, string status, int minutesAgo, Guid? userId = null, string purpose = "AppointmentDeposit")
        {
            var id = Guid.NewGuid();
            db.Payments.Add(new Payment
            {
                PaymentID = id,
                UserID = userId ?? fx.UserId,
                AppointmentID = appointmentId,
                Amount = 27.5m,
                Currency = "USD",
                Method = "Card",
                Purpose = purpose,
                Provider = "IsolatedTest",
                Status = status,
                CreatedAt = Now.UtcDateTime.AddMinutes(-minutesAgo),
            });
            return id;
        }

        var inPerson = Add(fx.UserId, fx.DietitianId, 1, "Booked", "InPerson");
        Pay(inPerson, "Failed", minutesAgo: 30);
        var settled = Pay(inPerson, "Succeeded", minutesAgo: 20);
        Pay(inPerson, "Failed", minutesAgo: 10);   // newer, but the settled deposit is shown

        var online = Add(fx.UserId, fx.DietitianId, 2, "Booked");
        Pay(online, "Succeeded", minutesAgo: 15);

        var pending = Add(fx.UserId, otherDietitian, 3, "PendingDeposit", "InPerson");
        Pay(pending, "Failed", minutesAgo: 9);
        var newestFailed = Pay(pending, "Failed", minutesAgo: 4);

        var noPayment = Add(fx.UserId, fx.DietitianId, 4, "Cancelled");

        var refunded = Add(fx.UserId, fx.DietitianId, 5, "Cancelled", "InPerson");
        Pay(refunded, "Refunded", minutesAgo: 12);

        var retained = Add(fx.UserId, fx.DietitianId, 6, "Cancelled");
        Pay(retained, "Succeeded", minutesAgo: 11);

        var rescheduled = Add(fx.UserId, fx.DietitianId, 7, "Rescheduled");
        var replacement = Add(fx.UserId, fx.DietitianId, 8, "Booked", from: rescheduled);
        Pay(replacement, "Succeeded", minutesAgo: 8);   // the transferred deposit
        Pay(replacement, "Succeeded", minutesAgo: 2, purpose: "Subscription"); // not a deposit: ignored

        var otherUsers = Add(secondClient, fx.DietitianId, 9, "Booked");
        Pay(otherUsers, "Succeeded", minutesAgo: 7, userId: secondClient);

        var deletedClient = Add(null, fx.DietitianId, 10, "Cancelled");

        await db.SaveChangesAsync();
        return new ListWorld(
            userIds, dietitianIds, inPerson, online, pending, noPayment, refunded, retained, rescheduled,
            replacement, otherUsers, deletedClient, settled, newestFailed);
    }

    private static async Task<(int List, int PerAppointment)> QueriesForListAsync(int appointments, bool forDietitian)
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync(ClinicAddress);
        await using (var db = fx.CreateContext())
        {
            var start = Now.UtcDateTime.AddDays(2);
            Guid? previous = null;
            for (var index = 0; index < appointments; index++)
            {
                var id = Guid.NewGuid();
                // A mix of every kind that needs a lookup: deposits, cancellations, reschedules, in person.
                var status = (index % 3) switch { 0 => "Booked", 1 => "Cancelled", _ => "Rescheduled" };
                db.Appointments.Add(new Appointment
                {
                    AppointmentID = id,
                    UserID = fx.UserId,
                    DietitianID = fx.DietitianId,
                    StartsAt = start.AddHours(index),
                    EndsAt = start.AddHours(index + 1),
                    Mode = index % 2 == 0 ? "InPerson" : "Online",
                    Status = status,
                    ConsultationPriceSnapshot = 55m,
                    ConsultationCurrency = "USD",
                    RequiredDepositAmount = 27.5m,
                    RescheduledFromAppointmentID = status == "Booked" ? previous : null,
                    CreatedAt = Now.UtcDateTime.AddMinutes(-5),
                });
                db.Payments.Add(new Payment
                {
                    PaymentID = Guid.NewGuid(),
                    UserID = fx.UserId,
                    AppointmentID = id,
                    Amount = 27.5m,
                    Currency = "USD",
                    Method = "Card",
                    Purpose = "AppointmentDeposit",
                    Provider = "IsolatedTest",
                    Status = status == "Cancelled" ? "Refunded" : "Succeeded",
                    CreatedAt = Now.UtcDateTime.AddMinutes(-3),
                });
                previous = status == "Rescheduled" ? id : null;
            }

            await db.SaveChangesAsync();
        }

        fx.Queries = new QueryCounter();
        var service = fx.CreateService();
        var result = forDietitian
            ? await service.ListForDietitianAsync(fx.DietitianId, CancellationToken.None)
            : await service.ListMineAsync(fx.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(appointments, result.Value!.Items.Count);
        var listQueries = fx.Queries.Count;

        // The same rows mapped one at a time (the single-appointment endpoints), minus each call's own
        // gate and row read, which the list pays only once.
        fx.Queries = new QueryCounter();
        foreach (var item in result.Value.Items)
        {
            var single = forDietitian
                ? await service.GetForDietitianAsync(fx.DietitianId, item.AppointmentId, CancellationToken.None)
                : await service.GetMineAsync(fx.UserId, item.AppointmentId, CancellationToken.None);
            Assert.Equal(MealPlanOutcome.Success, single.Outcome);
        }

        return (listQueries, fx.Queries.Count);
    }

    private static string Json(AppointmentBookingResponse response) => JsonSerializer.Serialize(response);

    /// <summary>Counts query executions. Used with <see cref="NoQueryCache"/> so a repeated query is counted each time.</summary>
    internal sealed class QueryCounter : IQueryExpressionInterceptor
    {
        /// <summary>A cache that never keeps an entry (EF sizes each compiled query at 10).</summary>
        public static readonly IMemoryCache NoQueryCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 1 });

        private int _count;

        public int Count => Volatile.Read(ref _count);

        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
        {
            Interlocked.Increment(ref _count);
            return queryExpression;
        }
    }
}
