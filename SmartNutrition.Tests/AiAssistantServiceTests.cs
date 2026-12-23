using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Assistant;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Assistant;
using SmartNutrition.Nutrition;
using Xunit;

namespace SmartNutrition.Tests;

public partial class AiAssistantServiceTests
{
    private static readonly DateTimeOffset ClockNow = new(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Scope_allows_nutrition_and_refuses_unrelated_topics()
    {
        Assert.True(NutritionAssistantScope.IsNutritionRelated("How much protein should I eat?"));
        Assert.True(NutritionAssistantScope.IsNutritionRelated("Suggest a breakfast under 400 calories"));
        Assert.False(NutritionAssistantScope.IsNutritionRelated("Write a Python sorting algorithm"));
        Assert.False(NutritionAssistantScope.IsNutritionRelated("Who should I vote for?"));
    }

    [Fact]
    public async Task Assistant_is_told_the_users_restrictions_without_condition_names()
    {
        var database = await TestDatabase.CreateAsync();
        await using (var db = database.CreateContext())
        {
            var peanuts = await db.Allergens.SingleAsync(item => item.Name == "Peanuts");
            var vegan = await db.DietaryPreferences.SingleAsync(item => item.Name == "Vegan");
            db.UserAllergies.Add(new UserAllergy { UserID = database.UserId, AllergenID = peanuts.AllergenID });
            db.UserDietaryPreferences.Add(new UserDietaryPreference { UserID = database.UserId, DietaryPreferenceID = vegan.DietaryPreferenceID });
            db.UserFoodDislikes.Add(new UserFoodDislike { DislikeID = Guid.NewGuid(), UserID = database.UserId, CustomName = "mushrooms" });
            db.MedicalConditions.Add(new MedicalCondition
            {
                ConditionID = Guid.NewGuid(),
                UserID = database.UserId,
                ConditionName = "Type 2 diabetes",
                ReviewStatus = "Pending",
                AutomaticPlanningAllowed = false,
                RecordedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var provider = new FakeProvider();
        var result = await database.CreateService(provider).AskAsync(database.UserId, null, "Snack ideas with protein?", CancellationToken.None);

        Assert.Equal(AssistantOutcome.Success, result.Outcome);
        var context = provider.LastRequest!.UserContext!;
        Assert.Equal(["Peanuts"], context.Allergies);
        Assert.Equal(["Vegan"], context.DietaryPreferences);
        Assert.Equal(["mushrooms"], context.Dislikes);
        Assert.True(context.RequiresDietitianReview);
        var prompt = context.ToPromptText();
        Assert.Contains("Peanuts", prompt);
        Assert.Contains("dietitian", prompt);
        Assert.DoesNotContain("diabetes", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Prompt_text_is_empty_without_restrictions()
    {
        Assert.Equal(string.Empty, new NutritionAssistantUserContext([], [], [], false).ToPromptText());
    }

    [Fact]
    public async Task Free_user_can_ask_while_usage_limit_allows()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetAiUsageLimitAsync(2);
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        var first = await service.AskAsync(database.UserId, null, "How many calories in oats?", CancellationToken.None);
        var second = await service.AskAsync(database.UserId, first.Value!.ConversationId, "And protein in chicken?", CancellationToken.None);
        var third = await service.AskAsync(database.UserId, first.Value.ConversationId, "What about water intake?", CancellationToken.None);

        Assert.Equal(AssistantOutcome.Success, first.Outcome);
        Assert.Equal(AssistantOutcome.Success, second.Outcome);
        Assert.Equal(AssistantOutcome.SubscriptionRequired, third.Outcome);
        Assert.Equal(2, provider.Calls);
        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.False(access.Value!.CanAsk);
        Assert.Equal(0, access.Value.Remaining);
    }

    [Fact]
    public async Task Free_seeded_monthly_limit_allows_exactly_five_questions()
    {
        var database = await TestDatabase.CreateAsync();
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(
                AssistantOutcome.Success,
                (await service.AskAsync(database.UserId, null, $"Protein tip number {i}?", CancellationToken.None)).Outcome);
        }

        Assert.Equal(
            AssistantOutcome.SubscriptionRequired,
            (await service.AskAsync(database.UserId, null, "Sixth question about water?", CancellationToken.None)).Outcome);
        Assert.Equal(5, provider.Calls);

        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(5, access.Value!.UsageLimit);
        Assert.Equal(5, access.Value.UsedCount);
        Assert.Equal(0, access.Value.Remaining);
        Assert.False(access.Value.CanAsk);
    }

    [Fact]
    public async Task Free_monthly_allowance_resets_in_new_calendar_month()
    {
        var clock = new AdjustableTimeProvider(ClockNow);
        var database = await TestDatabase.CreateAsync();
        await database.SetAiUsageLimitAsync(1);
        var provider = new FakeProvider();
        var service = database.CreateService(provider, clock);

        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "Calories in rice?", CancellationToken.None)).Outcome);
        Assert.Equal(
            AssistantOutcome.SubscriptionRequired,
            (await service.AskAsync(database.UserId, null, "Protein in eggs?", CancellationToken.None)).Outcome);

        clock.SetUtcNow(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "Fiber in oats?", CancellationToken.None)).Outcome);

        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(1, access.Value!.UsedCount);
        Assert.Equal(0, access.Value.Remaining);
        Assert.False(access.Value.CanAsk);
    }

    [Fact]
    public async Task Previous_month_user_questions_do_not_count_in_current_month()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetAiUsageLimitAsync(1);
        await database.SeedUserQuestionAsync(ClockNow.UtcDateTime.AddMonths(-1));
        var service = database.CreateService(new FakeProvider());

        var accessBefore = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(0, accessBefore.Value!.UsedCount);
        Assert.True(accessBefore.Value.CanAsk);

        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "Hydration tips?", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Assistant_replies_do_not_count_as_questions()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetAiUsageLimitAsync(1);
        var service = database.CreateService(new FakeProvider());

        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "Protein in yogurt?", CancellationToken.None)).Outcome);

        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(1, access.Value!.UsedCount);
        await using var db = database.CreateContext();
        Assert.Equal(2, await db.AiMessages.CountAsync());
        Assert.Equal(1, await db.AiMessages.CountAsync(item => item.Sender == "Assistant"));
    }

    [Fact]
    public async Task One_users_ai_usage_does_not_affect_another_user()
    {
        var first = await TestDatabase.CreateAsync();
        await first.SetAiUsageLimitAsync(1);
        var secondId = await first.AddUserAsync();
        var provider = new FakeProvider();
        var service = first.CreateService(provider);

        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(first.UserId, null, "Calories in oats?", CancellationToken.None)).Outcome);
        Assert.Equal(
            AssistantOutcome.SubscriptionRequired,
            (await service.AskAsync(first.UserId, null, "More oat tips?", CancellationToken.None)).Outcome);
        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(secondId, null, "Protein in chicken?", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Premium_user_is_not_capped_by_free_usage_limit()
    {
        var database = await TestDatabase.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetAiUsageLimitAsync(1); // Free row only; Premium uses Included
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "Meal planning tips for protein?", CancellationToken.None)).Outcome);
        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "How much water should I drink?", CancellationToken.None)).Outcome);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task Expired_premium_falls_back_to_free_limit()
    {
        var database = await TestDatabase.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetSubscriptionStatusAsync("Expired", endDate: DateOnly.FromDateTime(ClockNow.UtcDateTime).AddDays(-1));
        await database.SetAiUsageLimitAsync(1);
        var service = database.CreateService(new FakeProvider());

        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "Calorie target advice?", CancellationToken.None)).Outcome);
        Assert.Equal(
            AssistantOutcome.SubscriptionRequired,
            (await service.AskAsync(database.UserId, null, "More meal ideas?", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Cancelled_premium_falls_back_to_free_limit()
    {
        var database = await TestDatabase.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetSubscriptionStatusAsync("Cancelled");
        await database.SetAiUsageLimitAsync(1);
        var service = database.CreateService(new FakeProvider());

        Assert.Equal(
            AssistantOutcome.Success,
            (await service.AskAsync(database.UserId, null, "Is yogurt high protein?", CancellationToken.None)).Outcome);
        Assert.Equal(
            AssistantOutcome.SubscriptionRequired,
            (await service.AskAsync(database.UserId, null, "Dinner ideas under 500 calories?", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Chat_history_returns_persisted_messages_for_owner()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var asked = await service.AskAsync(database.UserId, null, "Protein in Greek yogurt?", CancellationToken.None);

        var conversation = await service.GetConversationAsync(
            database.UserId,
            asked.Value!.ConversationId,
            CancellationToken.None);

        Assert.Equal(AssistantOutcome.Success, conversation.Outcome);
        Assert.Equal(2, conversation.Value!.Messages.Count);
        Assert.Equal("User", conversation.Value.Messages[0].Sender);
        Assert.Equal("Assistant", conversation.Value.Messages[1].Sender);
    }

    [Fact]
    public async Task Another_users_conversation_is_not_visible()
    {
        var owner = await TestDatabase.CreateAsync();
        var other = await owner.AddUserAsync();
        var service = owner.CreateService(new FakeProvider());
        var created = await service.AskAsync(owner.UserId, null, "Protein in eggs?", CancellationToken.None);

        var peek = await service.GetConversationAsync(other, created.Value!.ConversationId, CancellationToken.None);

        Assert.Equal(AssistantOutcome.NotFound, peek.Outcome);
    }

    [Fact]
    public async Task Unrelated_question_is_refused_without_calling_provider()
    {
        var database = await TestDatabase.CreateAsync();
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        var result = await service.AskAsync(database.UserId, null, "Write me a JavaScript game", CancellationToken.None);

        Assert.Equal(AssistantOutcome.Success, result.Outcome);
        Assert.Equal("Refused", result.Value!.AssistantMessage.Outcome);
        Assert.Contains("nutrition", result.Value.AssistantMessage.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Refused_off_topic_turn_is_persisted_and_returned_on_reopen()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());

        var refused = await service.AskAsync(
            database.UserId,
            null,
            "Write a Python sorting algorithm",
            CancellationToken.None);
        Assert.Equal(AssistantOutcome.Success, refused.Outcome);
        Assert.Equal("Refused", refused.Value!.AssistantMessage.Outcome);

        // Simulate leaving the screen and opening it again: list → get latest with messages.
        var listed = await service.ListConversationsAsync(database.UserId, CancellationToken.None);
        Assert.Equal(AssistantOutcome.Success, listed.Outcome);
        var reopenId = Assert.Single(listed.Value!).ConversationId;
        Assert.Equal(refused.Value.ConversationId, reopenId);
        Assert.Equal(2, listed.Value![0].MessageCount);

        var reopened = await service.GetConversationAsync(database.UserId, reopenId, CancellationToken.None);
        Assert.Equal(AssistantOutcome.Success, reopened.Outcome);
        Assert.Equal(2, reopened.Value!.Messages.Count);
        Assert.Equal("Refused", reopened.Value.Messages[1].Outcome);
        Assert.Contains("nutrition", reopened.Value.Messages[1].Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Creating_a_new_empty_conversation_does_not_hide_prior_history_from_list()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var asked = await service.AskAsync(database.UserId, null, "Protein in eggs?", CancellationToken.None);
        var empty = await service.CreateConversationAsync(database.UserId, CancellationToken.None);

        var listed = await service.ListConversationsAsync(database.UserId, CancellationToken.None);

        Assert.Equal(AssistantOutcome.Success, listed.Outcome);
        Assert.Equal(2, listed.Value!.Count);
        Assert.Contains(
            listed.Value,
            item => item.ConversationId == asked.Value!.ConversationId && item.MessageCount == 2);
        Assert.Contains(
            listed.Value,
            item => item.ConversationId == empty.Value!.ConversationId && item.MessageCount == 0);
    }

    [Fact]
    public async Task List_conversations_never_includes_another_users_threads()
    {
        var owner = await TestDatabase.CreateAsync();
        var other = await owner.AddUserAsync();
        var service = owner.CreateService(new FakeProvider());
        await service.AskAsync(owner.UserId, null, "Water intake tips?", CancellationToken.None);

        var listed = await service.ListConversationsAsync(other, CancellationToken.None);

        Assert.Equal(AssistantOutcome.Success, listed.Outcome);
        Assert.Empty(listed.Value!);
    }

    [Fact]
    public async Task Provider_failure_does_not_persist_partial_messages()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider { Fail = true });

        var result = await service.AskAsync(database.UserId, null, "How much fiber in beans?", CancellationToken.None);

        Assert.Equal(AssistantOutcome.ProviderUnavailable, result.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.AiMessages.CountAsync());
        Assert.Equal(0, await db.AiConversations.CountAsync());
    }

    [Fact]
    public async Task Unconfigured_provider_returns_unavailable_for_in_scope_questions()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new UnconfiguredNutritionAssistantProvider());

        var result = await service.AskAsync(database.UserId, null, "Suggest a high protein lunch", CancellationToken.None);

        Assert.Equal(AssistantOutcome.ProviderUnavailable, result.Outcome);
    }

    [Fact]
    public async Task Empty_and_oversized_input_are_rejected()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());

        Assert.Equal(
            AssistantOutcome.InvalidRequest,
            (await service.AskAsync(database.UserId, null, "   ", CancellationToken.None)).Outcome);
        Assert.Equal(
            AssistantOutcome.InvalidRequest,
            (await service.AskAsync(database.UserId, null, new string('x', AiAssistantService.MaxMessageLength + 1), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Controller_maps_subscription_required_to_402()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetAiUsageLimitAsync(1);
        var service = database.CreateService(new FakeProvider());
        await service.AskAsync(database.UserId, null, "Water intake tips?", CancellationToken.None);

        var result = Assert.IsType<ObjectResult>(
            await Controller(database, service).Ask(
                new AskAssistantRequest { Body = "More calorie tips?" },
                CancellationToken.None));

        Assert.Equal(StatusCodes.Status402PaymentRequired, result.StatusCode);
    }

    [Fact]
    public async Task Controller_rejects_anonymous_calls()
    {
        var database = await TestDatabase.CreateAsync();
        var controller = new AiAssistantController(database.CreateService(new FakeProvider()), NullLogger<AiAssistantController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        Assert.IsType<UnauthorizedResult>(await controller.GetAccess(CancellationToken.None));
    }

    private static AiAssistantController Controller(TestDatabase database, AiAssistantService service)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, database.UserId.ToString("D")),
                new Claim("sub", database.UserId.ToString("D"))
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        return new AiAssistantController(service, NullLogger<AiAssistantController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    private sealed class FakeProvider : INutritionAssistantProvider
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public NutritionAssistantRequest? LastRequest { get; private set; }
        public bool IsConfigured => true;

        public Task<NutritionAssistantResult> CompleteAsync(
            NutritionAssistantRequest request,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastRequest = request;
            if (Fail)
            {
                throw new NutritionAssistantUnavailableException("Provider failed for tests.");
            }

            return Task.FromResult(new NutritionAssistantResult(
                "Test nutrition answer about " + request.UserMessage,
                IsLiveProvider: true,
                ProviderName: "Fake"));
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public void SetUtcNow(DateTimeOffset value) => _now = value;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class TestDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDatabase> CreateAsync()
        {
            var database = new TestDatabase();
            await using var db = database.CreateContext();
            await db.Database.EnsureCreatedAsync();
            await AddUserRowsAsync(db, database.UserId);
            await db.SaveChangesAsync();
            return database;
        }

        public async Task<Guid> AddUserAsync()
        {
            var userId = Guid.NewGuid();
            await using var db = CreateContext();
            await AddUserRowsAsync(db, userId);
            await db.SaveChangesAsync();
            return userId;
        }

        public AiAssistantService CreateService(INutritionAssistantProvider provider) =>
            CreateService(provider, new FixedTimeProvider(ClockNow));

        public AiAssistantService CreateService(INutritionAssistantProvider provider, TimeProvider clock) =>
            new(this, provider, clock, PassthroughPlanAccessLoader.Instance);

        public async Task AddSubscriptionAsync(string planCode)
        {
            await using var db = CreateContext();
            var plan = await db.SubscriptionPlans.SingleAsync(item => item.Code == planCode);
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = UserId,
                SubscriptionPlanID = plan.SubscriptionPlanID,
                StartDate = DateOnly.FromDateTime(ClockNow.UtcDateTime).AddDays(-5),
                EndDate = DateOnly.FromDateTime(ClockNow.UtcDateTime).AddDays(20),
                Status = "Active"
            });
            await db.SaveChangesAsync();
        }

        public async Task SetSubscriptionStatusAsync(string status, DateOnly? endDate = null)
        {
            await using var db = CreateContext();
            var subscription = await db.Subscriptions.SingleAsync(item => item.UserID == UserId);
            subscription.Status = status;
            if (endDate is not null)
            {
                subscription.EndDate = endDate.Value;
            }

            await db.SaveChangesAsync();
        }

        public async Task SetAiUsageLimitAsync(int limit)
        {
            await using var db = CreateContext();
            var free = await db.SubscriptionPlans.SingleAsync(item => item.Code == "Free");
            var entitlement = await db.PlanEntitlements.SingleAsync(item =>
                item.SubscriptionPlanID == free.SubscriptionPlanID
                && item.FeatureCode == "AiAssistant");
            entitlement.UsageLimit = limit;
            await db.SaveChangesAsync();
        }

        public async Task SeedUserQuestionAsync(DateTime createdAtUtc)
        {
            await using var db = CreateContext();
            var conversationId = Guid.NewGuid();
            db.AiConversations.Add(new AiConversation
            {
                ConversationID = conversationId,
                UserID = UserId,
                CreatedAt = createdAtUtc
            });
            db.AiMessages.Add(new AiMessage
            {
                MessageID = Guid.NewGuid(),
                ConversationID = conversationId,
                Sender = "User",
                Outcome = "Answered",
                Body = "Older protein question?",
                CreatedAt = createdAtUtc
            });
            db.AiMessages.Add(new AiMessage
            {
                MessageID = Guid.NewGuid(),
                ConversationID = conversationId,
                Sender = "Assistant",
                Outcome = "Answered",
                Body = "Older assistant reply.",
                CreatedAt = createdAtUtc.AddSeconds(1)
            });
            await db.SaveChangesAsync();
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        private static Task AddUserRowsAsync(ApplicationDbContext db, Guid userId)
        {
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Assistant Tester",
                Email = $"{userId:N}@example.test",
                Role = "User",
                CreatedAt = ClockNow.UtcDateTime
            });
            db.UserProfiles.Add(new UserProfile
            {
                UserID = userId,
                DateOfBirth = new DateOnly(1996, 5, 1),
                Gender = "Female",
                HeightCm = 165m,
                WeightKg = 65m,
                ActivityLevel = "ModeratelyActive",
                WorkoutType = "Mixed",
                Goal = "LoseWeight",
                PreferredMealsPerDay = 3,
                TimeZone = "Asia/Beirut"
            });
            return Task.CompletedTask;
        }
    }
}
