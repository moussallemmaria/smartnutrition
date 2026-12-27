using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Admin;
using SmartNutrition.Assessments;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.FoodAnalysis;

namespace SmartNutrition.FoodAnalysis;

public enum FoodPhotoOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    InvalidRequest,
    SubscriptionRequired,
    ProviderUnavailable,
    StorageUnavailable
}

public sealed class FoodPhotoResult<T> where T : class
{
    public FoodPhotoOutcome Outcome { get; private init; }
    public T? Value { get; private init; }
    public string? Message { get; private init; }
    public FoodPhotoInvalidReason? InvalidReason { get; private init; }

    public static FoodPhotoResult<T> Ok(T value) =>
        new() { Outcome = FoodPhotoOutcome.Success, Value = value };

    public static FoodPhotoResult<T> Fail(
        FoodPhotoOutcome outcome,
        string? message = null,
        FoodPhotoInvalidReason? invalidReason = null) =>
        new() { Outcome = outcome, Message = message, InvalidReason = invalidReason };
}

/// <summary>
/// FR-024 / FR-040 / FR-041 / FR-042. Food photo analysis owned by the JWT subject. Free Limited uses
/// PlanEntitlements.UsageLimit (seeded monthly cap); Premium Included is uncapped.
/// Usage counts the caller's PendingConfirmation or Confirmed analyses in the current
/// calendar month (profile timezone, UTC fallback). Failed provider/storage calls do
/// not create analysis rows and do not consume allowance. Analyze alone never writes a
/// FoodLog; ConfirmAsync creates the daily record atomically. CorrectItemsAsync edits
/// pending items before confirm.
/// </summary>
public sealed class FoodPhotoAnalysisService
{
    /// <summary>FR-024: shown when the provider finds no food; the attempt does not use the allowance.</summary>
    public const string NoFoodDetectedMessage =
        "No food was detected in that photo. Try a photo of a meal or snack. This didn't use your monthly allowance.";

    private readonly IUserDatabase _database;
    private readonly IBodyPhotoStorage _storage;
    private readonly IFoodPhotoAnalysisProvider _provider;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;
    private readonly IAiRuntimeSettings? _settings;
    private Task<AiFeatureRuntime>? _runtime;

    /// <summary>FR-077 Part 10: shown when a System Administrator has turned food photo analysis off.</summary>
    public const string DisabledMessage = "Food photo analysis is turned off right now. Try again later.";

    public FoodPhotoAnalysisService(
        IUserDatabase database,
        IBodyPhotoStorage storage,
        IFoodPhotoAnalysisProvider provider,
        TimeProvider clock,
        IPlanAccessLoader planAccess,
        IAiRuntimeSettings? settings = null)
    {
        _database = database;
        _storage = storage;
        _provider = provider;
        _clock = clock;
        _planAccess = planAccess;
        _settings = settings;
    }

