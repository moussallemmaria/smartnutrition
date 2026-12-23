using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Clinics;
using SmartNutrition.Models.PlatformFees;
using SmartNutrition.Payments;
using SmartNutrition.PlatformFees;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-075 Tier 2 (approved 2026-12-16): the real fee, payment, simulator and history services against the
/// disposable local PostgreSQL 17 copy of the isolated schema, through the real <c>smartnutrition_trusted</c> and
/// <c>smartnutrition_api</c> logins and the real triggers. Opt-in: runs only when the process has
/// FR075_DISPOSABLE_PG_PORT and the disposable-mode flag; otherwise every test returns at once. Each test starts
/// from a fresh copy of the prepared template (two synthetic clinics, BillingStartMonth December 2026, no price).
/// The database clock is the real one (December 2026); only the application clock moves, by minutes, where a
/// test needs an attempt window to pass.
/// </summary>
[Collection("Fr075DisposablePostgres")]
public class PlatformClinicFeeDisposablePostgresTests
{
    private static readonly DateOnly December = new(2026, 12, 1);

    [Fact]
    public async Task Fee_generation_amount_period_due_date_overdue_one_per_clinic_and_isolation()
    {
        await using var w = await World.CreateAsync();
        if (w is null) return;

        var before = await w.Fees.GetClinicFeesAsync(w.ManagerA, w.ClinicA, default);
        Assert.Equal(ClinicManagementOutcome.Ok, before.Outcome);
        Assert.Null(before.Value!.Current);
        Assert.Equal(PlatformFeeService.Messages.NoPrice, before.Value.Notice);
        Assert.Equal(0, await w.ScalarAsync<long>("SELECT count(*) FROM \"ClinicPlatformFees\""));

        await w.ConfigureDecemberPriceAsync();
        var view = (await w.Fees.GetClinicFeesAsync(w.ManagerA, w.ClinicA, default)).Value!;
        var fee = view.Current!;
        Assert.Equal(30.00m, fee.Amount);
        Assert.Equal("USD", fee.Currency);
        Assert.Equal(December, fee.PeriodStart);
        Assert.Equal(new DateOnly(2026, 12, 31), fee.PeriodEnd);
        Assert.Equal(new DateOnly(2026, 12, 10), fee.DueDate);
        Assert.Equal("Due", fee.Status);
        Assert.Equal("Overdue", fee.DisplayStatus);
        Assert.True(fee.IsOverdue);
        Assert.True(fee.CanPay);
        Assert.Equal("Due", await w.ScalarAsync<string>($"SELECT \"Status\" FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"));

        Assert.True(await w.Fees.GenerateDueFeesAsync(default) >= 1); // clinic B's December fee
        Assert.Equal(0, await w.Fees.GenerateDueFeesAsync(default));
        await w.Fees.GetClinicFeesAsync(w.ManagerA, w.ClinicA, default);
        Assert.Equal(2, await w.ScalarAsync<long>("SELECT count(*) FROM \"ClinicPlatformFees\""));
        Assert.Equal(1, await w.ScalarAsync<long>($"SELECT count(*) FROM \"ClinicPlatformFees\" WHERE \"ClinicID\" = '{w.ClinicA}'"));
        Assert.Equal(1, await w.ScalarAsync<long>($"SELECT count(*) FROM \"ClinicPlatformFees\" WHERE \"ClinicID\" = '{w.ClinicB}'"));

        // A second December fee for clinic A is refused by the database itself (real trusted login).
        var duplicate = await w.TrustedErrorAsync(
            $"INSERT INTO \"ClinicPlatformFees\" (\"FeeID\", \"ClinicID\", \"ScheduleID\", \"PeriodStart\", \"PeriodEnd\", \"DueDate\", \"Amount\", \"Currency\", \"Status\") "
            + $"SELECT gen_random_uuid(), \"ClinicID\", \"ScheduleID\", \"PeriodStart\", \"PeriodEnd\", \"DueDate\", \"Amount\", \"Currency\", 'Due' FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'");
        Assert.NotNull(duplicate);
        Note("T1", $"fee A: {fee.Amount} {fee.Currency} {fee.PeriodStart:yyyy-MM-dd}..{fee.PeriodEnd:yyyy-MM-dd} due {fee.DueDate:yyyy-MM-dd} stored={fee.Status} shown={fee.DisplayStatus}");
        Note("T1", "duplicate December fee insert (trusted login): " + duplicate);

        // Isolation: manager A cannot read clinic B, manager B sees only B, other roles are refused.
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await w.Fees.GetClinicFeesAsync(w.ManagerA, w.ClinicB, default)).Outcome);
        var b = (await w.Fees.GetClinicFeesAsync(w.ManagerB, w.ClinicB, default)).Value!;
        Assert.Equal(w.ClinicB, b.ClinicId);
        Assert.DoesNotContain(b.Fees, item => item.FeeId == fee.FeeId);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await w.Fees.GetClinicFeesAsync(w.Regular, w.ClinicA, default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await w.Fees.GetClinicFeesAsync(w.Dietitian, w.ClinicA, default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await w.Fees.GetClinicFeesAsync(w.Admin, w.ClinicA, default)).Outcome);

        var all = (await w.Fees.ListAllAsync(w.Admin, null, null, null, default)).Value!;
        Assert.Equal(2, all.Fees.Count);
        Assert.Single((await w.Fees.ListAllAsync(w.Admin, w.ClinicB, "2026-12", "Overdue", default)).Value!.Fees);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await w.Fees.ListAllAsync(w.ManagerA, null, null, null, default)).Outcome);

        // Price rules: a second December price is refused (not future); history cannot be edited or deleted.
        var again = await w.Fees.ConfigureAsync(w.Admin, new ConfigurePlatformFeeRequest { Amount = 40m, EffectiveMonth = "2026-12" }, default);
        Assert.NotEqual(ClinicManagementOutcome.Ok, again.Outcome);
        Note("T1", $"second December price via service: {again.Outcome} {again.Message}");
        foreach (var (label, sql) in new[]
        {
            ("price UPDATE", "UPDATE \"PlatformFeeSchedules\" SET \"Amount\" = 1"),
            ("price DELETE", "DELETE FROM \"PlatformFeeSchedules\""),
            ("fee amount UPDATE", $"UPDATE \"ClinicPlatformFees\" SET \"Amount\" = 1 WHERE \"FeeID\" = '{fee.FeeId}'"),
            ("fee DELETE", $"DELETE FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"),
        })
        {
            var error = await w.TrustedErrorAsync(sql);
            Assert.NotNull(error);
            Note("T1", $"{label} (trusted login): {error}");
        }
        Assert.Equal(30.00m, await w.ScalarAsync<decimal>($"SELECT \"Amount\" FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"));
    }

    [Fact]
    public async Task Card_payment_is_paid_only_through_the_provider_and_duplicates_are_handled()
    {
        await using var w = await World.CreateAsync();
        if (w is null) return;
        var fee = await w.DecemberFeeAsync();

        var card = await w.StartAsync(fee.FeeId, "Card");
        var row = await w.PaymentAsync(card.PaymentId);
        Assert.Equal("Pending", row.Status);
        Assert.Equal(30.00m, row.Amount);
        Assert.Equal("USD", row.Currency);
        Assert.Equal("Card", row.Method);
        Assert.Equal("ClinicPlatformFee", row.Purpose);
        Assert.Equal(fee.FeeId, row.ClinicPlatformFeeID);

        // Duplicate start with the same method resumes the open attempt; the current-attempt lookup agrees.
        Assert.Equal(card.PaymentId, (await w.StartAsync(fee.FeeId, "Card")).PaymentId);
        Assert.Equal(card.PaymentId, (await w.Payments.GetCurrentAttemptAsync(w.ManagerA, w.ClinicA, fee.FeeId, default)).Value!.PaymentId);

        // The app returning (client verify) before the provider is paid changes nothing.
        Assert.Equal("Pending", (await w.VerifyAsync(fee.FeeId, card.PaymentId)).Status);
        Assert.Equal("Due", await w.FeeStatusAsync(fee.FeeId));

        // Paying on the simulated checkout produces a signed callback; until it is verified the fee stays Due.
        var callback = w.Submit(row.ProviderReference!, card.CheckoutPath!, SimulatedCheckoutAction.Pay);
        Assert.Equal("Due", await w.FeeStatusAsync(fee.FeeId));
        Assert.Equal(DepositCallbackOutcome.Applied, await w.Deposits.HandleCallbackAsync(w.Simulator.Name, callback, default));
        Assert.Equal("Paid", await w.FeeStatusAsync(fee.FeeId));
        Assert.Equal("Succeeded", (await w.PaymentAsync(card.PaymentId)).Status);
        Assert.Equal(card.PaymentId, await w.ScalarAsync<Guid>($"SELECT \"PaymentID\" FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"));
        Assert.Equal(w.ManagerA, await w.ScalarAsync<Guid>($"SELECT \"PaidByUserID\" FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"));
        Assert.Equal(DepositCallbackOutcome.Replay, await w.Deposits.HandleCallbackAsync(w.Simulator.Name, callback, default));
        Note("T2", "card: verify before paying=Pending; signed callback=Applied -> fee Paid; replay=Replay");

        // A forged callback (unsigned body) is refused; the paid fee cannot be paid or waived again.
        var forged = new ProviderCallbackEnvelope(new Dictionary<string, string>(), callback.Body);
        var forgedOutcome = await w.Deposits.HandleCallbackAsync(w.Simulator.Name, forged, default);
        Assert.NotEqual(DepositCallbackOutcome.Applied, forgedOutcome);
        var payAgain = await w.Payments.StartAttemptAsync(w.ManagerA, w.ClinicA, fee.FeeId, "Whish", default);
        Assert.NotEqual(ClinicManagementOutcome.Ok, payAgain.Outcome);
        var waivePaid = await w.Fees.WaiveAsync(w.Admin, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Goodwill gesture" }, default);
        Assert.NotEqual(ClinicManagementOutcome.Ok, waivePaid.Outcome);
        Note("T2", $"unsigned callback: {forgedOutcome}; pay a Paid fee: {payAgain.Outcome} {payAgain.Message}; waive a Paid fee: {waivePaid.Outcome} {waivePaid.Message}");
        Assert.Equal(1, await w.ScalarAsync<long>($"SELECT count(*) FROM \"Payments\" WHERE \"ClinicPlatformFeeID\" = '{fee.FeeId}' AND \"Status\" = 'Succeeded'"));
    }

    [Fact]
    public async Task Switching_method_supersedes_a_decline_fails_and_a_retry_with_OMT_settles_through_verification()
    {
        await using var w = await World.CreateAsync();
        if (w is null) return;
        var fee = await w.DecemberFeeAsync();

        var card = await w.StartAsync(fee.FeeId, "Card");
        var whish = await w.StartAsync(fee.FeeId, "Whish");
        Assert.NotEqual(card.PaymentId, whish.PaymentId);
        Assert.NotEqual("Pending", (await w.PaymentAsync(card.PaymentId)).Status);
        Assert.Equal("Whish", (await w.PaymentAsync(whish.PaymentId)).Method);

        w.Submit((await w.PaymentAsync(whish.PaymentId)).ProviderReference!, whish.CheckoutPath!, SimulatedCheckoutAction.Decline);
        Assert.Equal("Failed", (await w.VerifyAsync(fee.FeeId, whish.PaymentId)).Status);
        Assert.Equal("Due", await w.FeeStatusAsync(fee.FeeId));

        var omt = await w.StartAsync(fee.FeeId, "OMT");
        Assert.Equal("OMT", (await w.PaymentAsync(omt.PaymentId)).Method);
        w.Submit((await w.PaymentAsync(omt.PaymentId)).ProviderReference!, omt.CheckoutPath!, SimulatedCheckoutAction.Pay);
        Assert.Equal("Succeeded", (await w.VerifyAsync(fee.FeeId, omt.PaymentId)).Status);
        Assert.Equal("Paid", await w.FeeStatusAsync(fee.FeeId));
        Assert.Equal(1, await w.ScalarAsync<long>($"SELECT count(*) FROM \"Payments\" WHERE \"ClinicPlatformFeeID\" = '{fee.FeeId}' AND \"Status\" = 'Succeeded'"));
        Assert.Equal(3, await w.ScalarAsync<long>($"SELECT count(*) FROM \"Payments\" WHERE \"ClinicPlatformFeeID\" = '{fee.FeeId}'"));
        await NotePaymentAsync(w, "T3", "card superseded by Whish", card.PaymentId);
        await NotePaymentAsync(w, "T3", "whish declined", whish.PaymentId);
        await NotePaymentAsync(w, "T3", "omt retry", omt.PaymentId);
    }

    [Fact]
    public async Task Wrong_amount_or_currency_never_settles_a_fee()
    {
        await using var w = await World.CreateAsync();
        if (w is null) return;
        var fee = await w.DecemberFeeAsync();

        // Database: a fee payment whose amount or currency differs from the fee is refused (real trusted login).
        foreach (var (amount, currency) in new[] { (20.00m, "USD"), (30.00m, "LBP") })
        {
            var refused = await w.TrustedErrorAsync(
                "INSERT INTO \"Payments\" (\"PaymentID\", \"UserID\", \"ClinicID\", \"ClinicPlatformFeeID\", \"Amount\", \"Currency\", \"Method\", \"Purpose\", \"Provider\", \"Status\", \"AttemptExpiresAt\", \"CreatedAt\") "
                + $"VALUES (gen_random_uuid(), '{w.ManagerA}', '{w.ClinicA}', '{fee.FeeId}', {amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}, '{currency}', 'Card', 'ClinicPlatformFee', 'Simulated', 'Pending', now() + interval '15 minutes', now())");
            Assert.NotNull(refused);
            Note("T4", $"insert fee payment {amount} {currency} (trusted login): {refused}");
        }

        // Service: the provider reports a different amount, then a different currency, for a real attempt.
        var attempt = await w.StartAsync(fee.FeeId, "Card");
        var wrongAmount = new ProviderPaymentStatus(ProviderPaymentState.Paid, 20.00m, "USD", "sim-wrong-amount", DateTimeOffset.UtcNow);
        await w.Payments.ApplyProviderStatusAsync(attempt.PaymentId, w.Simulator, wrongAmount, default);
        Assert.NotEqual("Succeeded", (await w.PaymentAsync(attempt.PaymentId)).Status);
        Assert.Equal("Due", await w.FeeStatusAsync(fee.FeeId));

        var second = await w.StartAsync(fee.FeeId, "Whish");
        var wrongCurrency = new ProviderPaymentStatus(ProviderPaymentState.Paid, 30.00m, "LBP", "sim-wrong-currency", DateTimeOffset.UtcNow);
        await w.Payments.ApplyProviderStatusAsync(second.PaymentId, w.Simulator, wrongCurrency, default);
        Assert.NotEqual("Succeeded", (await w.PaymentAsync(second.PaymentId)).Status);
        Assert.Equal("Due", await w.FeeStatusAsync(fee.FeeId));
        Assert.Equal(0, await w.ScalarAsync<long>($"SELECT count(*) FROM \"Payments\" WHERE \"ClinicPlatformFeeID\" = '{fee.FeeId}' AND \"Status\" = 'Succeeded'"));
        await NotePaymentAsync(w, "T4", "provider reports 20.00 USD", attempt.PaymentId);
        await NotePaymentAsync(w, "T4", "provider reports 30.00 LBP", second.PaymentId);
    }

    [Fact]
    public async Task Late_and_expired_attempts_leave_the_fee_due_and_a_second_success_is_returned()
    {
        await using var w = await World.CreateAsync(latePaymentWindow: true);
        if (w is null) return;
        var fee = await w.DecemberFeeAsync();

        // Paid after the attempt window closed (late window open): returned, the fee stays Due.
        var late = await w.StartAsync(fee.FeeId, "Card");
        w.Clock.Offset = ClinicFeePaymentService.AttemptWindow + TimeSpan.FromMinutes(1);
        w.Submit((await w.PaymentAsync(late.PaymentId)).ProviderReference!, late.CheckoutPath!, SimulatedCheckoutAction.Pay);
        var lateResult = await w.VerifyAsync(fee.FeeId, late.PaymentId);
        Assert.NotEqual("Succeeded", lateResult.Status);
        Assert.Equal("Due", await w.FeeStatusAsync(fee.FeeId));

        // Abandoned attempt: the background check closes it once the window has passed.
        var abandoned = await w.StartAsync(fee.FeeId, "Whish");
        w.Clock.Offset += ClinicFeePaymentService.AttemptWindow + ProviderLatePaymentWindow() + TimeSpan.FromMinutes(1);
        await w.Payments.VerifyDueAttemptsAsync(20, default);
        Assert.Equal("Failed", (await w.PaymentAsync(abandoned.PaymentId)).Status);
        Assert.Equal("Due", await w.FeeStatusAsync(fee.FeeId));

        // Two successful provider payments for one fee: the first settles it, the second is returned.
        var first = await w.StartAsync(fee.FeeId, "OMT");
        var firstRow = await w.PaymentAsync(first.PaymentId);
        w.Submit(firstRow.ProviderReference!, first.CheckoutPath!, SimulatedCheckoutAction.Pay);
        Assert.Equal("Succeeded", (await w.VerifyAsync(fee.FeeId, first.PaymentId)).Status);
        Assert.Equal("Paid", await w.FeeStatusAsync(fee.FeeId));
        Assert.Equal(1, await w.ScalarAsync<long>($"SELECT count(*) FROM \"Payments\" WHERE \"ClinicPlatformFeeID\" = '{fee.FeeId}' AND \"Status\" = 'Succeeded'"));
        var secondSuccess = await w.TrustedErrorAsync(
            $"UPDATE \"Payments\" SET \"Status\" = 'Succeeded', \"VerifiedAt\" = now() WHERE \"PaymentID\" = '{late.PaymentId}'");
        Assert.NotNull(secondSuccess);
        await NotePaymentAsync(w, "T5", "paid after window", late.PaymentId);
        await NotePaymentAsync(w, "T5", "abandoned", abandoned.PaymentId);
        await NotePaymentAsync(w, "T5", "settling payment", first.PaymentId);
        Note("T5", "second Succeeded for the same fee (trusted login): " + secondSuccess);
    }

    [Fact]
    public async Task Waivers_need_an_admin_a_reason_and_no_pending_payment_and_are_final()
    {
        await using var w = await World.CreateAsync();
        if (w is null) return;
        var fee = await w.DecemberFeeAsync();
        var attempt = await w.StartAsync(fee.FeeId, "Card");

        var blocked = await w.Fees.WaiveAsync(w.Admin, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Launch promotion" }, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, blocked.Outcome);
        Assert.Equal(PlatformFeeService.Messages.PendingPayment, blocked.Message);
        foreach (var user in new[] { w.ManagerA, w.Regular, w.Dietitian })
        {
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await w.Fees.WaiveAsync(user, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Launch promotion" }, default)).Outcome);
        }

        await w.Payments.CancelAttemptAsync(w.ManagerA, w.ClinicA, fee.FeeId, attempt.PaymentId, default);
        Assert.Equal("Failed", (await w.PaymentAsync(attempt.PaymentId)).Status);
        await NotePaymentAsync(w, "T6", "cancelled attempt", attempt.PaymentId);
        foreach (var reason in new[] { "", "   ", "x", new string('a', 600) })
        {
            Assert.Equal(ClinicManagementOutcome.Invalid, (await w.Fees.WaiveAsync(w.Admin, fee.FeeId, new WaivePlatformFeeRequest { Reason = reason }, default)).Outcome);
        }

        var waived = await w.Fees.WaiveAsync(w.Admin, fee.FeeId, new WaivePlatformFeeRequest { Reason = "  Launch promotion  " }, default);
        Assert.Equal(ClinicManagementOutcome.Ok, waived.Outcome);
        Assert.Equal("Waived", await w.FeeStatusAsync(fee.FeeId));
        Assert.Equal(w.Admin, await w.ScalarAsync<Guid>($"SELECT \"WaivedByUserID\" FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"));
        Assert.Equal("Launch promotion", await w.ScalarAsync<string>($"SELECT \"WaiverReason\" FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"));
        Assert.True(await w.ScalarAsync<bool>($"SELECT \"WaivedAt\" > now() - interval '5 minutes' FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{fee.FeeId}'"));

        Assert.NotEqual(ClinicManagementOutcome.Ok, (await w.Fees.WaiveAsync(w.Admin, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Again" }, default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await w.Payments.StartAttemptAsync(w.ManagerA, w.ClinicA, fee.FeeId, "Card", default)).Outcome);
        var reopen = await w.TrustedErrorAsync($"UPDATE \"ClinicPlatformFees\" SET \"Status\" = 'Due' WHERE \"FeeID\" = '{fee.FeeId}'");
        Assert.NotNull(reopen);
        Note("T6", $"pending blocks waiver: {blocked.Outcome} {blocked.Message}; reopen Waived->Due (trusted login): {reopen}");
        var clinicView = (await w.Fees.GetClinicFeesAsync(w.ManagerA, w.ClinicA, default)).Value!.Current!;
        Assert.Equal("Waived", clinicView.Status);
        Assert.False(clinicView.CanPay);
    }

    [Fact]
    public async Task History_and_receipt_show_the_fee_payment_to_its_payer_only()
    {
        await using var w = await World.CreateAsync();
        if (w is null) return;
        var fee = await w.DecemberFeeAsync();
        var attempt = await w.StartAsync(fee.FeeId, "Whish");
        w.Submit((await w.PaymentAsync(attempt.PaymentId)).ProviderReference!, attempt.CheckoutPath!, SimulatedCheckoutAction.Pay);
        Assert.Equal("Succeeded", (await w.VerifyAsync(fee.FeeId, attempt.PaymentId)).Status);

        var page = await w.History.ListAsync(w.ManagerA, null, null, default);
        Assert.Equal(PaymentHistoryOutcome.Ok, page.Outcome);
        var item = Assert.Single(page.Value!.Items, entry => entry.PaymentId == attempt.PaymentId);
        Assert.Equal("ClinicPlatformFee", item.Purpose);
        Assert.Equal("Clinic Platform Fee", item.PurposeLabel);
        Assert.Equal("Succeeded", item.Status);
        Assert.Equal("Whish", item.Method);
        Assert.Equal(30.00m, item.Amount);
        Assert.True(item.IsTest);
        Assert.Equal("December 2026", item.PlatformFee!.PeriodLabel);
        Assert.Equal("FR075 DISPOSABLE Test Clinic A", item.PlatformFee.ClinicName);

        var receipt = await w.History.GetReceiptAsync(w.ManagerA, attempt.PaymentId, default);
        Assert.Equal(PaymentHistoryOutcome.Ok, receipt.Outcome);
        Assert.Equal(30.00m, receipt.Value!.Amount);
        Assert.Equal("Whish", receipt.Value.Method);
        Assert.True(receipt.Value.IsTest);
        Assert.False(string.IsNullOrWhiteSpace(receipt.Value.TestNotice));
        Assert.Equal("December 2026", receipt.Value.PlatformFee!.PeriodLabel);
        Assert.False(string.IsNullOrWhiteSpace(receipt.Value.PaidBy));

        foreach (var other in new[] { w.ManagerB, w.Regular, w.Dietitian, w.Admin })
        {
            var list = await w.History.ListAsync(other, null, null, default);
            Assert.True(list.Outcome != PaymentHistoryOutcome.Ok || list.Value!.Items.All(entry => entry.PaymentId != attempt.PaymentId));
            Assert.NotEqual(PaymentHistoryOutcome.Ok, (await w.History.GetReceiptAsync(other, attempt.PaymentId, default)).Outcome);
            Assert.NotEqual(PaymentHistoryOutcome.Ok, (await w.History.GetAsync(other, attempt.PaymentId, default)).Outcome);
        }
    }

    [Fact]
    public async Task Fee_payment_transition_deletion_and_immutability_matrix_on_real_records()
    {
        await using var w = await World.CreateAsync(latePaymentWindow: true);
        if (w is null) return;
        var feeA = await w.DecemberFeeAsync();

        // Real records in every state, made by the real services and the simulated provider.
        var late = await w.StartAsync(feeA.FeeId, "Card");
        w.Clock.Offset = ClinicFeePaymentService.AttemptWindow + TimeSpan.FromMinutes(1);
        w.Submit((await w.PaymentAsync(late.PaymentId)).ProviderReference!, late.CheckoutPath!, SimulatedCheckoutAction.Pay);
        await w.VerifyAsync(feeA.FeeId, late.PaymentId);
        var declined = await w.StartAsync(feeA.FeeId, "Whish");
        w.Submit((await w.PaymentAsync(declined.PaymentId)).ProviderReference!, declined.CheckoutPath!, SimulatedCheckoutAction.Decline);
        await w.VerifyAsync(feeA.FeeId, declined.PaymentId);
        var mismatch = await w.StartAsync(feeA.FeeId, "OMT");
        await w.Payments.ApplyProviderStatusAsync(mismatch.PaymentId, w.Simulator, new ProviderPaymentStatus(ProviderPaymentState.Paid, 25.00m, "USD", "sim-matrix", DateTimeOffset.UtcNow), default);
        var pending = await w.StartAsync(feeA.FeeId, "Card");

        var feeB = (await w.Fees.GetClinicFeesAsync(w.ManagerB, w.ClinicB, default)).Value!.Current!;
        var paidB = (await w.Payments.StartAttemptAsync(w.ManagerB, w.ClinicB, feeB.FeeId, "Card", default)).Value!;
        w.Submit((await w.PaymentAsync(paidB.PaymentId)).ProviderReference!, paidB.CheckoutPath!, SimulatedCheckoutAction.Pay);
        Assert.Equal("Succeeded", (await w.Payments.VerifyAttemptAsync(w.ManagerB, w.ClinicB, feeB.FeeId, paidB.PaymentId, default)).Value!.Status);

        var rows = new Dictionary<string, Guid>
        {
            ["Pending"] = pending.PaymentId, ["Succeeded"] = paidB.PaymentId, ["Failed"] = declined.PaymentId,
            ["Reversed"] = late.PaymentId, ["RefundPending"] = mismatch.PaymentId,
        };
        foreach (var (state, id) in rows)
        {
            Assert.Equal(state, (await w.PaymentAsync(id)).Status);
            await NotePaymentAsync(w, "T8", "fixture " + state, id);
        }

        string Set(Guid id, string assignments) => $"UPDATE \"Payments\" SET {assignments} WHERE \"PaymentID\" = '{id}'";
        var allowed = new (string Label, string Sql)[]
        {
            ("Pending -> Succeeded (verified)", Set(rows["Pending"], "\"Status\" = 'Succeeded', \"VerifiedAt\" = now()")),
            ("Pending -> Failed", Set(rows["Pending"], "\"Status\" = 'Failed', \"StatusReason\" = 'Declined'")),
            ("Pending -> RefundPending", Set(rows["Pending"], "\"Status\" = 'RefundPending', \"StatusReason\" = 'AmountMismatch'")),
            ("RefundPending -> Reversed", Set(rows["RefundPending"], "\"Status\" = 'Reversed'")),
            ("RecordLostAt first set", Set(rows["RefundPending"], "\"RecordLostAt\" = now()")),
        };
        foreach (var (label, sql) in allowed)
        {
            var error = await w.TrustedErrorAsync(sql);
            Note("T8", $"ALLOWED {label}: {error ?? "accepted (rolled back)"}");
            Assert.Null(error);
        }

        var refused = new List<(string Label, string Sql, string Code)>
        {
            ("Pending -> Reversed", Set(rows["Pending"], "\"Status\" = 'Reversed'"), "status_transition_not_allowed"),
            ("Pending -> Refunded", Set(rows["Pending"], "\"Status\" = 'Refunded'"), "not_refundable"),
            ("Pending -> Succeeded unverified", Set(rows["Pending"], "\"Status\" = 'Succeeded'"), "not_verified"),
            ("RefundPending -> Succeeded", Set(rows["RefundPending"], "\"Status\" = 'Succeeded', \"VerifiedAt\" = now()"), "status_transition_not_allowed"),
            ("RefundPending -> Failed", Set(rows["RefundPending"], "\"Status\" = 'Failed'"), "status_transition_not_allowed"),
            ("RefundPending -> Pending", Set(rows["RefundPending"], "\"Status\" = 'Pending'"), "status_transition_not_allowed"),
            ("StatusReason changed", Set(rows["Failed"], "\"StatusReason\" = 'Expired'"), "status_reason_is_immutable"),
            ("StatusReason cleared", Set(rows["Failed"], "\"StatusReason\" = NULL"), "status_reason_is_immutable"),
            ("RecordLostAt changed after being set", Set(rows["RefundPending"], "\"RecordLostAt\" = now()") + "; " + Set(rows["RefundPending"], "\"RecordLostAt\" = now() + interval '1 hour'"), "record_lost_is_immutable"),
            ("fee link changed", Set(rows["Failed"], $"\"ClinicPlatformFeeID\" = '{feeB.FeeId}'"), "payment_details_are_immutable"),
            ("TRUNCATE Payments", "TRUNCATE \"Payments\"", ""),
            ("TRUNCATE Payments CASCADE", "TRUNCATE \"Payments\" CASCADE", ""),
            ("one pending attempt per fee", $"INSERT INTO \"Payments\" (\"PaymentID\", \"UserID\", \"ClinicID\", \"ClinicPlatformFeeID\", \"Amount\", \"Currency\", \"Method\", \"Purpose\", \"Provider\", \"ProviderReference\", \"Status\", \"AttemptExpiresAt\", \"CreatedAt\") VALUES (gen_random_uuid(), '{w.ManagerA}', '{w.ClinicA}', '{feeA.FeeId}', 30.00, 'USD', 'Card', 'ClinicPlatformFee', 'Simulated', 'matrix-pending', 'Pending', now() + interval '10 minutes', now())", "UX_Payments_OnePendingFeeAttempt"),
            ("second Succeeded for one fee", Set(rows["Pending"], "\"Status\" = 'Succeeded', \"VerifiedAt\" = now()") + "; "
                + $"INSERT INTO \"Payments\" (\"PaymentID\", \"UserID\", \"ClinicID\", \"ClinicPlatformFeeID\", \"Amount\", \"Currency\", \"Method\", \"Purpose\", \"Provider\", \"ProviderReference\", \"Status\", \"AttemptExpiresAt\", \"CreatedAt\") VALUES ('00000000-0000-4000-8000-0000000f0751', '{w.ManagerA}', '{w.ClinicA}', '{feeA.FeeId}', 30.00, 'USD', 'Card', 'ClinicPlatformFee', 'Simulated', 'matrix-second', 'Pending', now() + interval '10 minutes', now()); "
                + "UPDATE \"Payments\" SET \"Status\" = 'Succeeded', \"VerifiedAt\" = now() WHERE \"PaymentID\" = '00000000-0000-4000-8000-0000000f0751'", "UX_Payments_OneSucceededFeePayment"),
            ("new payment for a Paid fee", $"INSERT INTO \"Payments\" (\"PaymentID\", \"UserID\", \"ClinicID\", \"ClinicPlatformFeeID\", \"Amount\", \"Currency\", \"Method\", \"Purpose\", \"Provider\", \"ProviderReference\", \"Status\", \"AttemptExpiresAt\", \"CreatedAt\") VALUES (gen_random_uuid(), '{w.ManagerB}', '{w.ClinicB}', '{feeB.FeeId}', 30.00, 'USD', 'Card', 'ClinicPlatformFee', 'Simulated', 'matrix-paid', 'Pending', now() + interval '10 minutes', now())", "clinic_fee_not_due"),
            ("payment by a non-manager", $"INSERT INTO \"Payments\" (\"PaymentID\", \"UserID\", \"ClinicID\", \"ClinicPlatformFeeID\", \"Amount\", \"Currency\", \"Method\", \"Purpose\", \"Provider\", \"ProviderReference\", \"Status\", \"AttemptExpiresAt\", \"CreatedAt\") VALUES (gen_random_uuid(), '{w.Regular}', '{w.ClinicA}', '{feeA.FeeId}', 30.00, 'USD', 'Card', 'ClinicPlatformFee', 'Simulated', 'matrix-user', 'Pending', now() + interval '10 minutes', now())", "requires_clinic_administrator"),
            ("payment starting Succeeded", $"INSERT INTO \"Payments\" (\"PaymentID\", \"UserID\", \"ClinicID\", \"ClinicPlatformFeeID\", \"Amount\", \"Currency\", \"Method\", \"Purpose\", \"Provider\", \"ProviderReference\", \"Status\", \"VerifiedAt\", \"AttemptExpiresAt\", \"CreatedAt\") VALUES (gen_random_uuid(), '{w.ManagerA}', '{w.ClinicA}', '{feeA.FeeId}', 30.00, 'USD', 'Card', 'ClinicPlatformFee', 'Simulated', 'matrix-direct', 'Succeeded', now(), now() + interval '10 minutes', now())", "must_start_pending"),
        };
        foreach (var from in new[] { "Succeeded", "Failed", "Reversed" })
        {
            foreach (var to in new[] { "Pending", "Succeeded", "Failed", "RefundPending", "Reversed" }.Where(to => to != from))
            {
                refused.Add(($"{from} -> {to}", Set(rows[from], $"\"Status\" = '{to}', \"VerifiedAt\" = coalesce(\"VerifiedAt\", now())"), "status_transition_not_allowed"));
            }

            refused.Add(($"{from} -> Refunded", Set(rows[from], "\"Status\" = 'Refunded'"), "not_refundable"));
        }

        foreach (var (state, id) in rows)
        {
            refused.Add(($"DELETE {state} fee payment", $"DELETE FROM \"Payments\" WHERE \"PaymentID\" = '{id}'", "cannot_be_deleted"));
        }

        foreach (var (label, sql, code) in refused)
        {
            var error = await w.TrustedErrorAsync(sql);
            Note("T8", $"REFUSED {label}: {error ?? "NOT REFUSED"}");
            Assert.NotNull(error);
            Assert.DoesNotContain("no rows affected", error, StringComparison.Ordinal);
            Assert.Contains(code, error, StringComparison.Ordinal);
        }

        // Other logins: the owner cannot write fee payments; the API login cannot change or delete them.
        foreach (var (login, sql) in new[]
        {
            ("postgres", Set(rows["Pending"], "\"Status\" = 'Failed'")),
            ("postgres", $"DELETE FROM \"Payments\" WHERE \"PaymentID\" = '{rows["Failed"]}'"),
            ("smartnutrition_api", Set(rows["Pending"], "\"Status\" = 'Failed'")),
            ("smartnutrition_api", $"DELETE FROM \"Payments\" WHERE \"PaymentID\" = '{rows["Failed"]}'"),
        })
        {
            var error = await w.ErrorAsAsync(login, sql);
            Note("T8", $"REFUSED as {login}: {sql[..Math.Min(40, sql.Length)]}...: {error ?? "NOT REFUSED"}");
            Assert.NotNull(error);
        }

        foreach (var (state, id) in rows)
        {
            Assert.Equal(state, (await w.PaymentAsync(id)).Status);
        }
    }

    private static TimeSpan ProviderLatePaymentWindow() => SimulatedPaymentProvider.LatePaymentWindow;

    /// <summary>Appends one line to the evidence file named by FR075_DISPOSABLE_EVIDENCE (opt-in runs only).</summary>
    private static void Note(string scenario, string line)
    {
        var path = Environment.GetEnvironmentVariable("FR075_DISPOSABLE_EVIDENCE");
        if (!string.IsNullOrEmpty(path))
        {
            lock (typeof(PlatformClinicFeeDisposablePostgresTests))
            {
                File.AppendAllText(path, $"{scenario} | {line}{Environment.NewLine}");
            }
        }
    }

    private static async Task NotePaymentAsync(World w, string scenario, string label, Guid paymentId)
    {
        var row = await w.PaymentAsync(paymentId);
        Note(scenario, $"{label}: method={row.Method} status={row.Status} reason={row.StatusReason ?? "-"} amount={row.Amount} {row.Currency}");
    }

    // ------------------------------------------------------------------ disposable world

    internal sealed class World : IAsyncDisposable
    {
        public const string PortVariable = "FR075_DISPOSABLE_PG_PORT";
        private const string Template = "smartnutrition_fr075_template";

        private World(int port, bool latePaymentWindow)
        {
            Port = port;
            string Cs(string user, string database = Fr075DisposableTestMode.DatabaseName) =>
                $"Host=127.0.0.1;Port={port};Database={database};Username={user};Pooling=false;Timeout=15;Command Timeout=60";
            OwnerConnection = Cs("postgres");
            TrustedConnection = Cs("smartnutrition_trusted");
            var values = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = OwnerConnection,
                ["ConnectionStrings:TrustedConnection"] = TrustedConnection,
                ["ConnectionStrings:UserConnection"] = Cs("smartnutrition_api"),
                ["Authentication:SupabaseJwt:Issuer"] = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1",
                ["Authentication:SupabaseJwt:Signing:JwksUri"] = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json",
                ["Payments:Methods:Card"] = "Simulated",
                ["Payments:Methods:Whish"] = "Simulated",
                ["Payments:Methods:OMT"] = "Simulated",
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var host = new DevelopmentHost();
            var options = new PaymentOptions();
            configuration.GetSection(PaymentOptions.SectionName).Bind(options);
            options.Simulated.LatePaymentWindowEnabled = latePaymentWindow;

            Simulator = new SimulatedPaymentProvider(new StaticMonitor(options), Clock, configuration, host);
            var plan = PaymentMethodPlan.Resolve(configuration, host);
            var catalog = new PaymentMethodCatalog(plan, new IPaymentProvider[] { Simulator });
            var trusted = new NpgsqlTrustedDatabase(configuration);
            Fees = new PlatformFeeService(trusted, Clock);
            Payments = new ClinicFeePaymentService(trusted, catalog, Clock);
            Deposits = new DepositPaymentService(new NpgsqlUserDatabase(configuration), trusted, catalog, Clock, logger: null, fees: Payments);
            History = new PaymentHistoryService(trusted);
        }

        public int Port { get; }
        public string OwnerConnection { get; }
        public string TrustedConnection { get; }
        public OffsetClock Clock { get; } = new();
        public SimulatedPaymentProvider Simulator { get; }
        public PlatformFeeService Fees { get; }
        public ClinicFeePaymentService Payments { get; }
        public DepositPaymentService Deposits { get; }
        public PaymentHistoryService History { get; }
        public Guid ManagerA { get; private set; }
        public Guid ManagerB { get; private set; }
        public Guid Admin { get; private set; }
        public Guid Dietitian { get; private set; }
        public Guid Regular { get; private set; }
        public Guid ClinicA { get; private set; }
        public Guid ClinicB { get; private set; }

        /// <summary>Null (test skipped) unless the process opted in; otherwise a fresh copy of the template.</summary>
        public static async Task<World?> CreateAsync(bool latePaymentWindow = false)
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable(PortVariable), out var port)
                || Fr075DisposableTestMode.ReadFlag() != Fr075DisposableTestMode.FlagValue)
            {
                return null;
            }

            // Recreate the disposable database from the prepared template (bootstrap superuser, loopback only).
            var admin = $"Host=127.0.0.1;Port={port};Database=postgres;Username=supabase_admin;Pooling=false";
            await using (var connection = new NpgsqlConnection(admin))
            {
                await connection.OpenAsync();
                foreach (var sql in new[]
                {
                    $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{Fr075DisposableTestMode.DatabaseName}' AND pid <> pg_backend_pid()",
                    $"DROP DATABASE IF EXISTS {Fr075DisposableTestMode.DatabaseName}",
                    $"CREATE DATABASE {Fr075DisposableTestMode.DatabaseName} TEMPLATE {Template} OWNER postgres",
                })
                {
                    await using var command = new NpgsqlCommand(sql, connection);
                    await command.ExecuteNonQueryAsync();
                }
            }

            var world = new World(port, latePaymentWindow);
            Fr075DisposableTestMode.VerifyMarker(world.OwnerConnection);
            await using (var connection = new NpgsqlConnection(world.OwnerConnection))
            {
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand("SELECT \"Key\", \"Id\" FROM fr075_disposable_test.fixture", connection);
                await using var reader = await command.ExecuteReaderAsync();
                var ids = new Dictionary<string, Guid>();
                while (await reader.ReadAsync())
                {
                    ids[reader.GetString(0)] = reader.GetGuid(1);
                }

                world.ManagerA = ids["manager_a"];
                world.ManagerB = ids["manager_b"];
                world.Admin = ids["admin_http"];
                world.Dietitian = ids["dietitian"];
                world.Regular = ids["regular"];
                world.ClinicA = ids["clinic_a"];
                world.ClinicB = ids["clinic_b"];
            }

            return world;
        }

        public async Task ConfigureDecemberPriceAsync()
        {
            var result = await Fees.ConfigureAsync(Admin, new ConfigurePlatformFeeRequest { Amount = 30.00m, EffectiveMonth = "2026-12" }, default);
            Assert.True(result.Outcome == ClinicManagementOutcome.Ok, result.Message);
        }

        public async Task<PlatformFeeItemResponse> DecemberFeeAsync()
        {
            await ConfigureDecemberPriceAsync();
            return (await Fees.GetClinicFeesAsync(ManagerA, ClinicA, default)).Value!.Current!;
        }

        public async Task<PlatformFeeAttemptResponse> StartAsync(Guid feeId, string method)
        {
            var result = await Payments.StartAttemptAsync(ManagerA, ClinicA, feeId, method, default);
            Assert.True(result.Outcome == ClinicManagementOutcome.Ok, result.Message);
            return result.Value!;
        }

        public async Task<PlatformFeeAttemptResponse> VerifyAsync(Guid feeId, Guid paymentId)
        {
            var result = await Payments.VerifyAttemptAsync(ManagerA, ClinicA, feeId, paymentId, default);
            Assert.True(result.Outcome == ClinicManagementOutcome.Ok, result.Message);
            return result.Value!;
        }

        public ProviderCallbackEnvelope Submit(string reference, string checkoutPath, SimulatedCheckoutAction action)
        {
            var token = checkoutPath[(checkoutPath.IndexOf("#token=", StringComparison.Ordinal) + 7)..];
            var submission = Simulator.Submit(reference, token, action);
            Assert.True(submission.Accepted, submission.RefusalCode);
            return submission.Callback!;
        }

        public async Task<Payment> PaymentAsync(Guid paymentId)
        {
            await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(OwnerConnection).Options);
            return await db.Payments.AsNoTracking().SingleAsync(item => item.PaymentID == paymentId);
        }

        public Task<string> FeeStatusAsync(Guid feeId) =>
            ScalarAsync<string>($"SELECT \"Status\" FROM \"ClinicPlatformFees\" WHERE \"FeeID\" = '{feeId}'");

        public async Task<T> ScalarAsync<T>(string sql)
        {
            await using var connection = new NpgsqlConnection(OwnerConnection);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            return (T)(await command.ExecuteScalarAsync())!;
        }

        /// <summary>Runs a statement as the real smartnutrition_trusted login inside a rolled-back transaction; returns the error, or null.</summary>
        public async Task<string?> TrustedErrorAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(TrustedConnection);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                await using var command = new NpgsqlCommand(sql, connection, transaction);
                var rows = await command.ExecuteNonQueryAsync();
                return rows == 0 ? "no rows affected" : null;
            }
            catch (PostgresException exception)
            {
                return exception.SqlState + " " + exception.MessageText;
            }
            finally
            {
                // Always rolled back: nothing a probe does persists.
                await transaction.RollbackAsync();
            }
        }

        /// <summary>Like <see cref="TrustedErrorAsync"/> but as another real login (postgres or smartnutrition_api).</summary>
        public async Task<string?> ErrorAsAsync(string login, string sql)
        {
            var connectionString = new NpgsqlConnectionStringBuilder(OwnerConnection) { Username = login }.ConnectionString;
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                await using var command = new NpgsqlCommand(sql, connection, transaction);
                var affected = await command.ExecuteNonQueryAsync();
                return affected == 0 ? "no rows affected" : null;
            }
            catch (PostgresException exception)
            {
                return exception.SqlState + " " + exception.MessageText;
            }
            finally
            {
                await transaction.RollbackAsync();
            }
        }

        public ValueTask DisposeAsync()
        {
            NpgsqlConnection.ClearAllPools();
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class OffsetClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }

    private sealed class StaticMonitor(PaymentOptions options) : IOptionsMonitor<PaymentOptions>
    {
        public PaymentOptions CurrentValue => options;

        public PaymentOptions Get(string? name) => options;

        public IDisposable? OnChange(Action<PaymentOptions, string?> listener) => null;
    }

    private sealed class DevelopmentHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
