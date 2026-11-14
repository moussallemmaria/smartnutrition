using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

public class Fr017IsolatedProjectTests
{
    [Fact]
    public void Allowed_and_forbidden_project_refs_are_fixed()
    {
        Assert.Equal("oyfkgluxjnflnppkjyb", Fr017IsolatedProject.AllowedProjectRef);
        Assert.Equal("punnhqbwgvprdjrvtwpf", Fr017IsolatedProject.ForbiddenSharedProjectRef);
        Assert.Equal("fr017-isolated-setup", Fr017IsolatedProject.SetupArgument);
        Assert.Equal("smartnutrition_api", Fr017IsolatedProject.ApiRoleName);
    }

    [Fact]
    public void Shared_production_connection_is_refused()
    {
        var shared = "Host=db.punnhqbwgvprdjrvtwpf.supabase.co;Username=postgres.punnhqbwgvprdjrvtwpf;Password=x;Database=postgres";
        var result = Fr017IsolatedProject.Evaluate(shared);

        Assert.False(result.Ready);
        Assert.Contains(Fr017IsolatedProject.ForbiddenSharedProjectRef, result.FailureReason, StringComparison.Ordinal);
        Assert.Contains(Fr017IsolatedProject.AllowedProjectRef, result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Wrong_project_ref_is_refused()
    {
        var other = "Host=db.abcdefghijklmnop.supabase.co;Username=postgres.abcdefghijklmnop;Password=x;Database=postgres";
        var result = Fr017IsolatedProject.Evaluate(other);

        Assert.False(result.Ready);
        Assert.Contains(Fr017IsolatedProject.AllowedProjectRef, result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Isolated_project_connection_is_accepted()
    {
        var isolated =
            "Host=db.oyfkgluxjnflnppkjyb.supabase.co;Username=postgres.oyfkgluxjnflnppkjyb;Password=x;Database=postgres;SSL Mode=Require";
        var result = Fr017IsolatedProject.Evaluate(isolated);

        Assert.True(result.Ready);
        Assert.Equal(Fr017IsolatedProject.AllowedProjectRef, result.ProjectRef);
        Assert.Equal("postgres", result.Login);
        Assert.Equal(string.Empty, result.FailureReason);
    }

    [Fact]
    public void Missing_connection_explains_the_config_file()
    {
        var result = Fr017IsolatedProject.Evaluate((string?)null);

        Assert.False(result.Ready);
        Assert.Contains("appsettings.Fr017Isolated", result.FailureReason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new[] { "fr017-isolated-setup" }, true)]
    [InlineData(new[] { "migrate-database" }, false)]
    [InlineData(new string[0], false)]
    public void Setup_argument_is_detected(string[] args, bool expected) =>
        Assert.Equal(expected, Fr017IsolatedProject.IsSetupRequested(args));
}
