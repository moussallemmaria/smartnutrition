using System.Net;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// NFR-002: the combined session message and the payment-history statement on a disposable local PostgreSQL 17 with
/// synthetic users, through the real <c>smartnutrition_api</c> and <c>smartnutrition_trusted</c> logins and the
/// repository's row-level security. Opt-in: runs only when NFR002_DISPOSABLE_PG_PORT and
/// NFR002_DISPOSABLE_PG_PASSWORD are set; otherwise every test returns at once.
/// </summary>
public partial class SessionBatchDisposablePostgresTests
{
    private static readonly DateTime SuspendedAt = new(2026, 12, 20, 8, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_reader_reports_active_suspended_and_missing_accounts_and_every_change_at_once()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var database = local.User();
        var reader = new UserScopedAccountStatusReader(database);
        var admin = await local.AddUserAsync("Admin");
        var user = await local.AddUserAsync();

        Assert.Equal(new AccountStatusRead(AccountStatusReadStatus.Active), await reader.ReadAsync(user, default));
        await local.SuspendAsync(user, admin);
        var suspended = await reader.ReadAsync(user, default);
        Assert.Equal(new AccountStatusRead(AccountStatusReadStatus.Suspended, SuspendedAt), suspended);
        Assert.Equal(DateTimeKind.Utc, suspended.SuspendedAt!.Value.Kind);
        await local.ExecuteAsync($"UPDATE \"Users\" SET \"AccountStatus\" = 'Active', \"SuspendedAt\" = NULL, \"SuspendedByUserID\" = NULL WHERE \"UserID\" = '{user}'");
        Assert.Equal(AccountStatusReadStatus.Active, (await reader.ReadAsync(user, default)).Status);
        Assert.Equal(AccountStatusReadStatus.Missing, (await reader.ReadAsync(Guid.NewGuid(), default)).Status);
    }

    [Fact]
    public async Task A_session_sees_and_changes_only_its_own_user_and_leaves_nothing_on_a_reused_connection()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var database = local.User(maxPoolSize: 1);
        var (first, second) = (await local.AddUserAsync(), await local.AddUserAsync());

        foreach (var (self, other) in new[] { (first, second), (second, first) })
        {
            await using (var scope = await database.BeginAsync(self, default))
            {
                Assert.Equal([self], await scope.Db.Users.Select(user => user.UserID).ToListAsync());
                Assert.Equal(0, await scope.Db.Users.Where(user => user.UserID == other).ExecuteUpdateAsync(set => set.SetProperty(user => user.FullName, "Changed")));
                await scope.CommitAsync(default);
            }

            Assert.Equal(AccountStatusReadStatus.Active, (await new UserScopedAccountStatusReader(database).ReadAsync(self, default)).Status);
        }

        Assert.Equal(0L, await local.ScalarAsync("SELECT count(*) FROM \"Users\" WHERE \"FullName\" = 'Changed'"));

        // The status query itself is also limited by row-level security, whatever user id it is given.
        await using var source = NpgsqlDataSourceGuard.Create(local.Login("smartnutrition_api", maxPoolSize: 1));
        await using (var connection = await source.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using (var batch = NpgsqlUserDatabase.CreateSessionBatch(connection, transaction, first))
            {
                batch.BatchCommands.Add(NpgsqlUserDatabase.CreateAccountStatusCommand(second));
                await using var reader = await batch.ExecuteReaderAsync();
                Assert.True(await reader.NextResultAsync());
                Assert.True(await reader.NextResultAsync());
                Assert.False(await reader.ReadAsync());
            }

            await transaction.CommitAsync();
        }

