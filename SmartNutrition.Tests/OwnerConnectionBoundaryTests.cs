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
        // FR-037 / FR-038: saving restrictions also updates the plan, through the same user-scoped session.
        Assert.Equal(
            [typeof(ProfileService), typeof(SmartNutrition.Planning.MealPlanService), typeof(Microsoft.Extensions.Logging.ILogger<ProfileController>)],
            ConstructorParameterTypes(typeof(ProfileController)));
        var planDependencies = ConstructorParameterTypes(typeof(SmartNutrition.Planning.MealPlanService)).ToArray();
        Assert.Contains(typeof(IUserDatabase), planDependencies);
        Assert.DoesNotContain(typeof(ApplicationDbContext), planDependencies);
    }

    private static IEnumerable<Type> ConstructorParameterTypes(Type type) =>
        type.GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType);
}
