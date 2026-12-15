using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Models.Payments;
using SmartNutrition.Payments;
using Xunit;
using Fx = SmartNutrition.Tests.DepositPaymentServiceTests.Fx;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-070 payment history, details, receipts, role-based access and confirmation emails, on the in-memory
/// payment fixture. No database, email server or provider outside the process is contacted.
/// </summary>
public sealed class PaymentHistoryTests
{
    private static readonly DateTime Created = DepositPaymentServiceTests.Start.UtcDateTime.AddMinutes(-5);

    /// <summary>The FR-069 fixture plus a clinic, its administrator, a second clinic and another client's appointment.</summary>
    private sealed class World
    {
        public required Fx Fx { get; init; }
        public Guid ClinicAdminId { get; } = Guid.NewGuid();
        public Guid OtherClinicAdminId { get; } = Guid.NewGuid();
        public Guid ClinicId { get; } = Guid.NewGuid();
        public Guid OtherClinicId { get; } = Guid.NewGuid();
        public Guid OtherDietitianId { get; } = Guid.NewGuid();
        public Guid OtherAppointmentId { get; } = Guid.NewGuid();
        public Guid AdminId { get; } = Guid.NewGuid();

        public PaymentHistoryService History() => new(Fx);

        public static async Task<World> CreateAsync()
        {
            var world = new World { Fx = await Fx.CreateAsync() };
            await using var db = world.Fx.Context();
            db.Users.AddRange(
                new User { UserID = world.ClinicAdminId, FullName = "Clinic Admin", Email = "a@clinic.test", Role = "ClinicAdmin", CreatedAt = Created },
                new User { UserID = world.OtherClinicAdminId, FullName = "Other Admin", Email = "b@clinic.test", Role = "ClinicAdmin", CreatedAt = Created },
                new User { UserID = world.OtherDietitianId, FullName = "Other Dietitian", Email = "o@dietitian.test", Role = "Dietitian", CreatedAt = Created },
                new User { UserID = world.AdminId, FullName = "Platform Admin", Email = "p@admin.test", Role = "Admin", CreatedAt = Created });
            db.Clinics.AddRange(
                new Clinic { ClinicID = world.ClinicId, ClinicName = "Clinic A", ManagerUserID = world.ClinicAdminId },
                new Clinic { ClinicID = world.OtherClinicId, ClinicName = "Clinic B", ManagerUserID = world.OtherClinicAdminId });
            var dietitian = await db.Dietitians.SingleAsync(item => item.DietitianID == world.Fx.DietitianId);
            dietitian.ClinicID = world.ClinicId;
            // FR-073: deposits belong to the clinic recorded on their appointment at booking.
            var appointment = await db.Appointments.SingleAsync(item => item.AppointmentID == world.Fx.AppointmentId);
            appointment.ClinicID = world.ClinicId;
            appointment.ClinicAttribution = "Booking";
            db.Dietitians.Add(new Dietitian
            {
                DietitianID = world.OtherDietitianId,
                VerificationStatus = "Verified",
                ConsultationPrice = 80m,
                ConsultationCurrency = "USD",
                ClinicID = world.OtherClinicId,
                OffersOnline = true,
            });
            var starts = DepositPaymentServiceTests.Start.UtcDateTime.AddDays(3);
            db.Appointments.Add(new Appointment
            {
                AppointmentID = world.OtherAppointmentId,
                UserID = world.Fx.OtherUserId,
                DietitianID = world.OtherDietitianId,
                StartsAt = starts,
                EndsAt = starts.AddHours(1),
                Mode = "Online",
                Status = "Booked",
                ConsultationPriceSnapshot = 80m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 40m,
                CreatedAt = Created,
                ClinicID = world.OtherClinicId,
                ClinicAttribution = "Booking",
            });
            await db.SaveChangesAsync();
            return world;
        }

