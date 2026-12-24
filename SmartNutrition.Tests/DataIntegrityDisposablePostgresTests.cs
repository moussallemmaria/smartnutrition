using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Models.Tracking;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using SmartNutrition.Tracking;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// NFR-006 (approved 2026-12-24): two simultaneous sessions against a disposable local PostgreSQL 17 with synthetic
/// users, through the real <c>smartnutrition_api</c> login, session set-up and row-level security. Opt-in: runs only
/// when NFR006_DISPOSABLE_PG_PORT and NFR006_DISPOSABLE_PG_PASSWORD are set; otherwise every test returns at once.
/// The services' in-process locks are bypassed, as if each session belonged to another copy of the API.
/// Both sessions wait for each other just before saving. With <c>withLock: false</c> the database lock is
/// suppressed, which shows that the check detects the gap.
/// </summary>
public partial class DataIntegrityDisposablePostgresTests
{
    private const int Repeats = 20;
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Water_completed_twice_is_one_linked_log(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < (withLock ? Repeats : 1); i++)
        {
            var user = await w.AddUserAsync();
            var day = (await w.Plans(user).GenerateAsync(user, 3, default)).Value!.Days[0];
            var glass = day.Water!.Intakes[0].ScheduledWaterId;
            Task<MealPlanResult<Models.Planning.WaterIntakeStatusResponse>> Set(Pair? pair, string status) =>
                Core<Models.Planning.WaterIntakeStatusResponse>(w.Plans(user, pair), "SetWaterIntakeStatusCoreAsync", user, day.PlanDayId, glass, status);

            var pair = new Pair(withLock);
            var results = await Task.WhenAll(Set(pair, "Completed"), Set(pair, "Completed"));

            Assert.All(results, result => Assert.Equal(MealPlanOutcome.Success, result.Outcome));
            Assert.Equal(withLock ? 1 : 2, await w.CountAsync("WaterLogs", user));
            Assert.Equal(1, await w.CountAsync("WaterLogs", user, "AND \"WaterLogID\" IN (SELECT \"WaterLogID\" FROM \"ScheduledWaterIntakes\")"));
            Assert.Equal(!withLock, pair.Met);

            Assert.Equal(MealPlanOutcome.Success, (await Set(null, "Planned")).Outcome);
            Assert.Equal(withLock ? 0 : 1, await w.CountAsync("WaterLogs", user));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Steps_synced_twice_are_one_row(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < (withLock ? Repeats : 1); i++)
        {
            var user = await w.AddUserAsync();
            var pair = new Pair(withLock);
            var results = await Task.WhenAll(new[] { 1000, 1500 }.Select(steps =>
                new ActivityTrackingService(w.Database(pair), new FixedTimeProvider(Now)).SyncAsync(
                    user,
                    new ActivityTrackingSyncRequest { ActivityDate = World.Today, Steps = steps, Source = "Phone" },
                    default)));

            Assert.All(results, result => Assert.Equal(ActivityTrackingOutcome.Success, result.Outcome));
            Assert.Equal(withLock ? 1 : 2, await w.CountAsync("ActivityLogs", user));
            var total = await w.ScalarAsync<long>($"SELECT sum(\"Steps\") FROM \"ActivityLogs\" WHERE \"UserID\" = '{user}'");
            Assert.Equal(!withLock, total == 2500);
            Assert.True(!withLock || total is 1000 or 1500);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task First_plan_generated_twice_is_one_active_plan(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < (withLock ? Repeats : 1); i++)
        {
            var user = await w.AddUserAsync();
            var pair = new Pair(withLock);
            var results = await Task.WhenAll(
                w.Plans(user, pair).GenerateAsync(user, 3, default),
                w.Plans(user, pair).GenerateAsync(user, 3, default));

            Assert.Equal(withLock ? 1 : 2, results.Count(result => result.Outcome == MealPlanOutcome.Success));
            Assert.Equal(withLock ? 1 : 0, results.Count(result => result.Outcome == MealPlanOutcome.Conflict));
            Assert.Equal(withLock ? 1 : 2, await w.CountAsync("MealPlans", user, "AND \"Status\" = 'Active'"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Next_plan_generated_twice_is_one_active_plan(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var later = Now.AddDays(4);
        for (var i = 0; i < (withLock ? Repeats : 1); i++)
        {
            var user = await w.AddUserAsync();
            Assert.Equal(MealPlanOutcome.Success, (await w.Plans(user).GenerateAsync(user, 3, default)).Outcome);
            var adaptive = w.Adaptive(later);
            Assert.Equal(MealPlanOutcome.Success, (await adaptive.AnswerAsync(user, AdaptiveMealPlanQuestions.PeriodDays, "3", default)).Outcome);
            Assert.Equal(MealPlanOutcome.Success, (await adaptive.AnswerAsync(user, AdaptiveMealPlanQuestions.KeepMealPattern, "yes", default)).Outcome);
            Assert.Equal(MealPlanOutcome.Success, (await adaptive.CompleteQuestionnaireAsync(user, default)).Outcome);

            var pair = new Pair(withLock);
            var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
                Core<Models.Planning.AdaptiveMealPlanResponse>(w.Adaptive(later, pair), "GenerateNextCoreAsync", user)));

            Assert.Equal(withLock ? 1 : 2, results.Count(result => result.Outcome == MealPlanOutcome.Success));
            Assert.Equal(withLock ? 1 : 2, await w.CountAsync("MealPlans", user, "AND \"Status\" = 'Active'"));
            Assert.Equal(1, await w.CountAsync("PlanQuestionnaires", user, "AND \"ResultingPlanID\" IS NOT NULL"));
        }
    }

    [Fact]
    public async Task Two_users_do_not_wait_for_each_other()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var (a, b) = (await w.AddUserAsync(), await w.AddUserAsync());
        var pair = new Pair(withLock: true);

        var results = await Task.WhenAll(
            w.Plans(a, pair).GenerateAsync(a, 3, default),
            w.Plans(b, pair).GenerateAsync(b, 3, default));

        Assert.All(results, result => Assert.Equal(MealPlanOutcome.Success, result.Outcome));
        Assert.True(pair.Met); // both held their own lock at the same time
    }

    [Fact]
    public async Task Two_different_meal_choices_leave_one_log_that_matches_the_slot()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < Repeats; i++)
        {
            var user = await w.AddUserAsync();
            var slot = (await w.Plans(user).GenerateAsync(user, 3, default)).Value!.Days[0].Slots[0];
            var pair = new Pair(withLock: true);
            var results = await Task.WhenAll(new[] { 0, 1 }.Select(option =>
                Core<Models.Planning.SelectMealResponse>(w.Plans(user, pair), "SelectCoreAsync", user, slot.SlotId, slot.Options[option].MealId)));

            Assert.True(pair.Met);
            Assert.All(results, result => Assert.Equal(MealPlanOutcome.Success, result.Outcome));
            Assert.Equal(1, await w.CountAsync("FoodLogs", user));
            Assert.Equal(1, await w.CountAsync("FoodLogs", user,
                $"AND \"MealID\" = (SELECT \"SelectedMealID\" FROM \"MealSlots\" WHERE \"SlotID\" = '{slot.SlotId}')"));
        }
    }

