using Microsoft.AspNetCore.Mvc;
using SmartNutrition;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

public class OwnerConnectionBoundaryTests
{
    [Fact]
    public void Controllers_do_not_use_the_owner_database_for_user_data()
    {
        var controllers = typeof(Program).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(Controller).IsAssignableFrom(type))
            .ToArray();

        Assert.Contains(controllers, type => type.Name == "HomeController");
        Assert.DoesNotContain(
            controllers,
            type => type.Name.Contains("Profile", StringComparison.OrdinalIgnoreCase));

        foreach (var controller in controllers)
        {
            var parameters = controller.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters());
            Assert.DoesNotContain(
                parameters,
                parameter => parameter.ParameterType == typeof(ApplicationDbContext));
        }
    }
}