        /// <summary>Adds a payment row as FR-069 would have stored it.</summary>
        public async Task<Payment> AddAsync(
            string status,
            string? reason = null,
            int minutes = 0,
            bool other = false,
            DateTime? verifiedAt = null,
            string provider = "Simulated",
            string method = "Card")
        {
            var row = new Payment
            {
                PaymentID = Guid.NewGuid(),
                UserID = other ? Fx.OtherUserId : Fx.UserId,
                AppointmentID = other ? OtherAppointmentId : Fx.AppointmentId,
                Amount = other ? 40m : 27.50m,
                Currency = "USD",
                Method = method,
                Purpose = "AppointmentDeposit",
                Provider = provider,
                ProviderReference = "sim-" + Guid.NewGuid().ToString("N")[..10],
                Status = status,
                StatusReason = reason,
                CreatedAt = Created.AddMinutes(minutes),
                VerifiedAt = verifiedAt ?? (status is "Succeeded" or "RefundPending" or "Reversed" or "Refunded" ? Created.AddMinutes(minutes + 1) : null),
            };
            await using var db = Fx.Context();
            db.Payments.Add(row);
            await db.SaveChangesAsync();
            return row;
        }
    }

    // ---- history -----------------------------------------------------------------------------------

    [Fact]
    public async Task A_user_sees_every_own_payment_newest_first_and_a_later_failure_hides_nothing()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded", minutes: 1);
        var declined = await world.AddAsync("Failed", "Declined", minutes: 0);
        var expired = await world.AddAsync("Failed", "Expired", minutes: 5);
        await world.AddAsync("Succeeded", minutes: 2, other: true);

        var page = (await world.History().ListAsync(world.Fx.UserId, null, null, default)).Value!;

