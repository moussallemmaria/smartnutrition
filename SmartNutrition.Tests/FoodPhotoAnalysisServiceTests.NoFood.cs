using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-024: a photo with no food in it is not a successful analysis. Nothing is uploaded or saved and the monthly
/// allowance is not used. Fake providers only; no real AI call is made.
/// </summary>
public partial class FoodPhotoAnalysisServiceTests
{
    [Fact]
    public async Task No_food_photo_is_refused_without_upload_saved_rows_or_usage()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(3);
        var provider = new FakeProvider { NoFood = true };
        var service = database.CreateService(provider);

        var result = await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "dog.jpg", TinyJpeg, CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.InvalidRequest, result.Outcome);
        Assert.Equal(FoodPhotoAnalysisService.NoFoodDetectedMessage, result.Message);
        Assert.Contains("No food was detected", result.Message);
        Assert.Contains("didn't use your monthly allowance", result.Message);
        Assert.Null(result.Value);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(0, database.Storage.Uploads);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.FoodPhotoAnalyses.CountAsync());
        Assert.Equal(0, await db.FoodPhotoAnalysisItems.CountAsync());
        Assert.Equal(0, await db.MediaFiles.CountAsync(item => item.MediaType == "FoodPhoto"));
        var access = (await service.GetAccessAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.Equal(0, access.UsedCount);
        Assert.True(access.CanAnalyze);
    }

    [Fact]
    public async Task No_food_photo_between_food_photos_does_not_use_one_of_the_three()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(3);
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        Assert.Equal(FoodPhotoOutcome.Success, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(FoodPhotoOutcome.Success, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);

        provider.NoFood = true;
        Assert.Equal(FoodPhotoOutcome.InvalidRequest, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "dog.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(2, (await service.GetAccessAsync(database.UserId, CancellationToken.None)).Value!.UsedCount);

        provider.NoFood = false;
        Assert.Equal(FoodPhotoOutcome.Success, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "c.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        var access = (await service.GetAccessAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.Equal(3, access.UsedCount);
        Assert.False(access.CanAnalyze);

        // The fourth food photo is still blocked by the backend.
        Assert.Equal(FoodPhotoOutcome.SubscriptionRequired, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "d.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(3, database.Storage.Uploads);
        await using var db = database.CreateContext();
        Assert.Equal(3, await db.FoodPhotoAnalyses.CountAsync());
    }

    [Fact]
    public async Task No_food_photo_is_not_saved_for_premium_users_either()
    {
        var database = await TestDatabase.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetFoodUsageLimitAsync(1);
        var provider = new FakeProvider { NoFood = true };
        var service = database.CreateService(provider);

        Assert.Equal(FoodPhotoOutcome.InvalidRequest, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "dog.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(0, database.Storage.Uploads);
        await using (var db = database.CreateContext())
        {
            Assert.Equal(0, await db.FoodPhotoAnalyses.CountAsync());
        }

        // Premium stays unlimited for real food photos.
        provider.NoFood = false;
        Assert.Equal(FoodPhotoOutcome.Success, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(FoodPhotoOutcome.Success, (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Controller_returns_400_on_photo_for_a_no_food_photo()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(3);
        var controller = CreateController(database, database.CreateService(new FakeProvider { NoFood = true }));

        var response = await controller.Analyze(Photo("dog.jpg"), CancellationToken.None);

        var problem = Assert.IsAssignableFrom<ObjectResult>(response);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        var details = Assert.IsType<ValidationProblemDetails>(problem.Value);
        Assert.Equal([FoodPhotoAnalysisService.NoFoodDetectedMessage], details.Errors["photo"]);
    }

    [Fact]
    public async Task Controller_still_returns_201_for_a_food_photo()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(3);
        var controller = CreateController(database, database.CreateService(new FakeProvider()));

        var response = await controller.Analyze(Photo("meal.jpg"), CancellationToken.None);

        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(response).StatusCode);
    }

    private static FormFile Photo(string fileName) =>
        new(new MemoryStream(TinyJpeg), 0, TinyJpeg.Length, "photo", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/jpeg",
        };

    private static FoodPhotoAnalysisController CreateController(TestDatabase database, FoodPhotoAnalysisService service)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, database.UserId.ToString("D")),
                new Claim("sub", database.UserId.ToString("D"))
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        http.Request.Headers.Authorization = "Bearer test-token";
        return new FoodPhotoAnalysisController(service, NullLogger<FoodPhotoAnalysisController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            ProblemDetailsFactory = new NoFoodProblemDetailsFactory(),
        };
    }

    private sealed class NoFoodProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode ?? StatusCodes.Status400BadRequest, Title = title };
    }
}