    [Fact]
    public async Task The_free_meal_change_is_used_once()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < Repeats; i++)
        {
            var user = await w.AddUserAsync();
            var slots = (await w.Plans(user).GenerateAsync(user, 3, default)).Value!.Days[0].Slots;
            var pair = new Pair(withLock: true);
            var results = await Task.WhenAll(new[] { 0, 1 }.Select(index =>
                Core<Models.Planning.SelectMealResponse>(w.Plans(user, pair), "ReplaceOptionsCoreAsync", user, slots[index].SlotId)));

            Assert.True(pair.Met);
            Assert.Single(results, result => result.Outcome == MealPlanOutcome.Success);
            Assert.Single(results, result => result.Outcome == MealPlanOutcome.SubscriptionRequired);
            Assert.Equal(1, await w.CountAsync("MealChanges", user));
        }
    }

    [Fact]
    public async Task A_failure_after_saving_and_before_commit_changes_nothing()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var user = await w.AddUserAsync();
        var fail = new Pair(withLock: true) { FailAfterSave = true };
        async Task Fails(Func<Task> write) =>
            Assert.Equal(Pair.FailureMessage, (await Assert.ThrowsAsync<InvalidOperationException>(write)).Message);

        await Fails(() => w.Plans(user, fail).GenerateAsync(user, 3, default));
        Assert.Equal(0, await w.CountAsync("MealPlans", user));

        await Fails(() => new ActivityTrackingService(w.Database(fail), new FixedTimeProvider(Now)).SyncAsync(
            user, new ActivityTrackingSyncRequest { ActivityDate = World.Today, Steps = 1000, Source = "Phone" }, default));
        Assert.Equal(0, await w.CountAsync("ActivityLogs", user));

        var day = (await w.Plans(user).GenerateAsync(user, 3, default)).Value!.Days[0];
        await Fails(() => w.Plans(user, fail).SetWaterIntakeStatusAsync(
            user, day.PlanDayId, day.Water!.Intakes[0].ScheduledWaterId, "Completed", default));
        Assert.Equal(0, await w.CountAsync("WaterLogs", user));

        await Fails(() => w.Plans(user, fail).SelectAsync(user, day.Slots[0].SlotId, day.Slots[0].Options[0].MealId, default));
        Assert.Equal(0, await w.CountAsync("FoodLogs", user));
        Assert.Equal(0L, await w.ScalarAsync<long>(
            "SELECT (SELECT count(*) FROM \"ScheduledWaterIntakes\" WHERE \"Status\" = 'Completed' AND \"PlanDayID\" = '" + day.PlanDayId + "')"
            + $" + (SELECT count(*) FROM \"MealSlots\" WHERE \"SelectedMealID\" IS NOT NULL AND \"SlotID\" = '{day.Slots[0].SlotId}')"));
    }

    [Fact]
    public async Task Invalid_orphan_and_wrong_owner_rows_are_refused()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var (owner, other) = (await w.AddUserAsync(), await w.AddUserAsync());
        var slot = (await w.Plans(owner).GenerateAsync(owner, 3, default)).Value!.Days[0].Slots[0].SlotId;
        string Water(Guid user, int amount) =>
            $"INSERT INTO \"WaterLogs\" (\"WaterLogID\", \"UserID\", \"ConsumedAt\", \"AmountMl\") VALUES (gen_random_uuid(), '{user}', now(), {amount})";

        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => w.ExecuteAsync(Water(owner, 0)))).SqlState);
        Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => w.ExecuteAsync(Water(Guid.NewGuid(), 200)))).SqlState);
        var wrongOwner = await Assert.ThrowsAsync<PostgresException>(() => w.ExecuteAsync(
            "INSERT INTO \"FoodLogs\" (\"FoodLogID\", \"UserID\", \"MealSlotID\", \"MealID\", \"QuantityGrams\", \"Source\", \"ConfirmedByUser\", \"ConsumedAt\") "
            + $"SELECT gen_random_uuid(), '{other}', '{slot}', \"MealID\", 100, 'Plan', true, now() FROM \"Meals\" LIMIT 1"));
        Assert.Equal("food_log_slot_must_belong_to_log_owner", wrongOwner.MessageText);
    }

    /// <summary>Calls the method behind the in-process lock, as another copy of the API would reach it.</summary>
    private static async Task<MealPlanResult<T>> Core<T>(object service, string method, params object[] arguments)
        where T : class =>
        await (Task<MealPlanResult<T>>)service.GetType()
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(service, [.. arguments, CancellationToken.None])!;

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Two sessions meet before their first save. A session that is alone goes on after a short wait.</summary>
    private sealed class Pair(bool withLock) : SaveChangesInterceptor
    {
        public const string FailureMessage = "NFR-006 forced failure before commit";
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentDictionary<Guid, bool> _arrived = new();

        public bool WithLock => withLock;
        public bool FailAfterSave { get; init; }

        /// <summary>Meet at the first command containing one of these texts instead of at the first save.</summary>
        public string[] MeetAt { get; init; } = [];

        /// <summary>After meeting, the session taking a row lock lets the other one go first by this much.</summary>
        public TimeSpan RowLockDelay { get; init; }
        public bool Met => _both.Task.IsCompleted;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!FailAfterSave && MeetAt.Length == 0 && eventData.Context!.ChangeTracker.HasChanges())
            {
                await ArriveAsync(eventData.Context, cancellationToken);
            }

            return result;
        }

        /// <summary>Counts each session once, however often it saves.</summary>
        public async Task ArriveAsync(DbContext session, CancellationToken cancellationToken)
        {
            if (_arrived.TryAdd(session.ContextId.InstanceId, true) && _arrived.Count == 2) _both.TrySetResult();
            // At a command both always arrive; at a save the other may be waiting for this one's lock.
            await Task.WhenAny(_both.Task, Task.Delay(MeetAt.Length > 0 ? 5000 : 400, cancellationToken));
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            FailAfterSave && result > 0 ? throw new InvalidOperationException(FailureMessage) : ValueTask.FromResult(result);
    }

    /// <summary>The meeting point at a command, and the switch that leaves out the application's own locks.</summary>
    private sealed class PairCommands(Pair pair) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            bool Has(string text) => command.CommandText.Contains(text, StringComparison.Ordinal);
            if (pair.MeetAt.Any(Has))
            {
                await pair.ArriveAsync(eventData.Context!, cancellationToken);
                if (Has("FOR UPDATE")) await Task.Delay(pair.RowLockDelay, cancellationToken);
            }

            return !pair.WithLock && (Has("pg_advisory_xact_lock") || Has("FOR UPDATE"))
                ? InterceptionResult<int>.SuppressWithResult(0)
                : result;
        }
    }

    private sealed class World : IAsyncDisposable
    {
        private readonly NpgsqlDataSource _owner;
        private readonly NpgsqlUserDatabase _user;
        private readonly NpgsqlTrustedDatabase _trusted;

        private World(NpgsqlDataSource owner, NpgsqlUserDatabase user, NpgsqlTrustedDatabase trusted) =>
            (_owner, _user, _trusted) = (owner, user, trusted);

        public static string Today { get; } =
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, TimeZoneInfo.FindSystemTimeZoneById("Asia/Beirut")).DateTime).ToString("yyyy-MM-dd");

        public static World? TryCreate()
        {
            var password = Environment.GetEnvironmentVariable("NFR006_DISPOSABLE_PG_PASSWORD");
            if (!int.TryParse(Environment.GetEnvironmentVariable("NFR006_DISPOSABLE_PG_PORT"), out var port) || string.IsNullOrEmpty(password))
            {
                return null;
            }

            NpgsqlConnectionStringBuilder Login(string name) => new()
            {
                Host = "127.0.0.1", Port = port, Database = "nfr006_disposable", Username = name, Password = password
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:" + NpgsqlUserDatabase.ConnectionStringName] = Login("smartnutrition_api").ConnectionString,
                ["ConnectionStrings:" + NpgsqlTrustedDatabase.ConnectionStringName] = Login("smartnutrition_trusted").ConnectionString
            }).Build();
            return new World(NpgsqlDataSourceGuard.Create(Login("postgres")), new NpgsqlUserDatabase(configuration), new NpgsqlTrustedDatabase(configuration));
        }

        public IUserDatabase Database(Pair? pair = null) => pair is null ? _user : new PairedDatabase(_user, pair);

        public ITrustedDatabase Trusted(Pair? pair = null) => pair is null ? _trusted : new PairedTrustedDatabase(_trusted, pair);

        public MealPlanService Plans(Guid _, Pair? pair = null) => Plans(Database(pair), new FixedTimeProvider(Now));

        public AdaptiveMealPlanService Adaptive(DateTimeOffset now, Pair? pair = null)
        {
            var (database, clock) = (Database(pair), new FixedTimeProvider(now));
            return new AdaptiveMealPlanService(
                database, new NutritionAssessmentService(database, clock, new NutritionCalculator()), Plans(database, clock), clock, PassthroughPlanAccessLoader.Instance);
        }

        private static MealPlanService Plans(IUserDatabase database, TimeProvider clock) =>
            new(database, new NutritionAssessmentService(database, clock, new NutritionCalculator()), clock, PassthroughPlanAccessLoader.Instance);

        public async Task<Guid> AddUserAsync()
        {
            var user = Guid.NewGuid();
            await ExecuteAsync(
                $"INSERT INTO auth.users (id, email) VALUES ('{user}', '{user:N}@example.test'); "
                + "INSERT INTO \"Users\" (\"UserID\", \"FullName\", \"Email\", \"Role\", \"CreatedAt\") "
                + $"VALUES ('{user}', 'NFR006 Synthetic', '{user:N}@example.test', 'User', now())");
            var saved = await new ProfileService(_user, new FixedTimeProvider(Now)).SaveAsync(user, null, new ProfileRequest
            {
                FullName = "NFR006 Synthetic",
                DateOfBirth = new DateOnly(1996, 5, 1),
                Gender = "Female",
                HeightCm = 165m,
                WeightKg = 65m,
                ActivityLevel = "ModeratelyActive",
                WorkoutType = "Mixed",
                Goal = "LoseWeight",
                PreferredMealsPerDay = 3,
                TimeZone = "Asia/Beirut",
                AllergenIds = [],
                DietaryPreferenceIds = [],
                CuisineIds = [],
                FoodDislikes = [],
                MedicalConditions = [],
            }, default);
            Assert.Equal(ProfileOutcome.Success, saved.Outcome);
            var assessed = await new NutritionAssessmentService(_user, new FixedTimeProvider(Now), new NutritionCalculator())
                .CalculateAndPersistAsync(user, default);
            Assert.Equal(NutritionAssessmentOutcome.Success, assessed.Outcome);
            return user;
        }

        public Task<long> CountAsync(string table, Guid user, string and = "") =>
            ScalarAsync<long>($"SELECT count(*) FROM \"{table}\" WHERE \"UserID\" = '{user}' {and}");

        public async Task<T> ScalarAsync<T>(string sql)
        {
            await using var command = _owner.CreateCommand(sql);
            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async Task ExecuteAsync(string sql)
        {
            await using var command = _owner.CreateCommand(sql);
            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await _user.DisposeAsync();
            await _trusted.DisposeAsync();
            await _owner.DisposeAsync();
        }
    }

    /// <summary>The real session (login, role, claims, transaction) with the test's interceptors added.</summary>
    private sealed class PairedDatabase(NpgsqlUserDatabase inner, Pair pair) : IUserDatabase
    {
        public bool IsConfigured => true;

        public async Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            await PairedAsync(await inner.BeginAsync(userId, cancellationToken), pair, cancellationToken);

        internal static async Task<UserDatabaseScope> PairedAsync(UserDatabaseScope scope, Pair pair, CancellationToken cancellationToken)
        {
            var real = scope.Db.Database;
            var connection = (NpgsqlConnection)real.GetDbConnection();
            var transaction = (NpgsqlTransaction)real.CurrentTransaction!.GetDbTransaction();
            var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(connection).AddInterceptors(pair, new PairCommands(pair)).Options);
            await db.Database.UseTransactionAsync(transaction, cancellationToken);
            return UserDatabaseScope.ForNpgsql(connection, transaction, db);
        }
    }

    private sealed class PairedTrustedDatabase(NpgsqlTrustedDatabase inner, Pair pair) : ITrustedDatabase
    {
        public bool IsConfigured => true;

        public async Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            await PairedDatabase.PairedAsync(await inner.BeginAsync(cancellationToken), pair, cancellationToken);
    }
}
