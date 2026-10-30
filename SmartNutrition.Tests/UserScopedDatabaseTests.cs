using Microsoft.Extensions.Configuration;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

public class UserScopedDatabaseTests
{
    private static readonly Guid UserId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");

    [Theory]
    [InlineData("postgres")]
    [InlineData("postgres.abcdefghijklmnop")]
    [InlineData("POSTGRES")]
    [InlineData("supabase_admin")]
    [InlineData("smartnutrition_trusted")]
    [InlineData("")]
    [InlineData(null)]
    public void Owner_logins_are_refused(string? username)
    {
        Assert.Throws<InvalidOperationException>(() => NpgsqlUserDatabase.EnsureRestrictedLogin(username));
    }

    [Theory]
    [InlineData("smartnutrition_api")]
    [InlineData("smartnutrition_api.abcdefghijklmnop")]
    public void Restricted_login_is_accepted(string username)
    {
        NpgsqlUserDatabase.EnsureRestrictedLogin(username);
    }

    [Fact]
    public void Owner_connection_string_fails_at_startup()
    {
        var configuration = Configuration("Host=db.example;Username=postgres;Password=not-a-real-secret");

        var exception = Assert.Throws<InvalidOperationException>(() => new NpgsqlUserDatabase(configuration));
        Assert.DoesNotContain("not-a-real-secret", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_connection_string_is_unavailable_without_a_database_call()
    {
        await using var database = new NpgsqlUserDatabase(new ConfigurationBuilder().Build());

        Assert.False(database.IsConfigured);
        await Assert.ThrowsAsync<UserDatabaseUnavailableException>(() =>
            database.BeginAsync(UserId, CancellationToken.None));
    }

    [Fact]
    public void Matching_session_passes()
    {
        NpgsqlUserDatabase.VerifySession(UserId, UserId, "authenticated", loginBypassesRls: false);
    }

    [Fact]
    public void Session_for_another_user_fails()
    {
        Assert.Throws<UserDatabaseUnavailableException>(() =>
            NpgsqlUserDatabase.VerifySession(UserId, Guid.NewGuid(), "authenticated", loginBypassesRls: false));
    }

    [Fact]
    public void Session_without_auth_uid_fails()
    {
        Assert.Throws<UserDatabaseUnavailableException>(() =>
            NpgsqlUserDatabase.VerifySession(UserId, null, "authenticated", loginBypassesRls: false));
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("smartnutrition_api")]
    [InlineData("service_role")]
    public void Session_not_running_as_authenticated_fails(string currentUser)
    {
        Assert.Throws<UserDatabaseUnavailableException>(() =>
            NpgsqlUserDatabase.VerifySession(UserId, UserId, currentUser, loginBypassesRls: false));
    }

    [Fact]
    public void Login_that_bypasses_rls_fails()
    {
        Assert.Throws<UserDatabaseUnavailableException>(() =>
            NpgsqlUserDatabase.VerifySession(UserId, UserId, "authenticated", loginBypassesRls: true));
    }

    private static IConfiguration Configuration(string connectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{NpgsqlUserDatabase.ConnectionStringName}"] = connectionString
            })
            .Build();
}