        // Same physical connection, no session: neither the role nor the user is left behind.
        await using var after = source.CreateCommand(
            "SELECT current_user::text || '|' || coalesce(current_setting('request.jwt.claim.sub', true), '') || coalesce(current_setting('request.jwt.claims', true), '')");
        Assert.Equal("smartnutrition_api|", await after.ExecuteScalarAsync());
        await using var direct = source.CreateCommand("SELECT count(*) FROM public.\"Users\"");
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => direct.ExecuteScalarAsync())).SqlState);
    }

    [Theory]
    [InlineData("nfr002_bypass")]
    [InlineData("nfr002_norole")]
    public async Task A_login_that_bypasses_the_rules_or_cannot_take_the_role_is_refused(string login)
    {
        if (Local.TryCreate() is not { } local) return;
        await using var database = local.User(login);
        var user = await local.AddUserAsync();

        await Assert.ThrowsAsync<UserDatabaseUnavailableException>(() => database.BeginAsync(user, default));
        await Assert.ThrowsAsync<UserDatabaseUnavailableException>(() => database.ReadAccountStatusAsync(user, default));
        Assert.Equal(AccountStatusReadStatus.Unavailable, (await new UserScopedAccountStatusReader(database).ReadAsync(user, default)).Status);
    }

    [Fact]
    public async Task A_wrong_auth_uid_is_refused_and_a_database_without_the_columns_is_recognised()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var database = local.User();
        var reader = new UserScopedAccountStatusReader(database);
        var user = await local.AddUserAsync();
        var original = (string)(await local.ScalarAsync("SELECT pg_get_functiondef('auth.uid()'::regprocedure)"))!;
        try
        {
            await local.ExecuteAsync($"CREATE OR REPLACE FUNCTION auth.uid() RETURNS uuid LANGUAGE sql STABLE AS $$ SELECT '{Guid.NewGuid()}'::uuid $$");
            await Assert.ThrowsAsync<UserDatabaseUnavailableException>(() => database.BeginAsync(user, default));
            Assert.Equal(AccountStatusReadStatus.Unavailable, (await reader.ReadAsync(user, default)).Status);
        }
        finally
        {
            await local.ExecuteAsync(original);
        }

        try
        {
            await local.ExecuteAsync("ALTER TABLE \"Users\" RENAME COLUMN \"SuspendedAt\" TO \"SuspendedAtHidden\"");
            Assert.Equal(AccountStatusReadStatus.NotInstalled, (await reader.ReadAsync(user, default)).Status);
        }
        finally
        {
            await local.ExecuteAsync("ALTER TABLE \"Users\" RENAME COLUMN \"SuspendedAtHidden\" TO \"SuspendedAt\"");
        }

        Assert.Equal(AccountStatusReadStatus.Active, (await reader.ReadAsync(user, default)).Status);
    }

    [Fact]
    public async Task Many_simultaneous_requests_never_get_another_users_status()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var database = local.User(maxPoolSize: 5);
        var reader = new UserScopedAccountStatusReader(database);
        var admin = await local.AddUserAsync("Admin");
        var (active, suspended) = (await local.AddUserAsync(), await local.AddUserAsync());
        await local.SuspendAsync(suspended, admin);

        await Parallel.ForEachAsync(Enumerable.Range(0, 400), new ParallelOptions { MaxDegreeOfParallelism = 20 }, async (index, token) =>
        {
            var expected = index % 2 == 0 ? AccountStatusReadStatus.Active : AccountStatusReadStatus.Suspended;
            Assert.Equal(expected, (await reader.ReadAsync(index % 2 == 0 ? active : suspended, token)).Status);
        });
    }

    [Fact]
    public async Task Payment_history_shows_each_role_its_own_payments_and_the_trips_are_counted_on_the_wire()
    {
        if (Local.TryCreate() is not { } local) return;
        var data = await local.AddPaymentsAsync();
        await using var proxy = new TripCounter(local.Port);
        await using var user = local.User(port: proxy.Port, maxPoolSize: 1);
        await using var trusted = local.Trusted(proxy.Port);
        var history = new PaymentHistoryService(trusted);
        async Task<Guid[]> List(Guid viewer) =>
            (await history.ListAsync(viewer, null, null, default)).Value!.Items.Select(item => item.PaymentId).ToArray();

        Assert.Equal([data.Deposit], await List(data.Payer));
        Assert.Equal([data.OtherDeposit], await List(data.OtherPayer));
        Assert.Equal([data.Deposit], await List(data.Dietitian));
        Assert.Equal([data.FeePayment, data.Deposit], await List(data.Manager));
        Assert.Equal([data.OtherDeposit], await List(data.OtherManager));
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetAsync(data.OtherManager, data.Deposit, default)).Outcome);
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetReceiptAsync(data.OtherPayer, data.Deposit, default)).Outcome);
        var receipt = (await history.GetReceiptAsync(data.Manager, data.Deposit, default)).Value!;
        Assert.Equal(("Payer", "Dietitian", 30m), (receipt.PaidBy, receipt.Appointment!.DietitianName, receipt.RemainingAmount));
        Assert.Equal("Clinic A", (await history.GetReceiptAsync(data.Manager, data.FeePayment, default)).Value!.PlatformFee!.ClinicName);

        // Warm connections from here: only the request itself is counted.
        await user.ReadAccountStatusAsync(data.Manager, default);
        Assert.Equal(2, await proxy.CountAsync(() => user.ReadAccountStatusAsync(data.Manager, default)));
        Assert.Equal(1, await proxy.CountAsync(async () =>
        {
            var scope = await user.BeginAsync(data.Manager, default);
            proxy.Freeze();
            await scope.DisposeAsync();
        }));
        Assert.Equal(3, await proxy.CountAsync(() => List(data.Manager)));
        Assert.Equal(3, await proxy.CountAsync(() => List(data.Payer)));
        Assert.Equal(3, await proxy.CountAsync(() => history.GetReceiptAsync(data.Manager, data.FeePayment, default)));
    }

    private sealed record Payments(
        Guid Payer, Guid OtherPayer, Guid Dietitian, Guid Manager, Guid OtherManager, Guid Deposit, Guid OtherDeposit, Guid FeePayment);

    private sealed class Local(int port, string password)
    {
        public int Port => port;

        public static Local? TryCreate()
        {
            var password = Environment.GetEnvironmentVariable("NFR002_DISPOSABLE_PG_PASSWORD");
            return int.TryParse(Environment.GetEnvironmentVariable("NFR002_DISPOSABLE_PG_PORT"), out var port) && !string.IsNullOrEmpty(password)
                ? new Local(port, password)
                : null;
        }

        public NpgsqlConnectionStringBuilder Login(string name, int? through = null, int maxPoolSize = 10) => new()
        {
            Host = "127.0.0.1", Port = through ?? port, Database = "nfr002_disposable", Username = name, Password = password, MaxPoolSize = maxPoolSize,
        };

        private static IConfiguration Settings(string name, NpgsqlConnectionStringBuilder value) => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:" + name] = value.ConnectionString }).Build();

        public NpgsqlUserDatabase User(string login = "smartnutrition_api", int? port = null, int maxPoolSize = 10) =>
            new(Settings(NpgsqlUserDatabase.ConnectionStringName, Login(login, port, maxPoolSize)));

        public NpgsqlTrustedDatabase Trusted(int through) =>
            new(Settings(NpgsqlTrustedDatabase.ConnectionStringName, Login("smartnutrition_trusted", through, 1)));

        public async Task ExecuteAsync(string sql) => await ScalarAsync(sql);

        public async Task<object?> ScalarAsync(string sql)
        {
            await using var source = NpgsqlDataSourceGuard.Create(Login("postgres"));
            await using var command = source.CreateCommand(sql);
            return await command.ExecuteScalarAsync();
        }

        public async Task<Guid> AddUserAsync(string role = "User", string name = "Synthetic")
        {
            var id = Guid.NewGuid();
            await SeedAsync(db => db.Users.Add(new User { UserID = id, FullName = name, Email = $"{id:N}@example.test", Role = role, CreatedAt = SuspendedAt }));
            return id;
        }

        public Task SuspendAsync(Guid user, Guid admin) => ExecuteAsync(
            $"UPDATE \"Users\" SET \"AccountStatus\" = 'Suspended', \"SuspendedAt\" = '2026-12-20 08:30:00+00', \"SuspendedByUserID\" = '{admin}' WHERE \"UserID\" = '{user}'");

        // As the owner of this throwaway database, with triggers and foreign keys off: only reading is under test.
        public async Task SeedAsync(Action<ApplicationDbContext> add)
        {
            await using var source = NpgsqlDataSourceGuard.Create(Login("postgres"));
            await using var connection = await source.OpenConnectionAsync();
            await using (var command = new NpgsqlCommand("SET session_replication_role = replica", connection))
            {
                await command.ExecuteNonQueryAsync();
            }

            await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection).Options);
            add(db);
            await db.SaveChangesAsync();
        }

        public async Task<Payments> AddPaymentsAsync()
        {
            var payer = await AddUserAsync(name: "Payer");
            var otherPayer = await AddUserAsync(name: "Other payer");
            var dietitian = await AddUserAsync("Dietitian", "Dietitian");
            var otherDietitian = await AddUserAsync("Dietitian", "Other dietitian");
            var manager = await AddUserAsync("ClinicAdmin", "Manager");
            var otherManager = await AddUserAsync("ClinicAdmin", "Other manager");
            var (clinic, otherClinic, fee) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var (deposit, otherDeposit, feePayment) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var month = new DateOnly(2026, 12, 1);
            await SeedAsync(db =>
            {
                db.Clinics.AddRange(
                    new Clinic { ClinicID = clinic, ClinicName = "Clinic A", ManagerUserID = manager, BillingStartMonth = month },
                    new Clinic { ClinicID = otherClinic, ClinicName = "Clinic B", ManagerUserID = otherManager, BillingStartMonth = month });
                db.ClinicPlatformFees.Add(new ClinicPlatformFee
                {
                    FeeID = fee, ClinicID = clinic, PeriodStart = month, PeriodEnd = new DateOnly(2026, 12, 31), Amount = 25m, Currency = "USD",
                    Status = "Paid", PaymentID = feePayment, ScheduleID = Guid.NewGuid(), DueDate = new DateOnly(2026, 12, 10),
                    CreatedAt = SuspendedAt, UpdatedAt = SuspendedAt, PaidAt = SuspendedAt, PaidByUserID = manager,
                });
                foreach (var (payment, client, professional, place, day) in new[] { (deposit, payer, dietitian, clinic, 1), (otherDeposit, otherPayer, otherDietitian, otherClinic, 2) })
                {
                    var appointment = Guid.NewGuid();
                    db.Appointments.Add(new Appointment
                    {
                        AppointmentID = appointment, UserID = client, DietitianID = professional, StartsAt = SuspendedAt.AddDays(day), EndsAt = SuspendedAt.AddDays(day).AddHours(1),
                        Mode = "Online", Status = "Booked", ConsultationPriceSnapshot = 60m, ConsultationCurrency = "USD", RequiredDepositAmount = 30m,
                        CreatedAt = SuspendedAt, ClinicID = place, ClinicAttribution = "Booking",
                    });
                    db.Payments.Add(new Payment
                    {
                        PaymentID = payment, UserID = client, AppointmentID = appointment, Amount = 30m, Currency = "USD", Method = "Card", Purpose = "AppointmentDeposit",
                        Provider = "Simulated", ProviderReference = $"sim-{payment:N}", Status = "Succeeded", CreatedAt = SuspendedAt, VerifiedAt = SuspendedAt,
                    });
                }

            });
            // Separately: the fee and its payment point at each other, which EF cannot save in one step.
            await SeedAsync(db => db.Payments.Add(new Payment
            {
                PaymentID = feePayment, UserID = manager, ClinicID = clinic, ClinicPlatformFeeID = fee, Amount = 25m, Currency = "USD", Method = "Card",
                Purpose = "ClinicPlatformFee", Provider = "Simulated", ProviderReference = $"sim-{feePayment:N}", Status = "Succeeded",
                CreatedAt = SuspendedAt.AddMinutes(5), VerifiedAt = SuspendedAt.AddMinutes(5),
            }));
            return new Payments(payer, otherPayer, dietitian, manager, otherManager, deposit, otherDeposit, feePayment);
        }
    }

    /// <summary>Passes bytes to the local server and counts trips: a message sent after the server last answered.</summary>
    private sealed class TripCounter : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly int _target;
        private int _trips;
        private int _frozen = -1;

        public TripCounter(int target)
        {
            _target = target;
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>Ends the count here, for example before a rollback that is not part of what is measured.</summary>
        public void Freeze() => _frozen = Volatile.Read(ref _trips);

        public async Task<int> CountAsync(Func<Task> action)
        {
            _frozen = -1;
            var before = Volatile.Read(ref _trips);
            await action();
            return (_frozen >= 0 ? _frozen : Volatile.Read(ref _trips)) - before;
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    var server = new TcpClient();
                    await server.ConnectAsync(IPAddress.Loopback, _target);
                    client.NoDelay = server.NoDelay = true;
                    var answered = new StrongBox { Value = 1 };
                    _ = PumpAsync(client, server, () =>
                    {
                        if (Interlocked.Exchange(ref answered.Value, 0) == 1) Interlocked.Increment(ref _trips);
                    });
                    _ = PumpAsync(server, client, () => Interlocked.Exchange(ref answered.Value, 1));
                }
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
                // Stopped.
            }
        }

        private static async Task PumpAsync(TcpClient from, TcpClient to, Action seen)
        {
            var buffer = new byte[65536];
            try
            {
                int read;
                while ((read = await from.GetStream().ReadAsync(buffer)) > 0)
                {
                    seen();
                    await to.GetStream().WriteAsync(buffer.AsMemory(0, read));
                }
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // Closed by the other side.
            }

            from.Close();
            to.Close();
        }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            return ValueTask.CompletedTask;
        }

        private sealed class StrongBox
        {
            public int Value;
        }
    }
}
