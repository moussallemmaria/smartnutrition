using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 9D: a retirement-trigger refusal is answered with 409 and a clear message (no database connection).</summary>
public sealed class CatalogRetirementRefusalTests
{
    [Theory]
    [InlineData("catalog_food_is_retired")]
    [InlineData("catalog_meal_is_retired")]
    [InlineData("catalog_meal_has_retired_ingredient")]
    [InlineData("catalog_dish_is_retired")]
    [InlineData("catalog_restaurant_is_retired")]
    public void Retirement_refusals_become_409_and_nothing_else_is_handled(string message)
    {
        var context = Context(new DbUpdateException("refused", new PostgresException(message, "ERROR", "ERROR", "P0001")));

        new CatalogRetirementRefusalFilter(NullLogger<CatalogRetirementRefusalFilter>.Instance).OnException(context);

        Assert.True(context.ExceptionHandled);
        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status409Conflict, result.StatusCode);
        Assert.Equal(CatalogAvailability.UnavailableMessage, Assert.IsType<ProblemDetails>(result.Value).Title);
    }

    [Theory]
    [InlineData("catalog_records_are_never_deleted", "P0001")]
    [InlineData("free_swap_limit", "P0001")]
    [InlineData("catalog_food_is_retired", "23505")]
    public void Other_database_errors_are_left_alone(string message, string state)
    {
        var context = Context(new DbUpdateException("refused", new PostgresException(message, "ERROR", "ERROR", state)));

        new CatalogRetirementRefusalFilter(NullLogger<CatalogRetirementRefusalFilter>.Instance).OnException(context);

        Assert.False(context.ExceptionHandled);
        Assert.Null(context.Result);
        Assert.False(CatalogAvailability.IsRetirementRefusal(new InvalidOperationException("catalog_food_is_retired")));
    }

    [Fact]
    public void The_filter_is_registered_for_every_controller()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var program = Path.Combine(directory.FullName, "Program.cs");
            if (File.Exists(program) && File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
            {
                Assert.Contains("options.Filters.Add<SmartNutrition.Controllers.CatalogRetirementRefusalFilter>()", File.ReadAllText(program), StringComparison.Ordinal);
                return;
            }
        }

        Assert.Fail("Program.cs not found");
    }

    private static ExceptionContext Context(Exception exception) =>
        new(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), []) { Exception = exception };
}
