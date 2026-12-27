using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Nutrition;
using SmartNutrition.Models.Planning;
using SmartNutrition.Nutrition;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-025 adaptive meal plans with the FR-052–FR-055 next-plan cycle.
/// JWT subject owns every questionnaire and plan. AdaptationLevel comes from
/// PlanEntitlements.AdaptiveMealPlan (Basic Free / Advanced Premium).
/// </summary>
public sealed class AdaptiveMealPlanService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> GenerateGates = new();

    private readonly IUserDatabase _database;
    private readonly INutritionAssessmentService _assessments;
    private readonly MealPlanService _mealPlans;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;

    public AdaptiveMealPlanService(
        IUserDatabase database,
        INutritionAssessmentService assessments,
        MealPlanService mealPlans,
        TimeProvider clock,
        IPlanAccessLoader planAccess)
    {
        _database = database;
        _assessments = assessments;
        _mealPlans = mealPlans;
        _clock = clock;
        _planAccess = planAccess;
    }

    public async Task<MealPlanResult<PlanningReviewStatusResponse>> GetReviewStatusAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            return MealPlanResult<PlanningReviewStatusResponse>.Fail(access.Value);
        }

        var status = await EnsurePeriodReviewAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<PlanningReviewStatusResponse>.Ok(status);
    }

    public async Task<MealPlanResult<PlanningQuestionnaireResponse>> GetQuestionnaireAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(access.Value);
        }

        var review = await EnsurePeriodReviewAsync(scope.Db, userId, cancellationToken);
        if (!review.ReviewRequired || review.QuestionnaireId is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.NotFound,
                "There is no planning questionnaire to complete right now.");
        }

        var questionnaire = await scope.Db.PlanQuestionnaires
            .SingleAsync(item => item.QuestionnaireID == review.QuestionnaireId.Value, cancellationToken);
        var response = await BuildQuestionnaireResponseAsync(scope.Db, userId, questionnaire, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<PlanningQuestionnaireResponse>.Ok(response);
    }

    public async Task<MealPlanResult<PlanningQuestionnaireResponse>> AnswerAsync(
        Guid userId,
        string questionCode,
        string? answerText,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(questionCode))
        {
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose a question to answer.");
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(access.Value);
        }

        var review = await EnsurePeriodReviewAsync(scope.Db, userId, cancellationToken);
        if (!review.ReviewRequired || review.QuestionnaireId is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.NotFound,
                "There is no planning questionnaire to complete right now.");
        }

        var questionnaire = await scope.Db.PlanQuestionnaires
            .SingleAsync(item => item.QuestionnaireID == review.QuestionnaireId.Value, cancellationToken);
        if (questionnaire.Status == "Completed")
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That questionnaire is already completed.");
        }

        var definitions = await SelectQuestionsAsync(scope.Db, userId, questionnaire, cancellationToken);
        var definition = definitions.FirstOrDefault(item =>
            string.Equals(item.Code, questionCode.Trim(), StringComparison.Ordinal));
        if (definition is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "That question is not part of your questionnaire.");
        }

        var normalized = NormalizeAnswer(definition, answerText);
        if (normalized is null && definition.Required)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Provide an answer for that question.");
        }

        if (normalized is null)
        {
            var existingOptional = await scope.Db.PlanQuestionnaireAnswers
                .SingleOrDefaultAsync(
                    item => item.QuestionnaireID == questionnaire.QuestionnaireID
                        && item.QuestionCode == definition.Code,
                    cancellationToken);
            if (existingOptional is not null)
            {
                scope.Db.PlanQuestionnaireAnswers.Remove(existingOptional);
            }
        }
        else
        {
            var existing = await scope.Db.PlanQuestionnaireAnswers
                .SingleOrDefaultAsync(
                    item => item.QuestionnaireID == questionnaire.QuestionnaireID
                        && item.QuestionCode == definition.Code,
                    cancellationToken);
            if (existing is null)
            {
                scope.Db.PlanQuestionnaireAnswers.Add(new PlanQuestionnaireAnswer
                {
                    AnswerID = Guid.NewGuid(),
                    QuestionnaireID = questionnaire.QuestionnaireID,
                    QuestionCode = definition.Code,
                    QuestionKind = definition.Kind,
                    AnswerText = normalized
                });
            }
            else
            {
                existing.AnswerText = normalized;
                existing.QuestionKind = definition.Kind;
            }
        }

        await scope.Db.SaveChangesAsync(cancellationToken);
        var response = await BuildQuestionnaireResponseAsync(scope.Db, userId, questionnaire, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<PlanningQuestionnaireResponse>.Ok(response);
    }

    public async Task<MealPlanResult<PlanningQuestionnaireResponse>> CompleteQuestionnaireAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(access.Value);
        }

        var review = await EnsurePeriodReviewAsync(scope.Db, userId, cancellationToken);
        if (!review.ReviewRequired || review.QuestionnaireId is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.NotFound,
                "There is no planning questionnaire to complete right now.");
        }

        var questionnaire = await scope.Db.PlanQuestionnaires
            .SingleAsync(item => item.QuestionnaireID == review.QuestionnaireId.Value, cancellationToken);
        if (questionnaire.Status == "Completed")
        {
            var already = await BuildQuestionnaireResponseAsync(scope.Db, userId, questionnaire, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Ok(already);
        }

        var definitions = await SelectQuestionsAsync(scope.Db, userId, questionnaire, cancellationToken);
        var answers = await scope.Db.PlanQuestionnaireAnswers.AsNoTracking()
            .Where(item => item.QuestionnaireID == questionnaire.QuestionnaireID)
            .ToListAsync(cancellationToken);
        var missing = definitions
            .Where(item => item.Required)
            .Where(item => !answers.Any(answer =>
                answer.QuestionCode == item.Code && !string.IsNullOrWhiteSpace(answer.AnswerText)))
            .Select(item => item.Code)
            .ToList();
        if (missing.Count > 0)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<PlanningQuestionnaireResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Answer every required question before finishing the questionnaire.");
        }

        questionnaire.Status = "Completed";
        questionnaire.CompletedAt = _clock.GetUtcNow().UtcDateTime;
        await scope.Db.SaveChangesAsync(cancellationToken);
        var response = await BuildQuestionnaireResponseAsync(scope.Db, userId, questionnaire, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<PlanningQuestionnaireResponse>.Ok(response);
    }

    public async Task<MealPlanResult<AdaptiveMealPlanResponse>> GenerateNextAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var gate = GenerateGates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await GenerateNextCoreAsync(userId, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<MealPlanResult<AdaptiveMealPlanResponse>> GenerateNextCoreAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var readiness = await _assessments.GetReadinessAsync(userId, cancellationToken);
        switch (readiness.Outcome)
        {
            case NutritionAssessmentOutcome.NotRegularUser:
                return MealPlanResult<AdaptiveMealPlanResponse>.Fail(MealPlanOutcome.NotRegularUser);
            case NutritionAssessmentOutcome.NotFound:
                return MealPlanResult<AdaptiveMealPlanResponse>.Blocked(NutritionAssessmentReview.FindPlanBlockers(
                    profileComplete: false,
                    hasAssessment: false,
                    assessmentOutdated: false,
                    requiresDietitianConsultation: false));
        }

        var gate = readiness.Value!;
        if (!gate.CanGeneratePlan || gate.LatestAssessment is null)
        {
            return MealPlanResult<AdaptiveMealPlanResponse>.Blocked(gate.PlanBlockers);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        await UserWriteLock.AcquireAsync(scope.Db, userId, cancellationToken);
        var userAccess = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (userAccess is not null)
        {
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(userAccess.Value);
        }

        var review = await EnsurePeriodReviewAsync(scope.Db, userId, cancellationToken);
        if (review.QuestionnaireId is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(
                MealPlanOutcome.NotFound,
                "Complete a planning period before generating the next adaptive plan.");
        }

        var questionnaire = await scope.Db.PlanQuestionnaires
            .SingleAsync(item => item.QuestionnaireID == review.QuestionnaireId.Value, cancellationToken);
        if (questionnaire.Status != "Completed")
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Finish the planning questionnaire before generating the next plan.");
        }

        if (questionnaire.ResultingPlanID is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(
                MealPlanOutcome.Conflict,
                "A next plan was already generated from this questionnaire.");
        }

        if (questionnaire.PreviousPlanID is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Adaptive next plans require a completed previous planning period.");
        }

        var previous = await scope.Db.MealPlans
            .SingleAsync(item => item.PlanID == questionnaire.PreviousPlanID.Value && item.UserID == userId, cancellationToken);
        if (previous.Status != "Completed")
        {
            previous.Status = "Completed";
        }

        var profile = await scope.Db.UserProfiles
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (profile is null)
        {
            return MealPlanResult<AdaptiveMealPlanResponse>.Blocked(gate.PlanBlockers);
        }

        var today = Today(profile.TimeZone);
        var answers = await scope.Db.PlanQuestionnaireAnswers.AsNoTracking()
            .Where(item => item.QuestionnaireID == questionnaire.QuestionnaireID)
            .ToDictionaryAsync(item => item.QuestionCode, item => item.AnswerText, cancellationToken);

        var days = ParsePeriodDays(answers.GetValueOrDefault(AdaptiveMealPlanQuestions.PeriodDays));
        if (days is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                $"Choose a plan length of {string.Join(", ", MealPlanRules.SupportedPeriods)} days.");
        }

        var end = today.AddDays(days.Value - 1);
        var overlapping = await scope.Db.MealPlans.AsNoTracking()
            .AnyAsync(
                plan => plan.UserID == userId
                    && plan.Status != "Completed"
                    && plan.Status != DomainRules.PlanStatuses.Expired
                    && plan.PlanID != previous.PlanID
                    && plan.StartDate <= end
                    && plan.EndDate >= today,
                cancellationToken);
        if (overlapping)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(
                MealPlanOutcome.Conflict,
                "You already have a meal plan for these dates.");
        }

        var assessment = gate.LatestAssessment;
        var mealsPerDay = profile.PreferredMealsPerDay;
        if (string.Equals(answers.GetValueOrDefault(AdaptiveMealPlanQuestions.KeepMealPattern), "no", StringComparison.OrdinalIgnoreCase)
            && mealsPerDay is 3 or null)
        {
            // Keep the stored preference; "no" alone does not invent a new meals-per-day value.
            mealsPerDay = profile.PreferredMealsPerDay;
        }

        var plannerProfile = await MealPlanService.BuildPlannerProfileAsync(
            scope.Db,
            userId,
            assessment.CalorieTarget,
            assessment.ProteinTargetG,
            assessment.WaterTargetMl,
            mealsPerDay,
            cancellationToken);

        var adaptationAccess = await LoadAdaptationAccessAsync(scope.Db, userId, today, cancellationToken);
        var catalog = await MealPlanService.LoadOfferableCatalogAsync(scope.Db, cancellationToken);
        var hints = await BuildAdaptationHintsAsync(
            scope.Db,
            userId,
            previous,
            adaptationAccess.AdaptationLevel,
            answers,
            catalog,
            profile.WeightKg,
            cancellationToken);
        // FR-010. Later Home plans rank by the same saved budget and real prices as the first plan.
        var budget = await MealPlanService.LoadBudgetRankingAsync(scope.Db, profile, catalog, today, cancellationToken);
        var generation = MealPlanGenerator.Generate(
            plannerProfile,
            catalog,
            today,
            days.Value,
            HashCode.Combine(userId, previous.PlanID, questionnaire.QuestionnaireID),
            hints,
            budget);
        if (!generation.Succeeded)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AdaptiveMealPlanResponse>.NoSuitableMeals(generation.UnfilledSlotTypes);
        }

        var plan = new MealPlan
        {
            PlanID = Guid.NewGuid(),
            UserID = userId,
            AssessmentID = assessment.AssessmentId,
            StartDate = today,
            EndDate = end,
            Status = "Active",
            AdaptationLevel = adaptationAccess.AdaptationLevel
        };
        scope.Db.MealPlans.Add(plan);

        foreach (var day in generation.Days!)
        {
            var planDay = new PlanDay
            {
                PlanDayID = Guid.NewGuid(),
                PlanID = plan.PlanID,
                PlanDate = day.Date,
                IsFlexibleDay = false,
                WaterTargetMl = day.WaterTargetMl > 0 ? day.WaterTargetMl : null
            };
            scope.Db.PlanDays.Add(planDay);

            foreach (var slot in day.Slots)
            {
                var mealSlot = new MealSlot
                {
                    SlotID = Guid.NewGuid(),
                    PlanDayID = planDay.PlanDayID,
                    SlotType = slot.SlotType,
                    PreparationMode = "Home",
                    Status = "Planned"
                };
                scope.Db.MealSlots.Add(mealSlot);

                for (var rank = 0; rank < slot.OptionMealIds.Count; rank++)
                {
                    scope.Db.MealOptions.Add(new MealOption
                    {
                        SlotID = mealSlot.SlotID,
                        MealID = slot.OptionMealIds[rank],
                        OptionRank = (short)(rank + 1)
                    });
                }
            }

            // FR-044. Same water occasion seeding as basic plan generation.
            MealPlanService.SeedWaterOccasions(
                scope.Db,
                planDay.PlanDayID,
                WaterOccasionSchedule.ResolveTargetMl(planDay.WaterTargetMl, assessment.WaterTargetMl));
        }

        questionnaire.ResultingPlanID = plan.PlanID;
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var planResult = await _mealPlans.GetCurrentAsync(userId, cancellationToken);
        if (planResult.Outcome != MealPlanOutcome.Success || planResult.Value is null)
        {
            return MealPlanResult<AdaptiveMealPlanResponse>.Fail(
                MealPlanOutcome.NotFound,
                "The next plan was saved but could not be loaded.");
        }

        return MealPlanResult<AdaptiveMealPlanResponse>.Ok(new AdaptiveMealPlanResponse
        {
            Plan = planResult.Value,
            AdaptationLevel = adaptationAccess.AdaptationLevel,
            AdaptationReasons = hints.Reasons,
            Access = adaptationAccess
        });
    }

    private async Task<PlanningReviewStatusResponse> EnsurePeriodReviewAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var pendingQuery = db.PlanQuestionnaires.AsNoTracking()
            .Where(item => item.UserID == userId && item.Status == "Pending" && item.PreviousPlanID != null)
            .OrderByDescending(item => item.CreatedAt)
            .Take(1);
        var awaitingQuery = db.PlanQuestionnaires.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.Status == "Completed"
                && item.PreviousPlanID != null
                && item.ResultingPlanID == null)
            .OrderByDescending(item => item.CompletedAt)
            .Take(1);

        // NFR-002: one database trip. The day in the user's time zone is at most one after the UTC day.
        var latest = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime).AddDays(1);
        var batch = new QueryBatch(db);
        var timeZoneRead = batch.Add(
            db.UserProfiles.AsNoTracking().Where(item => item.UserID == userId).Select(item => item.TimeZone),
            row => row.IsDBNull(0) ? null : row.GetString(0));
        var endDatesRead = batch.Add(
            db.MealPlans.AsNoTracking()
                .Where(plan => plan.UserID == userId && plan.Status == "Active" && plan.EndDate < latest)
                .Select(plan => plan.EndDate),
            row => row.GetFieldValue<DateOnly>(0));
        var pendingRead = batch.Add(pendingQuery);
        var awaitingRead = batch.Add(awaitingQuery);
        await batch.ExecuteAsync(cancellationToken);
        var pending = pendingRead.Rows.SingleOrDefault();
        var completedAwaitingGenerate = awaitingRead.Rows.SingleOrDefault();
        var today = Today(timeZoneRead.Rows.SingleOrDefault());
        var access = await LoadAdaptationAccessAsync(db, userId, today, cancellationToken);

        if (endDatesRead.Rows.Any(endDate => endDate < today))
        {
            await CompleteEndedPlanAsync(db, userId, today, cancellationToken);
            pending = await pendingQuery.SingleOrDefaultAsync(cancellationToken);
            completedAwaitingGenerate = await awaitingQuery.SingleOrDefaultAsync(cancellationToken);
        }

        if (pending is not null)
        {
            DateOnly? previousEnd = null;
            if (pending.PreviousPlanID is Guid previousId)
            {
                previousEnd = await db.MealPlans.AsNoTracking()
                    .Where(plan => plan.PlanID == previousId)
                    .Select(plan => (DateOnly?)plan.EndDate)
                    .SingleOrDefaultAsync(cancellationToken);
            }

            return new PlanningReviewStatusResponse
            {
                ReviewRequired = true,
                MainAppLocked = true,
                QuestionnaireCompleted = false,
                CanGenerate = false,
                QuestionnaireId = pending.QuestionnaireID,
                PreviousPlanId = pending.PreviousPlanID,
                PreviousPlanEndDate = previousEnd,
                Access = access,
                Message = "Your planning period has ended. Complete the next-plan questionnaire to continue."
            };
        }

        if (completedAwaitingGenerate is not null)
        {
            DateOnly? previousEnd = null;
            if (completedAwaitingGenerate.PreviousPlanID is Guid previousId)
            {
                previousEnd = await db.MealPlans.AsNoTracking()
                    .Where(plan => plan.PlanID == previousId)
                    .Select(plan => (DateOnly?)plan.EndDate)
                    .SingleOrDefaultAsync(cancellationToken);
            }

            return new PlanningReviewStatusResponse
            {
                ReviewRequired = true,
                MainAppLocked = true,
                QuestionnaireCompleted = true,
                CanGenerate = true,
                QuestionnaireId = completedAwaitingGenerate.QuestionnaireID,
                PreviousPlanId = completedAwaitingGenerate.PreviousPlanID,
                PreviousPlanEndDate = previousEnd,
                Access = access,
                Message = "Your questionnaire is complete. Generate your next adaptive meal plan to continue."
            };
        }

        return new PlanningReviewStatusResponse
        {
            ReviewRequired = false,
            MainAppLocked = false,
            QuestionnaireCompleted = false,
            CanGenerate = false,
            Access = access
        };
    }

    private async Task CompleteEndedPlanAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var expired = await db.MealPlans
            .Where(plan => plan.UserID == userId
                && plan.Status == "Active"
                && plan.EndDate < today)
            .OrderByDescending(plan => plan.EndDate)
            .ThenByDescending(plan => plan.PlanID)
            .FirstOrDefaultAsync(cancellationToken);

        if (expired is not null)
        {
            expired.Status = "Completed";
            await db.SaveChangesAsync(cancellationToken);

            var pendingForExpired = await db.PlanQuestionnaires
                .AnyAsync(
                    item => item.UserID == userId
                        && item.PreviousPlanID == expired.PlanID
                        && item.Status == "Pending",
                    cancellationToken);
            if (!pendingForExpired
                && !await db.PlanQuestionnaires.AnyAsync(
                    item => item.UserID == userId
                        && item.PreviousPlanID == expired.PlanID
                        && item.Status == "Completed"
                        && item.ResultingPlanID != null,
                    cancellationToken))
            {
                // Create one pending questionnaire for this completed period (FR-052 / FR-053).
                if (!await db.PlanQuestionnaires.AnyAsync(
                        item => item.UserID == userId
                            && item.PreviousPlanID == expired.PlanID,
                        cancellationToken))
                {
                    db.PlanQuestionnaires.Add(new PlanQuestionnaire
                    {
                        QuestionnaireID = Guid.NewGuid(),
                        UserID = userId,
                        PreviousPlanID = expired.PlanID,
                        Status = "Pending",
                        CreatedAt = _clock.GetUtcNow().UtcDateTime
                    });
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
        }
    }

    private async Task<PlanningQuestionnaireResponse> BuildQuestionnaireResponseAsync(
        ApplicationDbContext db,
        Guid userId,
        PlanQuestionnaire questionnaire,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var access = await LoadAdaptationAccessAsync(db, userId, Today(timeZone), cancellationToken);
        var definitions = await SelectQuestionsAsync(db, userId, questionnaire, cancellationToken);
        var answers = await db.PlanQuestionnaireAnswers.AsNoTracking()
            .Where(item => item.QuestionnaireID == questionnaire.QuestionnaireID)
            .ToDictionaryAsync(item => item.QuestionCode, item => item.AnswerText, cancellationToken);

        var questions = definitions.Select(item => new PlanningQuestionResponse
        {
            QuestionCode = item.Code,
            QuestionKind = item.Kind,
            Prompt = item.Prompt,
            InputType = item.InputType,
            Choices = item.Choices,
            AnswerText = answers.GetValueOrDefault(item.Code),
            Required = item.Required
        }).ToList();

        var currentIndex = questions.FindIndex(item => string.IsNullOrWhiteSpace(item.AnswerText) && item.Required);
        if (currentIndex < 0)
        {
            currentIndex = questions.FindIndex(item => string.IsNullOrWhiteSpace(item.AnswerText));
        }

        if (currentIndex < 0)
        {
            currentIndex = Math.Max(0, questions.Count - 1);
        }

        IReadOnlyList<string> preview = [];
        if (questionnaire.PreviousPlanID is Guid previousId)
        {
            var previous = await db.MealPlans.AsNoTracking()
                .SingleOrDefaultAsync(item => item.PlanID == previousId && item.UserID == userId, cancellationToken);
            if (previous is not null)
            {
                var profileWeight = await db.UserProfiles.AsNoTracking()
                    .Where(item => item.UserID == userId)
                    .Select(item => item.WeightKg)
                    .SingleOrDefaultAsync(cancellationToken);
                preview = (await BuildAdaptationHintsAsync(
                    db,
                    userId,
                    previous,
                    access.AdaptationLevel,
                    answers,
                    await MealPlanService.LoadOfferableCatalogAsync(db, cancellationToken),
                    profileWeight,
                    cancellationToken)).Reasons;
            }
        }

        return new PlanningQuestionnaireResponse
        {
            QuestionnaireId = questionnaire.QuestionnaireID,
            Status = questionnaire.Status,
            Completed = questionnaire.Status == "Completed",
            CurrentIndex = currentIndex,
            Questions = questions,
            Access = access,
            AdaptationReasonsPreview = preview
        };
    }

    private async Task<IReadOnlyList<AdaptiveMealPlanQuestions.QuestionDefinition>> SelectQuestionsAsync(
        ApplicationDbContext db,
        Guid userId,
        PlanQuestionnaire questionnaire,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var access = await LoadAdaptationAccessAsync(db, userId, Today(timeZone), cancellationToken);
        var selected = new List<AdaptiveMealPlanQuestions.QuestionDefinition>(AdaptiveMealPlanQuestions.Core);

        // Basic Free: core only. Advanced Premium: add dynamic questions when data exists (BR-016).
        if (access.IsAdvanced && questionnaire.PreviousPlanID is Guid previousId)
        {
            var previous = await db.MealPlans.AsNoTracking()
                .SingleOrDefaultAsync(item => item.PlanID == previousId, cancellationToken);
            if (previous is not null)
            {
                var selectedCount = await (
                    from slot in db.MealSlots.AsNoTracking()
                    join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
                    where day.PlanID == previous.PlanID && slot.SelectedMealID != null
                    select slot.SlotID).CountAsync(cancellationToken);
                if (selectedCount > 0)
                {
                    selected.Add(AdaptiveMealPlanQuestions.DynamicCatalog.Single(item =>
                        item.Code == AdaptiveMealPlanQuestions.PreferVariety));
                }

                var activityCount = await db.ActivityLogs.AsNoTracking()
                    .CountAsync(
                        item => item.UserID == userId
                            && item.ActivityDate >= previous.StartDate
                            && item.ActivityDate <= previous.EndDate,
                        cancellationToken);
                if (activityCount > 0)
                {
                    selected.Add(AdaptiveMealPlanQuestions.DynamicCatalog.Single(item =>
                        item.Code == AdaptiveMealPlanQuestions.BusySchedule));
                }

                var progressCount = await db.ProgressRecords.AsNoTracking()
                    .CountAsync(
                        item => item.UserID == userId
                            && item.RecordedOn >= previous.StartDate
                            && item.RecordedOn <= previous.EndDate,
                        cancellationToken);
                if (progressCount > 0)
                {
                    selected.Add(AdaptiveMealPlanQuestions.DynamicCatalog.Single(item =>
                        item.Code == AdaptiveMealPlanQuestions.GoalCheckIn));
                }
            }
        }

        return selected;
    }

    private async Task<AdaptationHints> BuildAdaptationHintsAsync(
        ApplicationDbContext db,
        Guid userId,
        MealPlan previous,
        string adaptationLevel,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyList<PlannerMeal> catalog,
        decimal? profileWeightKg,
        CancellationToken cancellationToken)
    {
        var reasons = new List<string>
        {
            "Using your current profile and nutrition assessment targets.",
            "Respecting your recorded allergies, dietary preferences, and dislikes."
        };

        var previousSelected = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            where day.PlanID == previous.PlanID && slot.SelectedMealID != null
            select slot.SelectedMealID!.Value).Distinct().ToListAsync(cancellationToken);

        if (previousSelected.Count > 0)
        {
            reasons.Add("Considering meals you selected in the previous plan for variety.");
        }
        else
        {
            reasons.Add("Previous plan selections were limited, so variety uses the meal catalog filters only.");
        }

        var isAdvanced = string.Equals(adaptationLevel, "Advanced", StringComparison.Ordinal);
        var strongerVariety = isAdvanced;
        var emphasizeCuisine = isAdvanced;

        if (!string.IsNullOrWhiteSpace(answers.GetValueOrDefault(AdaptiveMealPlanQuestions.UpcomingPreferences)))
        {
            reasons.Add("Including your stated preferences for the upcoming period.");
        }

        // FR-051. The previous period's history shapes the next plan for every user.
        var slotHistory = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            where day.PlanID == previous.PlanID && (slot.Status == "Completed" || slot.Status == "Skipped")
            select new { slot.Status, slot.SlotType, slot.SelectedMealID }).ToListAsync(cancellationToken);
        var meals = slotHistory.Where(item => item.SlotType != "Drink").ToList();
        var drinks = slotHistory.Where(item => item.SlotType == "Drink").ToList();
        var completedMealIds = slotHistory
            .Where(item => item.Status == "Completed" && item.SelectedMealID != null)
            .Select(item => item.SelectedMealID!.Value)
            .ToHashSet();
        var skippedMealIds = slotHistory
            .Where(item => item.Status == "Skipped" && item.SelectedMealID != null)
            .Select(item => item.SelectedMealID!.Value)
            .Where(id => !completedMealIds.Contains(id))
            .ToHashSet();
        if (meals.Count(item => item.Status == "Skipped") > meals.Count(item => item.Status == "Completed"))
        {
            strongerVariety = true;
        }

        var periodStart = previous.StartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var periodEnd = previous.EndDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var waterLogged = await db.WaterLogs.AsNoTracking()
            .Where(item => item.UserID == userId && item.ConsumedAt >= periodStart && item.ConsumedAt < periodEnd)
            .SumAsync(item => (int?)item.AmountMl, cancellationToken) ?? 0;
        var waterTarget = await db.PlanDays.AsNoTracking()
            .Where(day => day.PlanID == previous.PlanID)
            .SumAsync(day => (int?)day.WaterTargetMl, cancellationToken) ?? 0;
        var activity = await db.ActivityLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ActivityDate >= previous.StartDate
                && item.ActivityDate <= previous.EndDate)
            .Select(item => new { item.ActivityType, item.Steps })
            .ToListAsync(cancellationToken);
        var weights = await db.ProgressRecords.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.RecordedOn >= previous.StartDate
                && item.RecordedOn <= previous.EndDate
                && item.WeightKg != null)
            .OrderBy(item => item.RecordedOn)
            .Select(item => item.WeightKg!.Value)
            .ToListAsync(cancellationToken);

        var history = NextPlanHistory.Describe(
            new NextPlanHistory.PeriodSummary(
                CompletedMeals: meals.Count(item => item.Status == "Completed"),
                SkippedMeals: meals.Count(item => item.Status == "Skipped"),
                CompletedDrinks: drinks.Count(item => item.Status == "Completed"),
                SkippedDrinks: drinks.Count(item => item.Status == "Skipped"),
                WaterLoggedMl: waterLogged,
                WaterTargetMl: waterTarget,
                Workouts: activity.Count(item => item.ActivityType != "Steps"),
                Steps: activity.Where(item => item.ActivityType == "Steps").Sum(item => item.Steps ?? 0),
                FirstWeightKg: weights.Count > 0 ? weights[0] : null,
                LastWeightKg: weights.Count > 0 ? weights[^1] : null,
                ProfileWeightKg: profileWeightKg),
            isAdvanced);
        reasons.AddRange(history.Reasons);
        reasons.AddRange(history.Suggestions);

        var desiredMealIds = NextPlanHistory.MatchDesiredMeals(
            answers.GetValueOrDefault(AdaptiveMealPlanQuestions.DesiredMeals),
            catalog);
        if (desiredMealIds.Count > 0)
        {
            reasons.Add($"Favoring {desiredMealIds.Count} meal(s) that match what you asked for.");
        }
        else if (!string.IsNullOrWhiteSpace(answers.GetValueOrDefault(AdaptiveMealPlanQuestions.DesiredMeals)))
        {
            reasons.Add("No catalog meals matched the meals you asked for, so they could not be added.");
        }

        if (isAdvanced)
        {

            emphasizeCuisine = true;
            reasons.Add("Applying advanced personalization from your Premium adaptive meal plan access.");
        }
        else
        {
            reasons.Add("Applying basic adaptive personalization for your Free plan.");
        }

        if (string.Equals(answers.GetValueOrDefault(AdaptiveMealPlanQuestions.PreferVariety), "yes", StringComparison.OrdinalIgnoreCase))
        {
            strongerVariety = true;
            reasons.Add("You asked to avoid repeating previously selected meals when possible.");
        }

        if (string.Equals(answers.GetValueOrDefault(AdaptiveMealPlanQuestions.BusySchedule), "yes", StringComparison.OrdinalIgnoreCase))
        {
            strongerVariety = true;
            reasons.Add("You marked the upcoming period as busier, so variety is increased where the catalog allows.");
        }

        if (string.Equals(answers.GetValueOrDefault(AdaptiveMealPlanQuestions.GoalCheckIn), "yes", StringComparison.OrdinalIgnoreCase))
        {
            emphasizeCuisine = true;
            reasons.Add("Keeping emphasis on your current nutrition goal and preferred cuisines.");
        }

        return new AdaptationHints(
            AdaptationLevel: adaptationLevel,
            PreviousSelectedMealIds: previousSelected.ToHashSet(),
            StrongerVariety: strongerVariety,
            EmphasizeCuisineMatch: emphasizeCuisine,
            Reasons: reasons,
            CompletedMealIds: completedMealIds,
            SkippedMealIds: skippedMealIds,
            DesiredMealIds: desiredMealIds,
            EmphasizeProtein: history.EmphasizeProtein);
    }

    private async Task<AdaptiveAccessResponse> LoadAdaptationAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var plan = await _planAccess.LoadAsync(db, userId, today, cancellationToken);
        var feature = plan.For(DomainRules.Features.AdaptiveMealPlan);
        var advanced = string.Equals(feature.AccessMode, DomainRules.AccessModes.Advanced, StringComparison.Ordinal);
        var level = advanced ? "Advanced" : "Basic";
        return new AdaptiveAccessResponse
        {
            PlanCode = plan.PlanCode,
            IsPremium = plan.IsPremium,
            AdaptationLevel = level,
            IsAdvanced = advanced,
            Message = advanced
                ? null
                : "Advanced adaptive personalization is available on Premium. Premium can't be bought in the app yet."
        };
    }

    private static string? NormalizeAnswer(AdaptiveMealPlanQuestions.QuestionDefinition definition, string? answerText)
    {
        var text = answerText?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }

        if (definition.Choices is { Count: > 0 })
        {
            var match = definition.Choices.FirstOrDefault(choice =>
                string.Equals(choice, text, StringComparison.OrdinalIgnoreCase));
            return match;
        }

        return text.Length > 500 ? text[..500] : text;
    }

    private static int? ParsePeriodDays(string? answer)
    {
        if (!int.TryParse(answer, out var days))
        {
            return null;
        }

        return MealPlanRules.IsSupportedPeriod(days) ? days : null;
    }

    private DateOnly Today(string? timeZoneId)
    {
        var zone = FindZone(timeZoneId);
        var localNow = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), zone);
        return DateOnly.FromDateTime(localNow.DateTime);
    }

    private static TimeZoneInfo FindZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    private static async Task<MealPlanOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => user.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return MealPlanOutcome.NotFound;
        }

        return string.Equals(role, "User", StringComparison.Ordinal)
            ? null
            : MealPlanOutcome.NotRegularUser;
    }
}
