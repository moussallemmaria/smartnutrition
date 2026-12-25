using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// NFR-002: how many statements an FR-070 payment-history request sends, and that putting the details in one statement
/// changed neither what is shown nor who sees it. No database is contacted: the PostgreSQL commands are recorded and
/// answered in memory, and the connection is never opened. These tests measure no time.
/// </summary>
public sealed class PaymentHistoryPerformanceTests
{
    private const string Role = "Role";

    [Theory]
    [InlineData("User")]
    [InlineData("Dietitian")]
    [InlineData("ClinicAdmin")]
    public async Task Every_view_reads_the_role_and_then_one_statement(string role)
    {
        foreach (var call in new Func<PaymentHistoryService, Task>[]
                 {
                     history => history.ListAsync(Guid.NewGuid(), null, null, default),
                     history => history.GetAsync(Guid.NewGuid(), Guid.NewGuid(), default),
                     history => history.GetReceiptAsync(Guid.NewGuid(), Guid.NewGuid(), default),
                 })
        {
            var database = new RecordingDatabase(role);
            await call(new PaymentHistoryService(database));

            Assert.Equal(2, database.Commands.Count);
            Assert.Equal(1, database.Commits);
            Assert.DoesNotContain("\"Payments\"", database.Commands[0]);
            Assert.Contains("\"Payments\"", database.Commands[1]);
        }
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData(null)]
    public async Task A_refused_caller_never_reaches_the_payments(string? role)
    {
        var database = new RecordingDatabase(role);
        var result = await new PaymentHistoryService(database).ListAsync(Guid.NewGuid(), null, null, default);

        Assert.Equal(PaymentHistoryOutcome.Forbidden, result.Outcome);
        Assert.DoesNotContain("\"Payments\"", Assert.Single(database.Commands));
    }

    [Theory]
    [InlineData("User", "WHERE p.\"UserID\" = @")]
    [InlineData("Dietitian", "\"DietitianID\" = @")]
    [InlineData("ClinicAdmin", "\"ManagerUserID\" = @")]
    public async Task The_statement_carries_the_access_filter_and_reads_only_names_of_people(string role, string filter)
    {
        var database = new RecordingDatabase(role);
        await new PaymentHistoryService(database).ListAsync(Guid.NewGuid(), null, null, default);
        var sql = database.Commands[1];

        Assert.Contains(filter, sql);
        Assert.Contains("LIMIT", sql);
        Assert.Contains("ORDER BY p.\"CreatedAt\" DESC, p.\"PaymentID\" DESC", sql);
        // Details are left joins, so a missing one never drops a payment.
        Assert.DoesNotContain("INNER JOIN", sql);
        Assert.Equal(6, Regex.Count(sql, "LEFT JOIN"));
        Assert.Equal(3, Regex.Count(sql, "LEFT JOIN public.\"Users\""));
        Assert.DoesNotContain("\"Email\"", sql);
        Assert.DoesNotContain("\"Phone", sql);
    }

    [Fact]
    public async Task An_administrator_of_two_clinics_sees_each_payment_once_with_its_own_details()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        await using var db = world.Context();
        // The rule FR-070 and FR-073 define, evaluated separately from the service.
        var managed = new HashSet<Guid?> { world.ClinicId, world.SecondOwnClinicId };
        var appointments = (await db.Appointments.AsNoTracking().ToListAsync()).ToDictionary(item => item.AppointmentID);
        var names = (await db.Users.AsNoTracking().ToListAsync()).ToDictionary(item => item.UserID, item => item.FullName);
        var expected = (await db.Payments.AsNoTracking().ToListAsync())
            .Where(item => managed.Contains(item.ClinicID)
                || (item.Purpose == "AppointmentDeposit"
                    && item.AppointmentID is { } id
                    && appointments[id].ClinicID is { } clinic
                    && managed.Contains(clinic)))
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.PaymentID)
            .ToList();
        Assert.True(expected.Count > 5);

        var page = (await new PaymentHistoryService(world).ListAsync(world.AdminId, 0, 50, default)).Value!;

        Assert.Equal(expected.Select(item => item.PaymentID).Order(), page.Items.Select(item => item.PaymentId).Order());
        foreach (var item in page.Items.Where(item => item.Appointment is not null))
        {
            var appointment = appointments[item.Appointment!.AppointmentId];
            Assert.Equal(expected.Single(row => row.PaymentID == item.PaymentId).AppointmentID, appointment.AppointmentID);
            Assert.Equal(names[appointment.DietitianID], item.Appointment.DietitianName);
            Assert.Equal(names[appointment.UserID!.Value], item.Appointment.ClientName);
        }
    }

    /// <summary>A PostgreSQL context whose commands are recorded and answered here; nothing is opened or sent.</summary>
    private sealed class RecordingDatabase(string? role) : DbCommandInterceptor, ITrustedDatabase
    {
        public List<string> Commands { get; } = [];
        public int Commits { get; private set; }
        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(
                new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                    .UseNpgsql("Host=127.0.0.1;Port=1;Database=never-opened;Username=none")
                    .AddInterceptors(this, new NoConnection()).Options),
                _ =>
                {
                    Commits++;
                    return Task.CompletedTask;
                }));

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            var table = new DataTable();
            table.Columns.Add(Role, typeof(string));
            if (Commands.Count == 1 && role is not null)
            {
                table.Rows.Add(role);
            }

            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
        }
    }

    private sealed class NoConnection : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }
}
