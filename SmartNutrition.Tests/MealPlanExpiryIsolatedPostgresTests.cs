using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-082 PostgreSQL verification (approved 2026-12-22) on the isolated project only, with two disposable Auth users
/// created by the owner. Opt-in: runs only when FR082_ISOLATED_PG=1 and FR082_PG_ROLLBACK_USER /
/// FR082_PG_CONCURRENCY_USER hold the Auth user IDs; otherwise each test returns at once. The real services run on the
/// restricted login with the user's claims (row-level security), as in production; set-up and clean-up use the
/// trusted login. A user that already has a Users row is refused, so no pre-existing account is touched. All
/// application rows of the disposable user are removed afterwards, and the clean-up is verified.
/// </summary>
[Collection("Fr082IsolatedPostgres")]
public class MealPlanExpiryIsolatedPostgresTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow;

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task FR082_pg_failure_after_expiry_rolls_back_the_expiry_and_the_new_assessment()
    {
        await using var w = await World.CreateAsync("FR082_PG_ROLLBACK_USER");
        if (w is null) return;
        var planId = await w.PrepareQualifyingGoalChangeAsync();

        var interceptor = new FailAfterExpiry();
        var failing = new NutritionAssessmentService(w.Scoped(interceptor), new FixedTimeProvider(T0.AddMinutes(2)), new NutritionCalculator());
        var error = await Assert.ThrowsAnyAsync<Exception>(() => failing.CalculateAndPersistAsync(w.UserId, CancellationToken.None));

        Assert.Contains(FailAfterExpiry.Message, error.ToString());
        Assert.Equal(1, interceptor.ExpiryRowsUpdated); // the expiry ran inside the transaction, then the failure
        var plan = await w.PlanAsync(planId);
        Assert.Equal(("Active", false, false, false), (plan.Status, plan.ExpiredAt, plan.ExpiredOn, plan.ExpiredBy));
        Assert.Equal(1L, await w.ScalarAsync<long>($"SELECT count(*) FROM \"NutritionAssessments\" WHERE \"UserID\" = '{w.UserId}'"));
    }

    [Fact]
    public async Task FR082_pg_two_concurrent_recalculations_expire_the_plan_exactly_once()
    {
        await using var w = await World.CreateAsync("FR082_PG_CONCURRENCY_USER");
        if (w is null) return;
        var planId = await w.PrepareQualifyingGoalChangeAsync();

        // Both transactions read the plan as Active, then meet just before the expiry UPDATE and send it together.
        using var barrier = new Barrier(2);
        var a = new NutritionAssessmentService(w.Scoped(new MeetBeforeExpiry(barrier)), new FixedTimeProvider(T0.AddMinutes(2)), new NutritionCalculator());
        var b = new NutritionAssessmentService(w.Scoped(new MeetBeforeExpiry(barrier)), new FixedTimeProvider(T0.AddMinutes(2).AddSeconds(1)), new NutritionCalculator());

        var results = await Task.WhenAll(
            Task.Run(() => a.CalculateAndPersistAsync(w.UserId, CancellationToken.None)),
            Task.Run(() => b.CalculateAndPersistAsync(w.UserId, CancellationToken.None)));

        Assert.All(results, result => Assert.Equal(NutritionAssessmentOutcome.Success, result.Outcome));
        var notices = results.Where(result => result.Value!.ExpiredPlan is not null).ToList();
        Assert.Single(notices);
        Assert.Equal(planId, notices[0].Value!.ExpiredPlan!.PlanId);
        var plan = await w.PlanAsync(planId);
        Assert.Equal(("Expired", true, true, true), (plan.Status, plan.ExpiredAt, plan.ExpiredOn, plan.ExpiredBy));
        Assert.Equal(notices[0].Value!.AssessmentId.ToString(), await w.ScalarAsync<string>(
            $"SELECT \"ExpiredByAssessmentID\"::text FROM \"MealPlans\" WHERE \"PlanID\" = '{planId}'"));
        Assert.Equal(3L, await w.ScalarAsync<long>($"SELECT count(*) FROM \"NutritionAssessments\" WHERE \"UserID\" = '{w.UserId}'"));
        Assert.Equal(1L, await w.ScalarAsync<long>($"SELECT count(*) FROM \"MealPlans\" WHERE \"UserID\" = '{w.UserId}'"));
    }

    private sealed class FailAfterExpiry : DbCommandInterceptor
    {
        public const string Message = "FR-082 forced failure after the plan expiry, before commit";
        public int ExpiryRowsUpdated { get; private set; } = -1;

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (IsExpiryUpdate(command)) ExpiryRowsUpdated = result;
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) =>
            ExpiryRowsUpdated >= 0 ? throw new InvalidOperationException(Message) : ValueTask.FromResult(result);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ExpiryRowsUpdated >= 0 ? throw new InvalidOperationException(Message) : ValueTask.FromResult(result);
    }

    private sealed class MeetBeforeExpiry(Barrier barrier) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (IsExpiryUpdate(command) && !barrier.SignalAndWait(TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException("The two recalculations did not reach the expiry together.");
            }

            return ValueTask.FromResult(result);
        }
    }

    private static bool IsExpiryUpdate(DbCommand command) =>
        command.CommandText.Contains("UPDATE", StringComparison.Ordinal)
        && command.CommandText.Contains("\"MealPlans\"", StringComparison.Ordinal)
        && command.CommandText.Contains("\"ExpiredAt\"", StringComparison.Ordinal);

    private sealed class World : IAsyncDisposable
    {
        private readonly NpgsqlDataSource _trusted;
        private readonly NpgsqlDataSource _user;

        private World(Guid userId, NpgsqlDataSource trusted, NpgsqlDataSource user)
        {
            UserId = userId;
            _trusted = trusted;
            _user = user;
        }

        public Guid UserId { get; }

        public static async Task<World?> CreateAsync(string userVariable)
        {
            if (Environment.GetEnvironmentVariable("FR082_ISOLATED_PG") != "1"
                || !Guid.TryParse(Environment.GetEnvironmentVariable(userVariable), out var userId))
            {
                return null;
            }

            var configuration = new ConfigurationBuilder().AddJsonFile(FindIsolatedSettings(), optional: false).Build();
            NpgsqlDataSource Source(string name)
            {
                var value = TestDatabaseTargetGuard.Validate(configuration.GetConnectionString(name), "appsettings.Fr060Isolated.json " + name);
                var builder = new NpgsqlConnectionStringBuilder(value);
                if (!(builder.Host ?? string.Empty).EndsWith(".pooler.supabase.com", StringComparison.Ordinal)
                    || !(builder.Username ?? string.Empty).EndsWith("." + TestDatabaseTargetGuard.IsolatedProjectRef, StringComparison.Ordinal)
                    || value.Contains(TestDatabaseTargetGuard.ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
                {
                    throw new UnsafeTestDatabaseTargetException($"{name} is not the isolated project.");
                }

                return NpgsqlDataSourceGuard.Create(builder);
            }

            var trusted = Source("TrustedConnection");
            var user = Source(NpgsqlUserDatabase.ConnectionStringName);
            NpgsqlUserDatabase.EnsureRestrictedLogin(new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(NpgsqlUserDatabase.ConnectionStringName)).Username);
            var world = new World(userId, trusted, user);

            // Disposable only: refuse an Auth user that already has application data.
            if (await world.ScalarAsync<long>($"SELECT count(*) FROM \"Users\" WHERE \"UserID\" = '{userId}'") != 0)
            {
                await trusted.DisposeAsync();
                await user.DisposeAsync();
                throw new InvalidOperationException("The disposable Auth user already has a Users row; refusing to touch it.");
            }

            await world.ExecuteAsync(
                "INSERT INTO \"Users\" (\"UserID\", \"FullName\", \"Email\", \"Role\", \"CreatedAt\", \"AccountStatus\") "
                + $"VALUES ('{userId}', 'FR082 PG Test', 'fr082-pg-{userId:N}@example.test', 'User', now(), 'Active')");
            return world;
        }

        public IUserDatabase Scoped(IInterceptor? interceptor = null) => new ScopedDatabase(_user, interceptor);

        // Plan from the first assessment, then a recorded goal change (LoseWeight -> GainWeight) a minute later.
        public async Task<Guid> PrepareQualifyingGoalChangeAsync()
        {
            var saved = await new ProfileService(Scoped(), new FixedTimeProvider(T0)).SaveAsync(UserId, null, Request("LoseWeight"), CancellationToken.None);
            Assert.Equal(ProfileOutcome.Success, saved.Outcome);
            var assessments = new NutritionAssessmentService(Scoped(), new FixedTimeProvider(T0), new NutritionCalculator());
            Assert.Equal(NutritionAssessmentOutcome.Success, (await assessments.CalculateAndPersistAsync(UserId, CancellationToken.None)).Outcome);
            var plans = new MealPlanService(Scoped(), assessments, new FixedTimeProvider(T0), PassthroughPlanAccessLoader.Instance);
            var plan = await plans.GenerateAsync(UserId, 3, CancellationToken.None);
            Assert.True(plan.Outcome == MealPlanOutcome.Success, plan.Message);
            var changed = await new ProfileService(Scoped(), new FixedTimeProvider(T0.AddMinutes(1))).SaveAsync(UserId, null, Request("GainWeight"), CancellationToken.None);
            Assert.Equal(ProfileOutcome.Success, changed.Outcome);
            Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM \"GoalChanges\" WHERE \"UserID\" = '{UserId}'"));
            return plan.Value!.PlanId;
        }

        public async Task<(string Status, bool ExpiredAt, bool ExpiredOn, bool ExpiredBy)> PlanAsync(Guid planId)
        {
            await using var command = _trusted.CreateCommand(
                "SELECT \"Status\", \"ExpiredAt\" IS NOT NULL, \"ExpiredOn\" IS NOT NULL, \"ExpiredByAssessmentID\" IS NOT NULL "
                + $"FROM \"MealPlans\" WHERE \"PlanID\" = '{planId}'");
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            return (reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3));
        }

        public async Task<T> ScalarAsync<T>(string sql)
        {
            await using var command = _trusted.CreateCommand(sql);
            return (T)(await command.ExecuteScalarAsync())!;
        }

        private async Task ExecuteAsync(string sql)
        {
            await using var command = _trusted.CreateCommand(sql);
            await command.ExecuteNonQueryAsync();
        }

        // Removes every application row of the disposable user only, then verifies nothing is left.
        public async ValueTask DisposeAsync()
        {
            try
            {
                var user = $"'{UserId}'";
                var plans = $"SELECT \"PlanID\" FROM \"MealPlans\" WHERE \"UserID\" = {user}";
                var days = $"SELECT \"PlanDayID\" FROM \"PlanDays\" WHERE \"PlanID\" IN ({plans})";
                var slots = $"SELECT \"SlotID\" FROM \"MealSlots\" WHERE \"PlanDayID\" IN ({days})";
                await using var connection = await _trusted.OpenConnectionAsync();
                await using var transaction = await connection.BeginTransactionAsync();
                async Task Run(string sql)
                {
                    await using var command = new NpgsqlCommand(sql, connection, transaction);
                    await command.ExecuteNonQueryAsync();
                }

                await Run($"DELETE FROM \"ScheduledWaterIntakes\" WHERE \"PlanDayID\" IN ({days})");
                await Run($"DELETE FROM \"MealOptions\" WHERE \"SlotID\" IN ({slots})");
                await Run($"DELETE FROM \"RestaurantSlotOptions\" WHERE \"SlotID\" IN ({slots})");
                await Run($"DELETE FROM \"MealSlots\" WHERE \"PlanDayID\" IN ({days})");
                await Run($"DELETE FROM \"PlanDays\" WHERE \"PlanID\" IN ({plans})");
                await Run($"DELETE FROM \"MealPlans\" WHERE \"UserID\" = {user}");

                // Every other public table with a UserID column (several passes for foreign-key order), then Users.
                var tables = new List<string>();
                await using (var list = new NpgsqlCommand(
                    "SELECT table_name FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'UserID' "
                    + "AND table_name <> 'Users' AND table_name IN (SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE')",
                    connection,
                    transaction))
                await using (var reader = await list.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
                }

                for (var pass = 0; pass < 4; pass++)
                {
                    foreach (var table in tables)
                    {
                        await Run($"SAVEPOINT fr082_cleanup");
                        try
                        {
                            await Run($"DELETE FROM \"{table}\" WHERE \"UserID\" = {user}");
                            await Run($"RELEASE SAVEPOINT fr082_cleanup");
                        }
                        catch (PostgresException)
                        {
                            await Run($"ROLLBACK TO SAVEPOINT fr082_cleanup");
                        }
                    }
                }

                await Run($"DELETE FROM \"Users\" WHERE \"UserID\" = {user}");
                await transaction.CommitAsync();

                long left = 0;
                foreach (var table in tables.Append("Users"))
                {
                    await using var count = _trusted.CreateCommand($"SELECT count(*) FROM \"{table}\" WHERE \"UserID\" = {user}");
                    left += (long)(await count.ExecuteScalarAsync())!;
                }

                Console.WriteLine($"FR082 PG cleanup {UserId}: {left} application rows left");
                Assert.Equal(0, left);
            }
            finally
            {
                await _trusted.DisposeAsync();
                await _user.DisposeAsync();
            }
        }

        private static ProfileRequest Request(string goal) => new()
        {
            FullName = "FR082 PG Test",
            DateOfBirth = new DateOnly(1996, 5, 1),
            Gender = "Female",
            HeightCm = 165m,
            WeightKg = 65m,
            ActivityLevel = "ModeratelyActive",
            WorkoutType = "Mixed",
            Goal = goal,
            PreferredMealsPerDay = 3,
            TimeZone = "Asia/Beirut",
            AllergenIds = [],
            DietaryPreferenceIds = [],
            CuisineIds = [],
            FoodDislikes = [],
            MedicalConditions = [],
        };

        private static string FindIsolatedSettings()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "appsettings.Fr060Isolated.json");
                if (File.Exists(candidate)) return candidate;
            }

            throw new FileNotFoundException("appsettings.Fr060Isolated.json was not found.");
        }
    }

    // Same session set-up as NpgsqlUserDatabase.BeginAsync (restricted login, SET LOCAL ROLE authenticated, the
    // user's claims, then a check that RLS applies), with an optional test-only EF interceptor.
    private sealed class ScopedDatabase(NpgsqlDataSource source, IInterceptor? interceptor) : IUserDatabase
    {
        public bool IsConfigured => true;

        public async Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            var connection = await source.OpenConnectionAsync(cancellationToken);
            var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var role = new NpgsqlCommand("SET LOCAL ROLE authenticated", connection, transaction))
            {
                await role.ExecuteNonQueryAsync(cancellationToken);
            }

            var subject = userId.ToString("D");
            await using (var claims = new NpgsqlCommand(
                "SELECT set_config('request.jwt.claims', @claims, true), set_config('request.jwt.claim.sub', @sub, true), set_config('request.jwt.claim.role', 'authenticated', true)",
                connection,
                transaction))
            {
                claims.Parameters.AddWithValue("claims", JsonSerializer.Serialize(new { sub = subject, role = "authenticated" }));
                claims.Parameters.AddWithValue("sub", subject);
                await claims.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var check = new NpgsqlCommand(
                "SELECT auth.uid()::text = @sub AND current_user = 'authenticated' AND NOT (SELECT r.rolsuper OR r.rolbypassrls FROM pg_catalog.pg_roles r WHERE r.rolname = session_user)",
                connection,
                transaction))
            {
                check.Parameters.AddWithValue("sub", subject);
                Assert.True((bool)(await check.ExecuteScalarAsync(cancellationToken))!);
            }

            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection);
            if (interceptor is not null) options.AddInterceptors(interceptor);
            var db = new ApplicationDbContext(options.Options);
            await db.Database.UseTransactionAsync(transaction, cancellationToken);
            return UserDatabaseScope.ForNpgsql(connection, transaction, db);
        }
    }
}
