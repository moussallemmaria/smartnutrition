using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Dietitians;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>NFR-002: the start-up warm-up reads as nobody, changes nothing and never stops the API. No network.</summary>
public class StartupWarmUpTests
{
    [Fact]
    public async Task It_prepares_keys_connections_and_screens_as_a_user_that_does_not_exist()
    {
        var database = new Database();
        var keysRead = 0;

        Assert.Equal(0, await Create(database, () => keysRead++).RunOnceAsync(default));

        Assert.Equal(1, keysRead);
        Assert.Equal(StartupWarmUp.Connections + 3, database.Users.Count);
        Assert.All(database.Users, user => Assert.Equal(Guid.Empty, user));
        Assert.Equal(0, database.Saves);
    }

    [Fact]
    public async Task A_failing_database_or_key_server_is_only_counted()
    {
        var database = new Database { Fails = true };
        var warmUp = Create(database, () => throw new HttpRequestException("offline"));
        Assert.Equal(5, await warmUp.RunOnceAsync(default));
    }

    [Fact]
    public async Task Without_a_database_only_the_keys_are_read()
    {
        var database = new Database { IsConfigured = false };
        Assert.Equal(0, await Create(database, () => { }).RunOnceAsync(default));
        Assert.Empty(database.Users);
    }

    private static StartupWarmUp Create(Database database, Action readKeys)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IUserDatabase>(database);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPlanAccessLoader>(PassthroughPlanAccessLoader.Instance);
        services.AddSingleton<IDietitianNameSource>(new PostgresDietitianNameSource(NullLogger<PostgresDietitianNameSource>.Instance));
        services.AddScoped<DietitianDirectoryService>();
        services.AddScoped<DietitianBrowseService>();
        services.AddScoped<ProgressAnalyticsService>();
        services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            options.TokenValidationParameters.IssuerSigningKeyResolver = (_, _, _, _) =>
            {
                readKeys();
                return [];
            });
        var provider = services.BuildServiceProvider();
        return new StartupWarmUp(
            provider.GetRequiredService<IServiceScopeFactory>(),
            database,
            provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>(),
            NullLogger<StartupWarmUp>.Instance);
    }

    private sealed class Database : IUserDatabase
    {
        private readonly DbContextOptions<ApplicationDbContext> _options =
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;

        private int _saves;

        public System.Collections.Concurrent.ConcurrentBag<Guid> Users { get; } = [];
        public int Saves => _saves;
        public bool Fails { get; init; }
        public bool IsConfigured { get; init; } = true;

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            if (Fails)
            {
                throw new UserDatabaseUnavailableException("offline");
            }

            Users.Add(userId);
            var db = new ApplicationDbContext(_options);
            db.SavingChanges += (_, _) => Interlocked.Increment(ref _saves);
            return Task.FromResult(UserDatabaseScope.ForTests(db));
        }
    }
}
