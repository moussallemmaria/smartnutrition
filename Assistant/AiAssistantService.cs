using Microsoft.EntityFrameworkCore;
using SmartNutrition.Admin;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Assistant;

namespace SmartNutrition.Assistant;

public enum AssistantOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    InvalidRequest,
    SubscriptionRequired,
    ProviderUnavailable
}

public sealed class AssistantResult<T> where T : class
{
    public AssistantOutcome Outcome { get; private init; }
    public T? Value { get; private init; }
    public string? Message { get; private init; }

    public static AssistantResult<T> Ok(T value) => new() { Outcome = AssistantOutcome.Success, Value = value };

    public static AssistantResult<T> Fail(AssistantOutcome outcome, string? message = null) =>
        new() { Outcome = outcome, Message = message };
}

/// <summary>
/// FR-023 / FR-058 / FR-059. Nutrition assistant conversations owned by the JWT
/// subject. Free Limited uses PlanEntitlements.UsageLimit (seeded monthly cap);
/// Premium Included has no Free-tier cap. Usage counts the caller's own User
/// AiMessages in the current calendar month (profile timezone, UTC fallback).
/// Assistant replies do not count. Failed provider calls are not persisted.
/// </summary>
public sealed class AiAssistantService
{
    public const int MaxMessageLength = 2000;

    private readonly IUserDatabase _database;
    private readonly INutritionAssistantProvider _provider;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;
    private readonly IAiRuntimeSettings? _settings;
    private Task<AiFeatureRuntime>? _runtime;

    /// <summary>FR-077 Part 10: shown when a System Administrator has turned the assistant off.</summary>
    public const string DisabledMessage = "The AI nutrition assistant is turned off right now. Try again later.";

    public AiAssistantService(
        IUserDatabase database,
        INutritionAssistantProvider provider,
        TimeProvider clock,
        IPlanAccessLoader planAccess,
        IAiRuntimeSettings? settings = null)
    {
        _database = database;
        _provider = provider;
        _clock = clock;
        _planAccess = planAccess;
        _settings = settings;
    }