        Assert.Equal("User", page.ViewerRole);
        Assert.Equal(new[] { expired.PaymentID, paid.PaymentID, declined.PaymentID }, page.Items.Select(item => item.PaymentId));
        var item = page.Items.Single(entry => entry.PaymentId == paid.PaymentID);
        Assert.Equal((27.50m, "USD", "Card", "Succeeded", "Paid", "success", true, true),
            (item.Amount, item.Currency, item.Method, item.Status, item.StatusLabel, item.StatusTone, item.ReceiptAvailable, item.IsTest));
        Assert.Equal(paid.ProviderReference, item.Reference);
        Assert.Equal(world.Fx.AppointmentId, item.Appointment!.AppointmentId);
        Assert.Equal("Dietitian", item.Appointment.DietitianName);
        Assert.Null(item.Appointment.ClientName);
        Assert.Equal("Appointment deposit (50%)", item.PurposeLabel);
    }

    [Theory]
    [InlineData("Pending", null, "Pending", "pending", false)]
    [InlineData("Succeeded", null, "Paid", "success", true)]
    [InlineData("Failed", "Declined", "Declined", "failed", false)]
    [InlineData("Failed", "Expired", "Expired", "failed", false)]
    [InlineData("Failed", "Abandoned", "Cancelled", "failed", false)]
    [InlineData("Failed", "Superseded", "Replaced by another method", "failed", false)]
    [InlineData("Failed", "AppointmentCancelled", "Cancelled with the appointment", "failed", false)]
    [InlineData("Failed", "ProviderRecordLost", "Failed", "failed", false)]
    [InlineData("RefundPending", "LateAfterHold", "Refund pending", "refund", false)]
    [InlineData("Reversed", "Duplicate", "Reversed", "refund", false)]
    [InlineData("Refunded", null, "Refunded", "refund", false)]
    public async Task Every_status_is_labelled_and_only_a_completed_payment_has_a_receipt(
        string status, string? reason, string label, string tone, bool receipt)
    {
        var world = await World.CreateAsync();
        var row = await world.AddAsync(status, reason);

        var detail = (await world.History().GetAsync(world.Fx.UserId, row.PaymentID, default)).Value!;
        Assert.Equal((status, reason, label, tone, receipt),
            (detail.Payment.Status, detail.Payment.StatusReason, detail.Payment.StatusLabel, detail.Payment.StatusTone, detail.Payment.ReceiptAvailable));
        Assert.False(string.IsNullOrWhiteSpace(detail.Explanation));

        var receiptResult = await world.History().GetReceiptAsync(world.Fx.UserId, row.PaymentID, default);
        Assert.Equal(receipt ? PaymentHistoryOutcome.Ok : PaymentHistoryOutcome.NoReceipt, receiptResult.Outcome);
    }

    [Fact]
    public async Task Pages_are_limited_and_report_whether_more_exist()
    {
        var world = await World.CreateAsync();
        for (var index = 0; index < 5; index++)
        {
            await world.AddAsync("Failed", "Declined", minutes: index);
        }

        var history = world.History();
        var first = (await history.ListAsync(world.Fx.UserId, 0, 2, default)).Value!;
        var last = (await history.ListAsync(world.Fx.UserId, 4, 2, default)).Value!;
        var clamped = (await history.ListAsync(world.Fx.UserId, -3, 500, default)).Value!;

        Assert.Equal((2, true), (first.Items.Count, first.HasMore));
        Assert.Equal((1, false), (last.Items.Count, last.HasMore));
        Assert.Equal((0, PaymentHistoryService.MaxPageSize, 5), (clamped.Offset, clamped.Limit, clamped.Items.Count));
    }

    [Fact]
    public async Task A_user_with_no_payments_gets_an_empty_list()
    {
        var world = await World.CreateAsync();
        var page = (await world.History().ListAsync(world.Fx.UserId, null, null, default)).Value!;
        Assert.Empty(page.Items);
        Assert.False(page.HasMore);
    }

    // ---- receipts ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_receipt_carries_only_stored_payment_and_appointment_facts()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded", method: "Whish");

        var receipt = (await world.History().GetReceiptAsync(world.Fx.UserId, paid.PaymentID, default)).Value!;

        Assert.Equal("SN-" + paid.PaymentID.ToString("N")[..12].ToUpperInvariant(), receipt.ReceiptNumber);
        Assert.Equal((27.50m, "USD", "Whish", "Succeeded", "Payer"), (receipt.Amount, receipt.Currency, receipt.Method, receipt.Status, receipt.PaidBy));
        Assert.Equal(paid.VerifiedAt, receipt.PaidAt);
        Assert.Equal(paid.ProviderReference, receipt.Reference);
        Assert.True(receipt.IsTest);
        Assert.Equal("Test payment – no money moved.", receipt.TestNotice);
        Assert.Equal((55m, "USD", 27.50m), (receipt.Appointment!.ConsultationPrice, receipt.Appointment.ConsultationCurrency, receipt.Appointment.RequiredDepositAmount));
        Assert.Equal(27.50m, receipt.RemainingAmount);
    }

    [Fact]
    public async Task An_fr063_test_settlement_has_a_receipt_marked_as_a_test()
    {
        var world = await World.CreateAsync();
        var settled = await world.AddAsync("Succeeded", provider: "IsolatedTest", verifiedAt: null);
        await using (var db = world.Fx.Context())
        {
            var row = await db.Payments.SingleAsync(item => item.PaymentID == settled.PaymentID);
            row.VerifiedAt = null;
            await db.SaveChangesAsync();
        }

        var receipt = (await world.History().GetReceiptAsync(world.Fx.UserId, settled.PaymentID, default)).Value!;
        Assert.True(receipt.IsTest);
        Assert.Equal(settled.CreatedAt, receipt.PaidAt);
    }

    [Fact]
    public async Task No_response_or_receipt_contains_card_wallet_or_contact_details()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded");
        var history = world.History();
        var bodies = new List<string>
        {
            JsonSerializer.Serialize((await history.ListAsync(world.Fx.UserId, null, null, default)).Value),
            JsonSerializer.Serialize((await history.GetAsync(world.Fx.UserId, paid.PaymentID, default)).Value),
            JsonSerializer.Serialize((await history.GetReceiptAsync(world.Fx.UserId, paid.PaymentID, default)).Value),
            JsonSerializer.Serialize((await history.ListAsync(world.Fx.DietitianId, null, null, default)).Value),
            JsonSerializer.Serialize((await history.GetReceiptAsync(world.ClinicAdminId, paid.PaymentID, default)).Value),
        };

        foreach (var body in bodies)
        {
            Assert.DoesNotMatch("(?i)cvv|cvc|card.?number|expiry|pin\"|password|login|\"email\"|token", body);
            Assert.DoesNotContain("@user.test", body);
            Assert.DoesNotContain("@dietitian.test", body);
        }
    }

    // ---- roles and access --------------------------------------------------------------------------

    [Fact]
    public async Task A_dietitian_sees_deposits_for_their_own_appointments_only_without_the_provider_reference()
    {
        var world = await World.CreateAsync();
        var mine = await world.AddAsync("Succeeded");
        var failed = await world.AddAsync("Failed", "Declined", minutes: -1);
        var theirs = await world.AddAsync("Succeeded", other: true);
        var history = world.History();

        var page = (await history.ListAsync(world.Fx.DietitianId, null, null, default)).Value!;
        Assert.Equal("Dietitian", page.ViewerRole);
        Assert.Equal(new[] { mine.PaymentID, failed.PaymentID }, page.Items.Select(item => item.PaymentId));
        Assert.All(page.Items, item => Assert.Null(item.Reference));
        Assert.Equal("Payer", page.Items[0].Appointment!.ClientName);

        var receipt = (await history.GetReceiptAsync(world.Fx.DietitianId, mine.PaymentID, default)).Value!;
        Assert.Null(receipt.Reference);
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetAsync(world.Fx.DietitianId, theirs.PaymentID, default)).Outcome);
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetReceiptAsync(world.Fx.DietitianId, theirs.PaymentID, default)).Outcome);
        Assert.Equal(new[] { theirs.PaymentID },
            (await history.ListAsync(world.OtherDietitianId, null, null, default)).Value!.Items.Select(item => item.PaymentId));
    }

    [Fact]
    public async Task A_clinic_administrator_sees_their_clinics_deposits_only()
    {
        var world = await World.CreateAsync();
        var clinicA = await world.AddAsync("Succeeded");
        var clinicB = await world.AddAsync("Succeeded", other: true);
        var history = world.History();

        var page = (await history.ListAsync(world.ClinicAdminId, null, null, default)).Value!;
        Assert.Equal("ClinicAdmin", page.ViewerRole);
        Assert.Equal(new[] { clinicA.PaymentID }, page.Items.Select(item => item.PaymentId));
        Assert.All(page.Items, item => Assert.Null(item.Reference));
        Assert.Equal(PaymentHistoryOutcome.Ok, (await history.GetReceiptAsync(world.ClinicAdminId, clinicA.PaymentID, default)).Outcome);

        // Cross-clinic: the other clinic's payment is "not found", in the list, the detail and the receipt.
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetAsync(world.ClinicAdminId, clinicB.PaymentID, default)).Outcome);
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetReceiptAsync(world.ClinicAdminId, clinicB.PaymentID, default)).Outcome);
        Assert.Equal(new[] { clinicB.PaymentID },
            (await history.ListAsync(world.OtherClinicAdminId, null, null, default)).Value!.Items.Select(item => item.PaymentId));
    }

    [Fact]
    public async Task A_clinic_administrator_without_a_clinic_sees_nothing()
    {
        var world = await World.CreateAsync();
        await world.AddAsync("Succeeded");
        var lonelyAdmin = Guid.NewGuid();
        await using (var db = world.Fx.Context())
        {
            db.Users.Add(new User { UserID = lonelyAdmin, FullName = "No Clinic", Email = "n@clinic.test", Role = "ClinicAdmin", CreatedAt = Created });
            await db.SaveChangesAsync();
        }

        Assert.Empty((await world.History().ListAsync(lonelyAdmin, null, null, default)).Value!.Items);
    }

    [Fact]
    public async Task Another_user_cannot_read_a_payment_or_receipt_by_its_id()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded");
        var history = world.History();

        Assert.Empty((await history.ListAsync(world.Fx.OtherUserId, null, null, default)).Value!.Items);
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetAsync(world.Fx.OtherUserId, paid.PaymentID, default)).Outcome);
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetReceiptAsync(world.Fx.OtherUserId, paid.PaymentID, default)).Outcome);
        // A payment that does not exist answers the same way.
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetAsync(world.Fx.UserId, Guid.NewGuid(), default)).Outcome);
    }

    [Fact]
    public async Task Other_roles_and_unknown_accounts_are_refused_and_an_outage_is_reported()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded");
        var history = world.History();

        Assert.Equal(PaymentHistoryOutcome.Forbidden, (await history.ListAsync(world.AdminId, null, null, default)).Outcome);
        Assert.Equal(PaymentHistoryOutcome.Forbidden, (await history.GetReceiptAsync(world.AdminId, paid.PaymentID, default)).Outcome);
        Assert.Equal(PaymentHistoryOutcome.Forbidden, (await history.ListAsync(Guid.NewGuid(), null, null, default)).Outcome);

        world.Fx.TrustedConfigured = false;
        Assert.Equal(PaymentHistoryOutcome.Unavailable, (await history.ListAsync(world.Fx.UserId, null, null, default)).Outcome);
    }

    [Fact]
    public async Task A_payment_completed_through_the_simulator_appears_with_its_receipt_and_the_earlier_failure_stays()
    {
        var world = await World.CreateAsync();
        var fx = world.Fx;
        var service = fx.Service();
        var first = (await service.StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Simulator.Submit((await fx.PaymentAsync(first.PaymentId)).ProviderReference!, Fx.Token(first.CheckoutPath!), SimulatedCheckoutAction.Decline);
        await service.VerifyAttemptAsync(fx.UserId, fx.AppointmentId, first.PaymentId, default);
        fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(1));
        var second = (await service.StartAttemptAsync(fx.UserId, fx.AppointmentId, "OMT", default)).Value!;
        fx.Simulator.Submit((await fx.PaymentAsync(second.PaymentId)).ProviderReference!, Fx.Token(second.CheckoutPath!), SimulatedCheckoutAction.Pay);
        await service.VerifyAttemptAsync(fx.UserId, fx.AppointmentId, second.PaymentId, default);

        var page = (await world.History().ListAsync(fx.UserId, null, null, default)).Value!;
        Assert.Equal(new[] { ("OMT", "Paid"), ("Card", "Declined") }, page.Items.Select(item => (item.Method, item.StatusLabel)));
        Assert.Equal("Booked", page.Items[0].Appointment!.Status);
        var receipt = (await world.History().GetReceiptAsync(fx.UserId, second.PaymentId, default)).Value!;
        Assert.Equal((27.50m, "USD", "OMT"), (receipt.Amount, receipt.Currency, receipt.Method));
    }

    // ---- HTTP --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_endpoints_enforce_sign_in_roles_ownership_and_receipt_rules()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded");
        var failed = await world.AddAsync("Failed", "Declined", minutes: -1);
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);
        var client = host.GetTestClient();
        async Task<HttpStatusCode> Get(string path, Guid? user) =>
            (await client.SendAsync(PaymentEndpointHost.Request(HttpMethod.Get, path, user))).StatusCode;

        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/account/payments", null));
        Assert.Equal(HttpStatusCode.OK, await Get("/api/account/payments", world.Fx.UserId));
        Assert.Equal(HttpStatusCode.OK, await Get($"/api/account/payments/{paid.PaymentID}", world.Fx.UserId));
        Assert.Equal(HttpStatusCode.OK, await Get($"/api/account/payments/{paid.PaymentID}/receipt", world.Fx.UserId));
        Assert.Equal(HttpStatusCode.Conflict, await Get($"/api/account/payments/{failed.PaymentID}/receipt", world.Fx.UserId));
        Assert.Equal(HttpStatusCode.NotFound, await Get($"/api/account/payments/{paid.PaymentID}", world.Fx.OtherUserId));
        Assert.Equal(HttpStatusCode.NotFound, await Get($"/api/account/payments/{paid.PaymentID}/receipt", world.OtherDietitianId));
        Assert.Equal(HttpStatusCode.NotFound, await Get($"/api/account/payments/{paid.PaymentID}/receipt", world.OtherClinicAdminId));
        Assert.Equal(HttpStatusCode.OK, await Get($"/api/account/payments/{paid.PaymentID}/receipt", world.Fx.DietitianId));
        Assert.Equal(HttpStatusCode.OK, await Get($"/api/account/payments/{paid.PaymentID}/receipt", world.ClinicAdminId));
        Assert.Equal(HttpStatusCode.Forbidden, await Get("/api/account/payments", world.AdminId));
        // The FR-069 methods route still answers.
        Assert.Equal(HttpStatusCode.OK, await Get("/api/account/payments/methods", world.Fx.UserId));

        var response = await client.SendAsync(PaymentEndpointHost.Request(HttpMethod.Get, "/api/account/payments", world.Fx.UserId));
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(2, json.RootElement.GetProperty("items").GetArrayLength());
    }

    // ---- confirmation emails -----------------------------------------------------------------------

    private sealed class FakeMailer : IPaymentConfirmationMailer
    {
        public bool IsConfigured { get; set; } = true;
        public Queue<object> Answers { get; } = new();
        public List<PaymentConfirmationMessage> Sent { get; } = [];
        public int Calls { get; private set; }

        public Task<bool> TrySendAsync(PaymentConfirmationMessage message, CancellationToken cancellationToken)
        {
            Calls++;
            var answer = Answers.Count > 0 ? Answers.Dequeue() : true;
            if (answer is Exception exception)
            {
                throw exception;
            }

            if (answer is true)
            {
                Sent.Add(message);
            }

            return Task.FromResult((bool)answer);
        }
    }

    private static PaymentConfirmationEmailProcessor Processor(World world, FakeMailer mailer, int maxAttempts = 3) =>
        new(world.Fx, mailer, Options.Create(new PaymentConfirmationEmailOptions
        {
            SmtpHost = "smtp.invalid",
            FromAddress = "noreply@smartnutrition.invalid",
            MaxAttempts = maxAttempts,
            RetryAfterMinutes = 5,
            LookbackHours = 24,
        }), world.Fx.Clock, NullLogger<PaymentConfirmationEmailProcessor>.Instance);

    private static async Task<List<PaymentConfirmationEmail>> MarksAsync(World world)
    {
        await using var db = world.Fx.Context();
        return await db.PaymentConfirmationEmails.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task A_verified_payment_is_emailed_once_however_often_it_is_verified_or_its_callback_replayed()
    {
        var world = await World.CreateAsync();
        var fx = world.Fx;
        var service = fx.Service();
        var view = (await service.StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var submission = fx.Simulator.Submit((await fx.PaymentAsync(view.PaymentId)).ProviderReference!, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay);
        Assert.NotNull(submission.Callback);
        await service.HandleCallbackAsync(fx.Simulator.Name, submission.Callback!, default);
        await service.HandleCallbackAsync(fx.Simulator.Name, submission.Callback!, default);
        await service.VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default);
        Assert.Equal("Succeeded", (await fx.PaymentAsync(view.PaymentId)).Status);

        var mailer = new FakeMailer();
        var processor = Processor(world, mailer);
        var first = await processor.RunOnceAsync(default);
        await service.VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default);
        fx.Clock.Set(DepositPaymentServiceTests.Start.AddHours(1));
        var second = await processor.RunOnceAsync(default);
        await Processor(world, mailer).RunOnceAsync(default);

        Assert.Equal((1, 0), (first.Sent, second.Sent));
        var message = Assert.Single(mailer.Sent);
        Assert.Equal($"{fx.UserId:N}@user.test", message.To);
        Assert.Contains("27.50 USD", message.Body);
        Assert.Contains("Method: Card", message.Body);
        Assert.Contains(PaymentHistoryService.ReceiptNumberOf(view.PaymentId), message.Body);
        Assert.Contains("Test payment – no money moved.", message.Body);
        Assert.Contains("(test payment)", message.Subject);
        Assert.DoesNotMatch("(?i)cvv|card number|expiry|pin|password|sim-", message.Body);
        var mark = Assert.Single(await MarksAsync(world));
        Assert.Equal(("Sent", 1), (mark.Status, mark.Attempts));
    }

    [Theory]
    [InlineData("Pending", null)]
    [InlineData("Failed", "Declined")]
    [InlineData("Failed", "Expired")]
    [InlineData("RefundPending", "LateAfterHold")]
    [InlineData("Reversed", "Duplicate")]
    [InlineData("Refunded", null)]
    public async Task No_confirmation_is_sent_for_a_payment_that_did_not_complete(string status, string? reason)
    {
        var world = await World.CreateAsync();
        await world.AddAsync(status, reason, verifiedAt: DepositPaymentServiceTests.Start.UtcDateTime);
        var mailer = new FakeMailer();

        await Processor(world, mailer).RunOnceAsync(default);

        Assert.Equal(0, mailer.Calls);
        Assert.Empty(await MarksAsync(world));
    }

    [Fact]
    public async Task Unverified_or_old_successes_are_not_emailed_and_nothing_happens_without_an_email_provider()
    {
        var world = await World.CreateAsync();
        var settlement = await world.AddAsync("Succeeded", provider: "IsolatedTest");
        await using (var db = world.Fx.Context())
        {
            (await db.Payments.SingleAsync(item => item.PaymentID == settlement.PaymentID)).VerifiedAt = null;
            await db.SaveChangesAsync();
        }

        await world.AddAsync("Succeeded", verifiedAt: DepositPaymentServiceTests.Start.UtcDateTime.AddDays(-3));
        var mailer = new FakeMailer();
        await Processor(world, mailer).RunOnceAsync(default);
        Assert.Equal(0, mailer.Calls);

        await world.AddAsync("Succeeded", verifiedAt: DepositPaymentServiceTests.Start.UtcDateTime);
        var off = new FakeMailer { IsConfigured = false };
        Assert.Equal(new PaymentConfirmationEmailProcessor.RunSummary(0, 0, 0), await Processor(world, off).RunOnceAsync(default));
        Assert.Equal(0, off.Calls);
        Assert.Empty(await MarksAsync(world));
    }

    [Fact]
    public async Task An_email_failure_never_changes_the_payment_and_is_retried_a_limited_number_of_times()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded", verifiedAt: DepositPaymentServiceTests.Start.UtcDateTime);
        var before = JsonSerializer.Serialize(await world.Fx.PaymentAsync(paid.PaymentID));
        var mailer = new FakeMailer();
        mailer.Answers.Enqueue(false);
        mailer.Answers.Enqueue(new InvalidOperationException("smtp down"));
        mailer.Answers.Enqueue(false);
        var processor = Processor(world, mailer, maxAttempts: 3);

        Assert.Equal(1, (await processor.RunOnceAsync(default)).Failed);
        Assert.Equal(0, (await processor.RunOnceAsync(default)).Failed + (await processor.RunOnceAsync(default)).Sent); // retry waits
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(6));
        Assert.Equal(1, (await processor.RunOnceAsync(default)).Failed); // the mailer threw: handled as a failure
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(12));
        Assert.Equal(1, (await processor.RunOnceAsync(default)).Failed);
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(30));
        await processor.RunOnceAsync(default); // attempts used up: no fourth try

        Assert.Equal(3, mailer.Calls);
        var mark = Assert.Single(await MarksAsync(world));
        Assert.Equal(("Failed", 3, (DateTime?)null), (mark.Status, mark.Attempts, mark.SentAt));
        Assert.Equal(before, JsonSerializer.Serialize(await world.Fx.PaymentAsync(paid.PaymentID)));
        await using var db = world.Fx.Context();
        Assert.Equal("PendingDeposit", (await db.Appointments.SingleAsync(item => item.AppointmentID == world.Fx.AppointmentId)).Status);
    }

    [Fact]
    public async Task A_failed_email_succeeds_on_a_later_retry_and_is_not_sent_again()
    {
        var world = await World.CreateAsync();
        await world.AddAsync("Succeeded", verifiedAt: DepositPaymentServiceTests.Start.UtcDateTime);
        var mailer = new FakeMailer();
        mailer.Answers.Enqueue(false);
        var processor = Processor(world, mailer);

        await processor.RunOnceAsync(default);
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(6));
        Assert.Equal(1, (await processor.RunOnceAsync(default)).Sent);
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(20));
        await processor.RunOnceAsync(default);

        Assert.Equal((2, 1), (mailer.Calls, mailer.Sent.Count));
        var mark = Assert.Single(await MarksAsync(world));
        Assert.Equal(("Sent", 2), (mark.Status, mark.Attempts));
    }

    [Fact]
    public async Task A_payment_already_claimed_by_another_run_is_not_sent_again()
    {
        var world = await World.CreateAsync();
        var paid = await world.AddAsync("Succeeded", verifiedAt: DepositPaymentServiceTests.Start.UtcDateTime);
        await using (var db = world.Fx.Context())
        {
            db.PaymentConfirmationEmails.Add(new PaymentConfirmationEmail
            {
                PaymentID = paid.PaymentID,
                Status = "Sending",
                Attempts = 1,
                CreatedAt = DepositPaymentServiceTests.Start.UtcDateTime,
                LastAttemptAt = DepositPaymentServiceTests.Start.UtcDateTime,
            });
            await db.SaveChangesAsync();
        }

        var mailer = new FakeMailer();
        await Processor(world, mailer).RunOnceAsync(default);
        Assert.Equal(0, mailer.Calls);
    }

    [Fact]
    public async Task A_payer_without_an_email_address_is_recorded_and_not_retried()
    {
        var world = await World.CreateAsync();
        await world.AddAsync("Succeeded", verifiedAt: DepositPaymentServiceTests.Start.UtcDateTime);
        await using (var db = world.Fx.Context())
        {
            (await db.Users.SingleAsync(item => item.UserID == world.Fx.UserId)).Email = "";
            await db.SaveChangesAsync();
        }

        var mailer = new FakeMailer();
        var processor = Processor(world, mailer);
        await processor.RunOnceAsync(default);
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddHours(2));
        await processor.RunOnceAsync(default);

        Assert.Equal(0, mailer.Calls);
        Assert.Equal("Failed", Assert.Single(await MarksAsync(world)).Status);
    }
}
