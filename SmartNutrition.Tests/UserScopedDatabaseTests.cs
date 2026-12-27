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

    // NFR-002: one message, in an order where every later command depends on the earlier ones. Nothing is sent here.
    [Fact]
    public void Session_commands_travel_together_in_order_with_the_user_only_as_a_parameter()
    {
        using var batch = NpgsqlUserDatabase.CreateSessionBatch(null, null, UserId);

        Assert.Equal(3, batch.BatchCommands.Count);
        Assert.Equal("SET LOCAL ROLE authenticated", batch.BatchCommands[0].CommandText);
        var claims = batch.BatchCommands[1];
        Assert.Equal(3, claims.CommandText.Split(", true)").Length - 1);
        Assert.Equal(UserId.ToString("D"), claims.Parameters["sub"].Value);
        Assert.Equal("authenticated", claims.Parameters["role"].Value);
        Assert.Equal($"{{\"sub\":\"{UserId:D}\",\"role\":\"authenticated\"}}", claims.Parameters["claims"].Value);
        Assert.StartsWith("SELECT auth.uid(), current_user,", batch.BatchCommands[2].CommandText, StringComparison.Ordinal);
        Assert.Contains("rolbypassrls", batch.BatchCommands[2].CommandText, StringComparison.Ordinal);
        for (var index = 0; index < 3; index++)
        {
            Assert.DoesNotContain(UserId.ToString("D"), batch.BatchCommands[index].CommandText, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Account_status_command_reads_only_the_callers_status_columns()
    {
        var command = NpgsqlUserDatabase.CreateAccountStatusCommand(UserId);

        Assert.Equal(
            "SELECT \"AccountStatus\", \"SuspendedAt\" FROM public.\"Users\" WHERE \"UserID\" = @user",
            command.CommandText);
        Assert.Equal(UserId, Assert.Single(command.Parameters.ToArray()).Value);
    }

    [Fact]
    public async Task Account_status_without_a_connection_string_is_unavailable()
    {
        await using var database = new NpgsqlUserDatabase(new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<UserDatabaseUnavailableException>(() => database.ReadAccountStatusAsync(UserId, default));
    }

    private static IConfiguration Configuration(string connectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{NpgsqlUserDatabase.ConnectionStringName}"] = connectionString
            })
            .Build();
}