    public async Task<AssistantResult<AssistantAccessResponse>> GetAccessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantAccessResponse>.Fail(access.Value);
        }

        var status = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return AssistantResult<AssistantAccessResponse>.Ok(status);
    }

    public async Task<AssistantResult<IReadOnlyList<AssistantConversationSummary>>> ListConversationsAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<IReadOnlyList<AssistantConversationSummary>>.Fail(access.Value);
        }

        var rows = await scope.Db.AiConversations.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.CreatedAt)
            .Take(50)
            .Select(item => new
            {
                item.ConversationID,
                item.CreatedAt,
                Count = scope.Db.AiMessages.Count(message => message.ConversationID == item.ConversationID),
                Preview = scope.Db.AiMessages
                    .Where(message => message.ConversationID == item.ConversationID && message.Sender == "User")
                    .OrderBy(message => message.CreatedAt)
                    .Select(message => message.Body)
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        await scope.CommitAsync(cancellationToken);
        return AssistantResult<IReadOnlyList<AssistantConversationSummary>>.Ok(
            rows.Select(item => new AssistantConversationSummary
            {
                ConversationId = item.ConversationID,
                CreatedAt = DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc),
                MessageCount = item.Count,
                Preview = Truncate(item.Preview, 120)
            }).ToList());
    }

    public async Task<AssistantResult<AssistantConversationResponse>> CreateConversationAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantConversationResponse>.Fail(gate.Value);
        }

        // Opening a thread is allowed whenever AiAssistant is on the plan.
        // Asking more questions is gated in AskAsync by CanAsk / UsageLimit.
        var timeZone = await scope.Db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var plan = await _planAccess.LoadAsync(
            scope.Db,
            userId,
            UserLocalCalendar.Today(_clock.GetUtcNow(), timeZone),
            cancellationToken);
        if (!plan.Allows(DomainRules.Features.AiAssistant))
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantConversationResponse>.Fail(
                AssistantOutcome.SubscriptionRequired,
                "The AI nutrition assistant is not included on your current plan.");
        }

        var conversation = new AiConversation
        {
            ConversationID = Guid.NewGuid(),
            UserID = userId,
            CreatedAt = _clock.GetUtcNow().UtcDateTime
        };
        scope.Db.AiConversations.Add(conversation);
        await scope.Db.SaveChangesAsync(cancellationToken);
        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return AssistantResult<AssistantConversationResponse>.Ok(new AssistantConversationResponse
        {
            ConversationId = conversation.ConversationID,
            CreatedAt = DateTime.SpecifyKind(conversation.CreatedAt, DateTimeKind.Utc),
            Messages = [],
            Access = access
        });
    }

    public async Task<AssistantResult<AssistantConversationResponse>> GetConversationAsync(
        Guid userId,
        Guid conversationId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantConversationResponse>.Fail(gate.Value);
        }

        var conversation = await scope.Db.AiConversations.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.ConversationID == conversationId && item.UserID == userId,
                cancellationToken);
        if (conversation is null)
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantConversationResponse>.Fail(
                AssistantOutcome.NotFound,
                "That conversation was not found.");
        }

        var messages = await scope.Db.AiMessages.AsNoTracking()
            .Where(item => item.ConversationID == conversationId)
            .OrderBy(item => item.CreatedAt)
            .ToListAsync(cancellationToken);
        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return AssistantResult<AssistantConversationResponse>.Ok(new AssistantConversationResponse
        {
            ConversationId = conversation.ConversationID,
            CreatedAt = DateTime.SpecifyKind(conversation.CreatedAt, DateTimeKind.Utc),
            Messages = messages.Select(ToMessage).ToList(),
            Access = access
        });
    }

    // FR-037 / FR-038 / FR-039. Restrictions the assistant must respect.
    private static async Task<NutritionAssistantUserContext> LoadUserContextAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var allergies = await (
            from link in db.UserAllergies.AsNoTracking()
            join allergen in db.Allergens.AsNoTracking() on link.AllergenID equals allergen.AllergenID
            where link.UserID == userId
            orderby allergen.Name
            select allergen.Name).ToListAsync(cancellationToken);
        var preferences = await (
            from link in db.UserDietaryPreferences.AsNoTracking()
            join preference in db.DietaryPreferences.AsNoTracking()
                on link.DietaryPreferenceID equals preference.DietaryPreferenceID
            where link.UserID == userId
            orderby preference.Name
            select preference.Name).ToListAsync(cancellationToken);
        var dislikes = await db.UserFoodDislikes.AsNoTracking()
            .Where(item => item.UserID == userId && item.CustomName != null)
            .Select(item => item.CustomName!)
            .OrderBy(name => name)
            .ToListAsync(cancellationToken);
        var pendingReview = await db.MedicalConditions.AsNoTracking()
            .AnyAsync(item => item.UserID == userId && !item.AutomaticPlanningAllowed, cancellationToken);
        return new NutritionAssistantUserContext(allergies, preferences, dislikes, pendingReview);
    }

    public async Task<AssistantResult<AssistantAskResponse>> AskAsync(
        Guid userId,
        Guid? conversationId,
        string? body,
        CancellationToken cancellationToken)
    {
        var text = (body ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return AssistantResult<AssistantAskResponse>.Fail(
                AssistantOutcome.InvalidRequest,
                "Write a nutrition question first.");
        }

        if (text.Length > MaxMessageLength)
        {
            return AssistantResult<AssistantAskResponse>.Fail(
                AssistantOutcome.InvalidRequest,
                $"Keep your question under {MaxMessageLength} characters.");
        }

        // FR-077 Part 10: an administrator's switch, model and timeout, read per request. Off: nothing is stored or counted.
        var runtime = await RuntimeAsync(cancellationToken);
        if (!runtime.Enabled)
        {
            return AssistantResult<AssistantAskResponse>.Fail(AssistantOutcome.ProviderUnavailable, DisabledMessage);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantAskResponse>.Fail(gate.Value);
        }

        var accessBefore = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        if (!accessBefore.CanAsk)
        {
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantAskResponse>.Fail(
                AssistantOutcome.SubscriptionRequired,
                accessBefore.Message
                ?? "You've used this month's Free AI nutrition assistant allowance. More questions need Premium. Premium can't be bought in the app yet.");
        }

        AiConversation conversation;
        if (conversationId is Guid existingId)
        {
            var found = await scope.Db.AiConversations
                .SingleOrDefaultAsync(
                    item => item.ConversationID == existingId && item.UserID == userId,
                    cancellationToken);
            if (found is null)
            {
                await scope.CommitAsync(cancellationToken);
                return AssistantResult<AssistantAskResponse>.Fail(
                    AssistantOutcome.NotFound,
                    "That conversation was not found.");
            }

            conversation = found;
        }
        else
        {
            conversation = new AiConversation
            {
                ConversationID = Guid.NewGuid(),
                UserID = userId,
                CreatedAt = _clock.GetUtcNow().UtcDateTime
            };
            scope.Db.AiConversations.Add(conversation);
        }

        // Load prior turns before staging the new user message so InMemory and
        // relational providers agree, and the completion request is not duplicated.
        var history = await scope.Db.AiMessages.AsNoTracking()
            .Where(item => item.ConversationID == conversation.ConversationID)
            .OrderBy(item => item.CreatedAt)
            .Select(item => new NutritionAssistantHistoryItem(item.Sender, item.Body))
            .ToListAsync(cancellationToken);

        string assistantBody;
        string assistantOutcome;
        var providerIsLive = false;

        // FR-059. A nutrition conversation allows short follow-ups, never a new unrelated request.
        var inScope = NutritionAssistantScope.IsInScope(
            text,
            conversationIsAboutNutrition: history.Any(item =>
                string.Equals(item.Sender, "User", StringComparison.Ordinal)
                && NutritionAssistantScope.IsNutritionRelated(item.Body)));

        if (!inScope)
        {
            assistantBody = NutritionAssistantScope.RefusalMessage;
            assistantOutcome = "Refused";
        }
        else if (!_provider.IsConfigured)
        {
            // Do not persist a partial user turn when the provider is offline.
            scope.Db.ChangeTracker.Clear();
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantAskResponse>.Fail(
                AssistantOutcome.ProviderUnavailable,
                "The AI nutrition assistant is not connected yet. Nutrition questions will work once a provider is configured on the server.");
        }
        else
        {
            try
            {
                var completion = await _provider.CompleteAsync(
                    new NutritionAssistantRequest(
                        userId,
                        conversation.ConversationID,
                        text,
                        history,
                        await LoadUserContextAsync(scope.Db, userId, cancellationToken),
                        runtime.Model is null && runtime.TimeoutSeconds is null ? null : new NutritionAssistantRuntime(runtime.Model, runtime.TimeoutSeconds)),
                    cancellationToken);
                assistantBody = completion.Body.Trim();
                if (assistantBody.Length == 0)
                {
                    scope.Db.ChangeTracker.Clear();
                    await scope.CommitAsync(cancellationToken);
                    return AssistantResult<AssistantAskResponse>.Fail(
                        AssistantOutcome.ProviderUnavailable,
                        "The AI nutrition assistant returned an empty answer. Try again in a moment.");
                }

                // FR-023: the provider's own refusal is a refusal too: standard message, not counted.
                if (NutritionAssistantScope.IsModelRefusal(assistantBody))
                {
                    assistantBody = NutritionAssistantScope.RefusalMessage;
                    assistantOutcome = "Refused";
                }
                else
                {
                    assistantOutcome = "Answered";
                }

                providerIsLive = completion.IsLiveProvider;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                scope.Db.ChangeTracker.Clear();
                await scope.CommitAsync(cancellationToken);
                return AssistantResult<AssistantAskResponse>.Fail(
                    AssistantOutcome.ProviderUnavailable,
                    "The AI nutrition assistant timed out. Try again in a moment.");
            }
            catch (NutritionAssistantUnavailableException exception)
            {
                scope.Db.ChangeTracker.Clear();
                await scope.CommitAsync(cancellationToken);
                return AssistantResult<AssistantAskResponse>.Fail(
                    AssistantOutcome.ProviderUnavailable,
                    exception.Message);
            }
            catch (HttpRequestException)
            {
                scope.Db.ChangeTracker.Clear();
                await scope.CommitAsync(cancellationToken);
                return AssistantResult<AssistantAskResponse>.Fail(
                    AssistantOutcome.ProviderUnavailable,
                    "The AI nutrition assistant is temporarily unavailable. Try again in a moment.");
            }
        }

        // Re-check after the provider so concurrent asks cannot easily double-spend the monthly cap.
        var accessAfter = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        if (!accessAfter.CanAsk)
        {
            scope.Db.ChangeTracker.Clear();
            await scope.CommitAsync(cancellationToken);
            return AssistantResult<AssistantAskResponse>.Fail(
                AssistantOutcome.SubscriptionRequired,
                accessAfter.Message
                ?? "You've used this month's Free AI nutrition assistant allowance. More questions need Premium. Premium can't be bought in the app yet.");
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var userMessage = new AiMessage
        {
            MessageID = Guid.NewGuid(),
            ConversationID = conversation.ConversationID,
            Sender = "User",
            // FR-023: the question carries its reply's outcome, so a refused off-topic question is stored as Refused
            // and never counts against the monthly allowance (only answered questions are counted).
            Outcome = assistantOutcome,
            Body = text,
            CreatedAt = now
        };
        var assistantMessage = new AiMessage
        {
            MessageID = Guid.NewGuid(),
            ConversationID = conversation.ConversationID,
            Sender = "Assistant",
            Outcome = assistantOutcome,
            Body = assistantBody,
            CreatedAt = _clock.GetUtcNow().UtcDateTime
        };
        scope.Db.AiMessages.Add(userMessage);
        scope.Db.AiMessages.Add(assistantMessage);
        await scope.Db.SaveChangesAsync(cancellationToken);

        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return AssistantResult<AssistantAskResponse>.Ok(new AssistantAskResponse
        {
            ConversationId = conversation.ConversationID,
            UserMessage = ToMessage(userMessage),
            AssistantMessage = ToMessage(assistantMessage),
            Access = access,
            ProviderIsLive = providerIsLive
        });
    }

    /// <summary>FR-077 Part 10: the administrator's settings, read once per request (this service is scoped).</summary>
    private Task<AiFeatureRuntime> RuntimeAsync(CancellationToken cancellationToken) =>
        _runtime ??= _settings is null ? Task.FromResult(AiFeatureRuntime.Default) : _settings.GetAsync(AiFeatures.Assistant, cancellationToken);

    private async Task<AssistantAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var now = _clock.GetUtcNow();
        var today = UserLocalCalendar.Today(now, timeZone);
        var plan = await _planAccess.LoadAsync(db, userId, today, cancellationToken);
        var feature = plan.For(DomainRules.Features.AiAssistant);
        var (monthStartUtc, monthEndUtcExclusive) = UserLocalCalendar.MonthUtcRange(now, timeZone);
        var used = await CountUserMessagesAsync(
            db,
            userId,
            monthStartUtc,
            monthEndUtcExclusive,
            cancellationToken);
        var unlimited = string.Equals(feature.AccessMode, DomainRules.AccessModes.Included, StringComparison.Ordinal);
        var available = feature.IsAvailable;
        int? remaining = null;
        var canAsk = false;
        string? message = null;

        if (!available)
        {
            canAsk = false;
            message = "The AI nutrition assistant is not included on your current plan.";
        }
        else if (unlimited)
        {
            canAsk = true;
        }
        else if (feature.UsageLimit is int limit)
        {
            remaining = Math.Max(0, limit - used);
            canAsk = used < limit;
            if (!canAsk)
            {
                message =
                    "You've used this month's Free AI nutrition assistant allowance. More questions need Premium. Premium can't be bought in the app yet.";
            }
        }
        else
        {
            // Limited without a numeric cap: treat as available (ops can set UsageLimit later).
            canAsk = true;
            message =
                "Free AI nutrition assistant access is limited by your plan. No numeric monthly allowance is configured yet.";
        }

        return new AssistantAccessResponse
        {
            PlanCode = plan.PlanCode,
            IsPremium = plan.IsPremium,
            CanAsk = canAsk,
            IsUnlimited = unlimited,
            UsageLimit = feature.UsageLimit,
            UsedCount = used,
            Remaining = remaining,
            // FR-077 Part 10: available only with provider credentials and while an administrator has the feature on
            // (an unreadable setting counts as off). Nothing else about the settings is exposed.
            ProviderConfigured = _provider.IsConfigured && (await RuntimeAsync(cancellationToken)).Enabled,
            Message = message
        };
    }

    private static Task<int> CountUserMessagesAsync(
        ApplicationDbContext db,
        Guid userId,
        DateTime monthStartUtc,
        DateTime monthEndUtcExclusive,
        CancellationToken cancellationToken) =>
        (
            from message in db.AiMessages.AsNoTracking()
            join conversation in db.AiConversations.AsNoTracking()
                on message.ConversationID equals conversation.ConversationID
            where conversation.UserID == userId
                && message.Sender == "User"
                && message.Outcome == "Answered"
                && message.CreatedAt >= monthStartUtc
                && message.CreatedAt < monthEndUtcExclusive
            select message.MessageID).CountAsync(cancellationToken);

    private static AssistantMessageResponse ToMessage(AiMessage message) =>
        new()
        {
            MessageId = message.MessageID,
            Sender = message.Sender,
            Outcome = message.Outcome,
            Body = message.Body,
            CreatedAt = DateTime.SpecifyKind(message.CreatedAt, DateTimeKind.Utc)
        };

    private static string? Truncate(string? value, int length) =>
        string.IsNullOrEmpty(value) || value.Length <= length ? value : value[..length] + "…";

    private static async Task<AssistantOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return AssistantOutcome.NotFound;
        }

        return string.Equals(role, DomainRules.Roles.User, StringComparison.Ordinal)
            ? null
            : AssistantOutcome.NotRegularUser;
    }
}
