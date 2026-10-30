using Microsoft.AspNetCore.Mvc;
using SmartNutrition;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

public class OwnerConnectionBoundaryTests
{
    [Fact]
    public void Controllers_do_not_use_the_owner_database_for_user_data()
    {
        var controllers = typeof(Program).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type))
            .ToArray();

        Assert.Contains(controllers, type => type.Name == "HomeController");
        Assert.Contains(controllers, type => type == typeof(ProfileController));

        foreach (var controller in controllers)
        {
            Assert.DoesNotContain(ConstructorParameterTypes(controller), type => type == typeof(ApplicationDbContext));
        }
    }

    [Fact]
    public void Profile_data_goes_through_the_user_scoped_session_only()
    {
        var serviceDependencies = ConstructorParameterTypes(typeof(ProfileService)).ToArray();

        Assert.Contains(typeof(IUserDatabase), serviceDependencies);
        Assert.DoesNotContain(typeof(ApplicationDbContext), serviceDependencies);
        Assert.Equal([typeof(ProfileService), typeof(Microsoft.Extensions.Logging.ILogger<ProfileController>)],
            ConstructorParameterTypes(typeof(ProfileController)));
    }

    private static IEnumerable<Type> ConstructorParameterTypes(Type type) =>
        type.GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType);
}