    public async Task<FoodPhotoResult<FoodPhotoAccessResponse>> GetAccessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAccessResponse>.Fail(gate.Value);
        }

        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return FoodPhotoResult<FoodPhotoAccessResponse>.Ok(access);
    }

    public async Task<FoodPhotoResult<IReadOnlyList<FoodPhotoAnalysisSummary>>> ListAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<IReadOnlyList<FoodPhotoAnalysisSummary>>.Fail(gate.Value);
        }

        var rows = await scope.Db.FoodPhotoAnalyses.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.CreatedAt)
            .Take(50)
            .Select(item => new
            {
                item.AnalysisID,
                item.CreatedAt,
                item.Status,
                Count = scope.Db.FoodPhotoAnalysisItems.Count(row => row.AnalysisID == item.AnalysisID),
                Preview = scope.Db.FoodPhotoAnalysisItems
                    .Where(row => row.AnalysisID == item.AnalysisID)
                    .OrderBy(row => row.SortOrder)
                    .Select(row => row.Description)
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        await scope.CommitAsync(cancellationToken);
        return FoodPhotoResult<IReadOnlyList<FoodPhotoAnalysisSummary>>.Ok(
            rows.Select(item => new FoodPhotoAnalysisSummary
            {
                AnalysisId = item.AnalysisID,
                CreatedAt = DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc),
                Status = item.Status,
                ItemCount = item.Count,
                Preview = Truncate(item.Preview, 120)
            }).ToList());
    }

    public async Task<FoodPhotoResult<FoodPhotoAnalysisResponse>> GetAsync(
        Guid userId,
        Guid analysisId,
        string accessToken,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(gate.Value);
        }

        var analysis = await scope.Db.FoodPhotoAnalyses.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.AnalysisID == analysisId && item.UserID == userId,
                cancellationToken);
        if (analysis is null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.NotFound,
                "That food photo analysis was not found.");
        }

        var response = await BuildResponseAsync(scope.Db, userId, analysis, accessToken, providerIsLive: false, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return FoodPhotoResult<FoodPhotoAnalysisResponse>.Ok(response);
    }

    public async Task<FoodPhotoResult<FoodPhotoAnalysisResponse>> AnalyzeAsync(
        Guid userId,
        string accessToken,
        string? contentType,
        string? fileName,
        byte[] content,
        CancellationToken cancellationToken)
    {
        if (!FoodPhotoValidation.TryValidate(
                contentType,
                fileName,
                content,
                out var normalizedType,
                out var safeFileName,
                out var invalidReason))
        {
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.InvalidRequest,
                DescribeInvalid(invalidReason),
                invalidReason);
        }

        // FR-077 Part 10: an administrator's switch, model and timeout, read per request. Off: nothing is stored or counted.
        var runtime = await RuntimeAsync(cancellationToken);
        if (!runtime.Enabled)
        {
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(FoodPhotoOutcome.ProviderUnavailable, DisabledMessage);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(gate.Value);
        }

        var accessBefore = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        if (!accessBefore.CanAnalyze)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.SubscriptionRequired,
                accessBefore.Message
                ?? "You've used this month's Free food photo analysis allowance. More analyses need Premium. Premium can't be bought in the app yet.");
        }

        if (!_provider.IsConfigured)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.ProviderUnavailable,
                "Food photo analysis is not connected yet. It will work once a vision provider is configured on the server.");
        }

        FoodPhotoAnalysisProviderResult completion;
        try
        {
            // Analyze before persisting so failures do not consume allowance or leave rows.
            completion = await _provider.AnalyzeAsync(
                new FoodPhotoAnalysisProviderRequest(userId, normalizedType, content, runtime.Model, runtime.TimeoutSeconds),
                cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.ProviderUnavailable,
                "Food photo analysis timed out. Try again in a moment.");
        }
        catch (FoodPhotoAnalysisUnavailableException exception)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.ProviderUnavailable,
                exception.Message);
        }
        catch (HttpRequestException)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.ProviderUnavailable,
                "Food photo analysis is temporarily unavailable. Try again in a moment.");
        }

        // FR-024: no food in the photo is not a successful analysis. Stop before uploading or saving anything,
        // so nothing is stored and the monthly allowance is not used.
        if (completion.Items is not { Count: > 0 })
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.InvalidRequest,
                NoFoodDetectedMessage);
        }

        // Re-check after the provider so concurrent analyses cannot easily double-spend the monthly cap.
        var accessAfter = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        if (!accessAfter.CanAnalyze)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.SubscriptionRequired,
                accessAfter.Message
                ?? "You've used this month's Free food photo analysis allowance. More analyses need Premium. Premium can't be bought in the app yet.");
        }

        await using var uploadStream = new MemoryStream(content, writable: false);
        var uploaded = await _storage.UploadAsync(
            userId,
            accessToken,
            safeFileName,
            normalizedType,
            uploadStream,
            cancellationToken);
        if (uploaded.Status != BodyPhotoStorageStatus.Success || string.IsNullOrWhiteSpace(uploaded.StoragePath))
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.StorageUnavailable,
                "The food photo could not be stored. Try again in a moment.");
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var mediaId = Guid.NewGuid();
        var analysisId = Guid.NewGuid();
        try
        {
            scope.Db.MediaFiles.Add(new MediaFile
            {
                MediaID = mediaId,
                UserID = userId,
                StoragePath = uploaded.StoragePath,
                MediaType = "FoodPhoto",
                BodyView = null,
                CreatedAt = now
            });
            scope.Db.FoodPhotoAnalyses.Add(new FoodPhotoAnalysis
            {
                AnalysisID = analysisId,
                UserID = userId,
                MediaID = mediaId,
                CreatedAt = now,
                Status = "PendingConfirmation"
            });

            var order = 0;
            foreach (var item in completion.Items)
            {
                scope.Db.FoodPhotoAnalysisItems.Add(new FoodPhotoAnalysisItem
                {
                    ItemID = Guid.NewGuid(),
                    AnalysisID = analysisId,
                    Description = item.Description,
                    QuantityGrams = item.QuantityGrams,
                    EstimatedCalories = item.EstimatedCalories,
                    ProteinG = item.ProteinG,
                    CarbsG = item.CarbsG,
                    FatG = item.FatG,
                    IsUserCorrected = false,
                    SortOrder = order++
                });
            }

            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }
        catch
        {
            await _storage.DeleteAsync(userId, accessToken, uploaded.StoragePath, CancellationToken.None);
            throw;
        }

        await using var readScope = await _database.BeginAsync(userId, cancellationToken);
        var saved = await readScope.Db.FoodPhotoAnalyses.AsNoTracking()
            .SingleAsync(item => item.AnalysisID == analysisId && item.UserID == userId, cancellationToken);
        var response = await BuildResponseAsync(
            readScope.Db,
            userId,
            saved,
            accessToken,
            completion.IsLiveProvider,
            cancellationToken);
        await readScope.CommitAsync(cancellationToken);
        return FoodPhotoResult<FoodPhotoAnalysisResponse>.Ok(response);
    }

    /// <summary>
    /// FR-041. Confirm a PendingConfirmation analysis into one AI FoodLog + FoodLogItems.
    /// Idempotent when already Confirmed. Ownership is the JWT subject only.
    /// On PostgreSQL, the analysis row is locked with FOR UPDATE so concurrent confirm
    /// requests across API instances serialize; UX_FoodPhotoAnalyses_FoodLog also
    /// enforces at most one analysis per FoodLog.
    /// </summary>
    public async Task<FoodPhotoResult<FoodPhotoAnalysisResponse>> ConfirmAsync(
        Guid userId,
        Guid analysisId,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var uniqueRace = false;
        await using (var scope = await _database.BeginAsync(userId, cancellationToken))
        {
            var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
            if (gate is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(gate.Value);
            }

            // Serialize concurrent confirmations for this analysis across instances.
            await LockAnalysisRowForUpdateAsync(scope.Db, userId, analysisId, cancellationToken);

            var analysis = await scope.Db.FoodPhotoAnalyses
                .SingleOrDefaultAsync(
                    item => item.AnalysisID == analysisId && item.UserID == userId,
                    cancellationToken);
            if (analysis is null)
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.NotFound,
                    "That food photo analysis was not found.");
            }

            if (string.Equals(analysis.Status, "Confirmed", StringComparison.Ordinal)
                && analysis.FoodLogID is not null)
            {
                var existing = await BuildResponseAsync(
                    scope.Db,
                    userId,
                    analysis,
                    accessToken,
                    providerIsLive: false,
                    cancellationToken);
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Ok(existing);
            }

            if (string.Equals(analysis.Status, "Discarded", StringComparison.Ordinal))
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "That analysis was discarded and cannot be confirmed.");
            }

            if (!string.Equals(analysis.Status, "PendingConfirmation", StringComparison.Ordinal)
                || analysis.FoodLogID is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "Only a pending food photo analysis can be confirmed.");
            }

            var analysisItems = await scope.Db.FoodPhotoAnalysisItems
                .Where(item => item.AnalysisID == analysisId)
                .OrderBy(item => item.SortOrder)
                .ToListAsync(cancellationToken);
            if (analysisItems.Count == 0)
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "This analysis has no detected foods to confirm.");
            }

            if (analysisItems.Any(item => item.FoodLogItemID is not null))
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "That analysis is already linked to a food log and cannot be confirmed again.");
            }

            if (!TryValidateConfirmableQuantities(analysisItems, out var quantityMessage))
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    quantityMessage);
            }

            // FR-077 Part 9D: a matched food retired since the analysis is not linked from the new log line (the
            // database refuses new references to retired foods); the line keeps its description, grams and nutrition,
            // and the analysis record itself is left unchanged.
            var matchedFoodIds = analysisItems.Where(item => item.FoodID is not null).Select(item => item.FoodID!.Value).Distinct().ToList();
            var retiredFoodIds = matchedFoodIds.Count == 0
                ? []
                : await scope.Db.Foods.AsNoTracking()
                    .Where(food => matchedFoodIds.Contains(food.FoodID) && food.CatalogStatus != DomainRules.CatalogStatuses.Active)
                    .Select(food => food.FoodID)
                    .ToHashSetAsync(cancellationToken);

            var now = _clock.GetUtcNow().UtcDateTime;
            var foodLogId = Guid.NewGuid();
            var logItems = new List<FoodLogItem>(analysisItems.Count);
            decimal totalGrams = 0m;
            decimal? totalCalories = null;
            decimal? totalProtein = null;
            decimal? totalCarbs = null;
            decimal? totalFat = null;

            foreach (var item in analysisItems)
            {
                // Validated above: QuantityGrams is a finite positive value.
                var grams = decimal.Round(item.QuantityGrams!.Value, 2, MidpointRounding.AwayFromZero);
                totalGrams += grams;
                totalCalories = SumNullable(totalCalories, item.EstimatedCalories);
                totalProtein = SumNullable(totalProtein, item.ProteinG);
                totalCarbs = SumNullable(totalCarbs, item.CarbsG);
                totalFat = SumNullable(totalFat, item.FatG);

                var foodLogItemId = Guid.NewGuid();
                logItems.Add(new FoodLogItem
                {
                    FoodLogItemID = foodLogItemId,
                    FoodLogID = foodLogId,
                    FoodID = item.FoodID is { } matched && retiredFoodIds.Contains(matched) ? null : item.FoodID,
                    Description = TruncateRequired(item.Description, 160),
                    QuantityGrams = grams,
                    EstimatedCalories = item.EstimatedCalories,
                    ProteinG = item.ProteinG,
                    CarbsG = item.CarbsG,
                    FatG = item.FatG,
                    SortOrder = item.SortOrder
                });
                item.FoodLogItemID = foodLogItemId;
            }

            scope.Db.FoodLogs.Add(new FoodLog
            {
                FoodLogID = foodLogId,
                UserID = userId,
                MealID = null,
                DishID = null,
                MealSlotID = null,
                ConsumedAt = DateTime.SpecifyKind(analysis.CreatedAt, DateTimeKind.Utc),
                QuantityGrams = decimal.Round(totalGrams, 2, MidpointRounding.AwayFromZero),
                EstimatedCalories = totalCalories,
                ProteinG = totalProtein,
                CarbsG = totalCarbs,
                FatG = totalFat,
                Source = DomainRules.FoodLogSources.AI,
                ConfirmedByUser = true
            });
            scope.Db.FoodLogItems.AddRange(logItems);

            analysis.Status = "Confirmed";
            analysis.FoodLogID = foodLogId;
            analysis.ConfirmedAt = now;

            try
            {
                await scope.Db.SaveChangesAsync(cancellationToken);
                await scope.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (IsConfirmUniqueViolation(exception))
            {
                // Dispose rolls back; recover the winner's confirmed row below.
                uniqueRace = true;
            }
        }

        if (uniqueRace)
        {
            await using var raced = await _database.BeginAsync(userId, cancellationToken);
            var winner = await raced.Db.FoodPhotoAnalyses.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.AnalysisID == analysisId && item.UserID == userId,
                    cancellationToken);
            if (winner is not null
                && string.Equals(winner.Status, "Confirmed", StringComparison.Ordinal)
                && winner.FoodLogID is not null)
            {
                var recovered = await BuildResponseAsync(
                    raced.Db,
                    userId,
                    winner,
                    accessToken,
                    providerIsLive: false,
                    cancellationToken);
                await raced.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Ok(recovered);
            }

            await raced.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.InvalidRequest,
                "That analysis could not be confirmed because another confirmation finished first. Refresh and try again.");
        }

        await using var readScope = await _database.BeginAsync(userId, cancellationToken);
        var saved = await readScope.Db.FoodPhotoAnalyses.AsNoTracking()
            .SingleAsync(item => item.AnalysisID == analysisId && item.UserID == userId, cancellationToken);
        var response = await BuildResponseAsync(
            readScope.Db,
            userId,
            saved,
            accessToken,
            providerIsLive: false,
            cancellationToken);
        await readScope.CommitAsync(cancellationToken);
        return FoodPhotoResult<FoodPhotoAnalysisResponse>.Ok(response);
    }

    /// <summary>
    /// FR-042. Correct food name and/or portion on a PendingConfirmation analysis.
    /// Does not create a FoodLog. Uses FOR UPDATE so concurrent confirm/correct serialize.
    /// </summary>
    public async Task<FoodPhotoResult<FoodPhotoAnalysisResponse>> CorrectItemsAsync(
        Guid userId,
        Guid analysisId,
        FoodPhotoCorrectionRequest request,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var corrections = request.Items ?? [];
        if (corrections.Count == 0)
        {
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.InvalidRequest,
                "Include at least one food item to correct.");
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(gate.Value);
        }

        await LockAnalysisRowForUpdateAsync(scope.Db, userId, analysisId, cancellationToken);

        var analysis = await scope.Db.FoodPhotoAnalyses
            .SingleOrDefaultAsync(
                item => item.AnalysisID == analysisId && item.UserID == userId,
                cancellationToken);
        if (analysis is null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.NotFound,
                "That food photo analysis was not found.");
        }

        if (string.Equals(analysis.Status, "Confirmed", StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.InvalidRequest,
                "Confirmed analyses cannot be edited. The food is already in your daily log.");
        }

        if (string.Equals(analysis.Status, "Discarded", StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.InvalidRequest,
                "Discarded analyses cannot be edited.");
        }

        if (!string.Equals(analysis.Status, "PendingConfirmation", StringComparison.Ordinal)
            || analysis.FoodLogID is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                FoodPhotoOutcome.InvalidRequest,
                "Only a pending food photo analysis can be corrected.");
        }

        var analysisItems = await scope.Db.FoodPhotoAnalysisItems
            .Where(item => item.AnalysisID == analysisId)
            .ToListAsync(cancellationToken);
        var byId = analysisItems.ToDictionary(item => item.ItemID);
        var seen = new HashSet<Guid>();

        foreach (var correction in corrections)
        {
            if (!seen.Add(correction.ItemId))
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "Each food item can appear only once in a correction request.");
            }

            if (!byId.TryGetValue(correction.ItemId, out var item))
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "One or more food items do not belong to this analysis.");
            }

            if (item.FoodLogItemID is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "That analysis is already linked to a food log and cannot be edited.");
            }

            var descriptionProvided = correction.Description is not null;
            var quantityProvided = correction.QuantityGrams is not null;
            if (!descriptionProvided && !quantityProvided)
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "Each correction must include a food name and/or a portion in grams.");
            }

            var newDescription = descriptionProvided
                ? FoodPhotoNutritionCorrection.NormalizeDescription(correction.Description)
                : item.Description;
            if (string.IsNullOrWhiteSpace(newDescription))
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "Food name cannot be empty.");
            }

            if (newDescription.Length > 160)
            {
                newDescription = newDescription[..160];
            }

            decimal newGrams;
            if (quantityProvided)
            {
                if (!IsValidPositiveGrams(correction.QuantityGrams))
                {
                    await scope.CommitAsync(cancellationToken);
                    return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                        FoodPhotoOutcome.InvalidRequest,
                        "Portion must be a positive number of grams.");
                }

                newGrams = decimal.Round(correction.QuantityGrams!.Value, 2, MidpointRounding.AwayFromZero);
            }
            else if (IsValidPositiveGrams(item.QuantityGrams))
            {
                newGrams = item.QuantityGrams!.Value;
            }
            else
            {
                await scope.CommitAsync(cancellationToken);
                return FoodPhotoResult<FoodPhotoAnalysisResponse>.Fail(
                    FoodPhotoOutcome.InvalidRequest,
                    "Set a positive portion in grams for this food.");
            }

            var previousMacros = new FoodPhotoNutritionCorrection.MacroSet(
                item.EstimatedCalories,
                item.ProteinG,
                item.CarbsG,
                item.FatG);

            // FR-077 Part 9D: new catalog matches name active foods only.
            Food? catalogMatch = await CatalogAvailability.ActiveFoods(scope.Db)
                .Where(food => food.Name.ToLower() == newDescription.ToLower())
                .OrderBy(food => food.Name)
                .FirstOrDefaultAsync(cancellationToken);

            var resolution = FoodPhotoNutritionCorrection.Resolve(
                item.Description,
                item.QuantityGrams,
                previousMacros,
                item.FoodID,
                newDescription,
                newGrams,
                catalogMatch);

            item.Description = newDescription;
            item.QuantityGrams = newGrams;
            item.FoodID = resolution.FoodId;
            item.EstimatedCalories = resolution.Macros.Calories;
            item.ProteinG = resolution.Macros.ProteinG;
            item.CarbsG = resolution.Macros.CarbsG;
            item.FatG = resolution.Macros.FatG;
            item.IsUserCorrected = true;
        }

        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        await using var readScope = await _database.BeginAsync(userId, cancellationToken);
        var saved = await readScope.Db.FoodPhotoAnalyses.AsNoTracking()
            .SingleAsync(item => item.AnalysisID == analysisId && item.UserID == userId, cancellationToken);
        var response = await BuildResponseAsync(
            readScope.Db,
            userId,
            saved,
            accessToken,
            providerIsLive: false,
            cancellationToken);
        await readScope.CommitAsync(cancellationToken);
        return FoodPhotoResult<FoodPhotoAnalysisResponse>.Ok(response);
    }

    private static async Task LockAnalysisRowForUpdateAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid analysisId,
        CancellationToken cancellationToken)
    {
        if (!IsNpgsql(db))
        {
            return;
        }

        // Holds a row lock until the ambient transaction commits/rolls back.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             SELECT "AnalysisID"
             FROM public."FoodPhotoAnalyses"
             WHERE "AnalysisID" = {analysisId}
               AND "UserID" = {userId}
             FOR UPDATE
             """,
            cancellationToken);
    }

    private static bool IsNpgsql(ApplicationDbContext db) =>
        string.Equals(
            db.Database.ProviderName,
            "Npgsql.EntityFrameworkCore.PostgreSQL",
            StringComparison.Ordinal);

    /// <summary>
    /// FoodLogItems require a positive QuantityGrams. Missing/invalid AI grams are not
    /// invented; confirmation is refused until a valid portion exists (FR-042 may later
    /// allow correction — not implemented here).
    /// </summary>
    public static bool TryValidateConfirmableQuantities(
        IReadOnlyList<FoodPhotoAnalysisItem> items,
        out string message)
    {
        foreach (var item in items)
        {
            if (!IsValidPositiveGrams(item.QuantityGrams))
            {
                message =
                    "One or more detected foods are missing a valid portion size in grams, so this analysis cannot be added to your daily log yet. Analyze the photo again for a clearer estimate. Editing portions before confirm is not available yet.";
                return false;
            }
        }

        message = string.Empty;
        return true;
    }

    public static bool IsValidPositiveGrams(decimal? quantityGrams) =>
        quantityGrams is decimal value && value > 0m;

    private static bool IsConfirmUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres
        && postgres.SqlState == PostgresErrorCodes.UniqueViolation
        && (postgres.ConstraintName?.Contains("UX_FoodPhotoAnalyses_FoodLog", StringComparison.Ordinal) == true
            || postgres.ConstraintName?.Contains("UX_FoodPhotoAnalysisItems_FoodLogItem", StringComparison.Ordinal) == true
            || postgres.MessageText.Contains("UX_FoodPhotoAnalyses_FoodLog", StringComparison.Ordinal)
            || postgres.MessageText.Contains("UX_FoodPhotoAnalysisItems_FoodLogItem", StringComparison.Ordinal));

    private async Task<FoodPhotoAnalysisResponse> BuildResponseAsync(
        ApplicationDbContext db,
        Guid userId,
        FoodPhotoAnalysis analysis,
        string accessToken,
        bool providerIsLive,
        CancellationToken cancellationToken)
    {
        var items = await db.FoodPhotoAnalysisItems.AsNoTracking()
            .Where(item => item.AnalysisID == analysis.AnalysisID)
            .OrderBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);
        var media = await db.MediaFiles.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.MediaID == analysis.MediaID && item.UserID == userId,
                cancellationToken);

        string? previewUrl = null;
        DateTimeOffset? expiresAt = null;
        if (media is not null)
        {
            var signed = await _storage.CreateSignedUrlAsync(
                userId,
                accessToken,
                media.StoragePath,
                expiresInSeconds: 900,
                cancellationToken);
            if (signed.Status == BodyPhotoStorageStatus.Success)
            {
                previewUrl = signed.SignedUrl;
                expiresAt = signed.ExpiresAt;
            }
        }

        var access = await BuildAccessAsync(db, userId, cancellationToken);
        return new FoodPhotoAnalysisResponse
        {
            AnalysisId = analysis.AnalysisID,
            MediaId = analysis.MediaID,
            CreatedAt = DateTime.SpecifyKind(analysis.CreatedAt, DateTimeKind.Utc),
            Status = analysis.Status,
            ConfirmedAt = analysis.ConfirmedAt is null
                ? null
                : DateTime.SpecifyKind(analysis.ConfirmedAt.Value, DateTimeKind.Utc),
            FoodLogId = analysis.FoodLogID,
            PreviewUrl = previewUrl,
            PreviewExpiresAt = expiresAt,
            Items = items.Select(item =>
            {
                var source = DeriveNutritionSource(item);
                return new FoodPhotoAnalysisItemResponse
                {
                    ItemId = item.ItemID,
                    Description = item.Description,
                    QuantityGrams = item.QuantityGrams,
                    EstimatedCalories = item.EstimatedCalories,
                    ProteinG = item.ProteinG,
                    CarbsG = item.CarbsG,
                    FatG = item.FatG,
                    IsUserCorrected = item.IsUserCorrected,
                    SortOrder = item.SortOrder,
                    FoodLogItemId = item.FoodLogItemID,
                    NutritionSource = source,
                    NutritionNote = DescribeNutritionSource(source)
                };
            }).ToList(),
            Access = access,
            ProviderIsLive = providerIsLive
        };
    }

    private static string DeriveNutritionSource(FoodPhotoAnalysisItem item)
    {
        if (!item.IsUserCorrected)
        {
            return FoodPhotoNutritionCorrection.SourceAiEstimate;
        }

        if (item.FoodID is not null)
        {
            return FoodPhotoNutritionCorrection.SourceCatalog;
        }

        if (FoodPhotoNutritionCorrection.HasAnyMacro(
                new FoodPhotoNutritionCorrection.MacroSet(
                    item.EstimatedCalories,
                    item.ProteinG,
                    item.CarbsG,
                    item.FatG)))
        {
            return FoodPhotoNutritionCorrection.SourceScaled;
        }

        return FoodPhotoNutritionCorrection.SourceUnavailable;
    }

    private static string? DescribeNutritionSource(string source) => source switch
    {
        FoodPhotoNutritionCorrection.SourceCatalog =>
            "Nutrition uses the food catalog values for this portion.",
        FoodPhotoNutritionCorrection.SourceScaled =>
            "Nutrition was scaled from the previous estimate for this food to match the new portion. It is an estimate, not a lab measurement.",
        FoodPhotoNutritionCorrection.SourceUnavailable =>
            "Nutrition is unavailable for this correction. Use a catalog food name or keep the AI name and change only the portion.",
        FoodPhotoNutritionCorrection.SourceAiEstimate =>
            "Nutrition comes from the AI estimate for the detected portion.",
        _ => null
    };

    private static decimal? SumNullable(decimal? current, decimal? add)
    {
        if (add is null)
        {
            return current;
        }

        return (current ?? 0m) + add.Value;
    }

    private static string TruncateRequired(string? value, int maxLength)
    {
        var text = string.IsNullOrWhiteSpace(value) ? "Food item" : value.Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    /// <summary>FR-077 Part 10: the administrator's settings, read once per request (this service is scoped).</summary>
    private Task<AiFeatureRuntime> RuntimeAsync(CancellationToken cancellationToken) =>
        _runtime ??= _settings is null ? Task.FromResult(AiFeatureRuntime.Default) : _settings.GetAsync(AiFeatures.FoodPhoto, cancellationToken);

    private async Task<FoodPhotoAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var now = _clock.GetUtcNow();
        var plan = await _planAccess.LoadAsync(
            db,
            userId,
            UserLocalCalendar.Today(now, timeZone),
            cancellationToken);
        var feature = plan.For(DomainRules.Features.FoodPhotoAnalysis);
        var (monthStartUtc, monthEndUtcExclusive) = UserLocalCalendar.MonthUtcRange(now, timeZone);
        var used = await CountSuccessfulAnalysesAsync(
            db,
            userId,
            monthStartUtc,
            monthEndUtcExclusive,
            cancellationToken);
        var unlimited = string.Equals(feature.AccessMode, DomainRules.AccessModes.Included, StringComparison.Ordinal);
        var available = feature.IsAvailable;
        int? remaining = null;
        var canAnalyze = false;
        string? message = null;

        if (!available)
        {
            canAnalyze = false;
            message = "Food photo analysis is not included on your current plan.";
        }
        else if (unlimited)
        {
            canAnalyze = true;
        }
        else if (feature.UsageLimit is int limit)
        {
            remaining = Math.Max(0, limit - used);
            canAnalyze = used < limit;
            if (!canAnalyze)
            {
                message =
                    "You've used this month's Free food photo analysis allowance. More analyses need Premium. Premium can't be bought in the app yet.";
            }
        }
        else
        {
            canAnalyze = true;
            message =
                "Free food photo analysis is limited by your plan. No numeric monthly allowance is configured yet.";
        }

        return new FoodPhotoAccessResponse
        {
            PlanCode = plan.PlanCode,
            IsPremium = plan.IsPremium,
            CanAnalyze = canAnalyze,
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

    private static Task<int> CountSuccessfulAnalysesAsync(
        ApplicationDbContext db,
        Guid userId,
        DateTime monthStartUtc,
        DateTime monthEndUtcExclusive,
        CancellationToken cancellationToken) =>
        db.FoodPhotoAnalyses.AsNoTracking()
            .CountAsync(
                item => item.UserID == userId
                    && (item.Status == "PendingConfirmation" || item.Status == "Confirmed")
                    && item.CreatedAt >= monthStartUtc
                    && item.CreatedAt < monthEndUtcExclusive,
                cancellationToken);

    private static async Task<FoodPhotoOutcome?> EnsureUserAsync(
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
            return FoodPhotoOutcome.NotFound;
        }

        return string.Equals(role, DomainRules.Roles.User, StringComparison.Ordinal)
            ? null
            : FoodPhotoOutcome.NotRegularUser;
    }

    private static string? Truncate(string? value, int length) =>
        string.IsNullOrEmpty(value) || value.Length <= length ? value : value[..length] + "…";

    private static string DescribeInvalid(FoodPhotoInvalidReason reason) => reason switch
    {
        FoodPhotoInvalidReason.EmptyFile => "Choose a food photo first.",
        FoodPhotoInvalidReason.TooLarge => "Keep food photos under 5 MB.",
        FoodPhotoInvalidReason.UnsupportedType => "Use a JPEG, PNG, or WebP food photo.",
        FoodPhotoInvalidReason.ContentMismatch => "That file does not look like a supported image.",
        _ => "That food photo is not valid."
    };
}
