namespace SmartNutrition.Deletion;

// Parameter name is @userId or @now. Statements run in array order.
public static class DeletionSql
{
    public const string Claim = """
        UPDATE public."AccountDeletionRequests" AS target
        SET "Status" = 'Processing',
            "ProcessingStartedAt" = @now
        WHERE target."DeletionRequestID" = (
            SELECT candidate."DeletionRequestID"
            FROM public."AccountDeletionRequests" AS candidate
            WHERE candidate."ReviewedForProcessing" = TRUE
              AND candidate."UserID" IS NOT NULL
              AND candidate."ScheduledDeletionAt" IS NOT NULL
              AND candidate."ScheduledDeletionAt" <= @now
              AND (
                    candidate."Status" IN ('Pending', 'Failed')
                    OR (
                        candidate."Status" = 'Processing'
                        AND candidate."ProcessingStartedAt" IS NOT NULL
                        AND candidate."ProcessingStartedAt" <= (@now - INTERVAL '1 hour')
                    )
                  )
            ORDER BY candidate."ScheduledDeletionAt"
            FOR UPDATE SKIP LOCKED
            LIMIT 1
        )
        RETURNING
            target."DeletionRequestID",
            target."UserID",
            target."Status",
            target."ReviewedForProcessing",
            target."ScheduledDeletionAt",
            target."ReminderSentAt",
            target."ProgressCheckpoint"
        """;

    public static readonly string[] DeferredUntilStorage =
    [
        "MediaFiles",
        "BodyPhotoStorageCleanups",
        "BodyAssessments",
        "ProgressRecords"
    ];

    public static IReadOnlyList<string> PersonalStatements { get; } =
        DeletionOrder.PersonalTables
            .Where(table => !DeferredUntilStorage.Contains(table, StringComparer.Ordinal))
            .Select(DeleteStatement)
            .ToArray();

    public static IReadOnlyList<string> StorageRowStatements { get; } =
        DeferredUntilStorage.Select(DeleteStatement).ToArray();

    public static IReadOnlyList<string> AnonymizeStatements { get; } =
    [
        """UPDATE public."MedicalConditions" SET "UserID" = NULL WHERE "UserID" = @userId""",
        // FR-069: reversal references are provider references too. Runs only after
        // UnresolvedDepositCount is zero, so no Pending or RefundPending payment loses its reference.
        """UPDATE public."Payments" SET "UserID" = NULL, "ProviderReference" = NULL, "ReversalReference" = NULL WHERE "UserID" = @userId""",
        """UPDATE public."Subscriptions" SET "UserID" = NULL WHERE "UserID" = @userId""",
        """UPDATE public."FeatureUsageEvents" SET "UserID" = NULL WHERE "UserID" = @userId""",
        """UPDATE public."Appointments" SET "UserID" = NULL WHERE "UserID" = @userId""",
        """DELETE FROM public."ClientAssignments" WHERE "UserID" = @userId"""
    ];

    public static IReadOnlyList<string> DeleteHeldStatements { get; } =
    [
        """DELETE FROM public."MedicalConditions" WHERE "UserID" = @userId""",
        // FR-083: periods reference payments and subscriptions, so they go first.
        """DELETE FROM public."SubscriptionPeriods" WHERE "SubscriptionID" IN (SELECT "SubscriptionID" FROM public."Subscriptions" WHERE "UserID" = @userId)""",
        """DELETE FROM public."Payments" WHERE "UserID" = @userId""",
        """DELETE FROM public."Subscriptions" WHERE "UserID" = @userId""",
        """DELETE FROM public."FeatureUsageEvents" WHERE "UserID" = @userId""",
        """DELETE FROM public."Appointments" WHERE "UserID" = @userId""",
        """DELETE FROM public."ClientAssignments" WHERE "UserID" = @userId"""
    ];

    // FR-073 (D12): the professional audit histories keep their actor under ON DELETE RESTRICT and are
    // never anonymised or deleted. An account recorded as an audit actor (only reachable after an operator
    // changed a ClinicAdmin, Dietitian or Admin account to User) stops here with blocking_retention_reference,
    // before Auth or the Users row is touched, instead of failing on the foreign key in Finalize.
    // These tables exist only after Scripts/ApplyAppointmentClinicOwnership.sql: this API build must not
    // run against a database without the FR-073 schema (the deployment order requires it already).
    public static IReadOnlyList<string> BlockingReferenceCounts { get; } =
    [
        """SELECT COUNT(*) FROM public."MedicalConditions" WHERE "UserID" = @userId""",
        """SELECT COUNT(*) FROM public."Payments" WHERE "UserID" = @userId""",
        """SELECT COUNT(*) FROM public."Subscriptions" WHERE "UserID" = @userId""",
        """SELECT COUNT(*) FROM public."FeatureUsageEvents" WHERE "UserID" = @userId""",
        """SELECT COUNT(*) FROM public."Appointments" WHERE "UserID" = @userId""",
        """SELECT COUNT(*) FROM public."ClientAssignments" WHERE "UserID" = @userId""",
        """SELECT COUNT(*) FROM public."Clinics" WHERE "ManagerUserID" = @userId""",
        """SELECT COUNT(*) FROM public."Dietitians" WHERE "DietitianID" = @userId""",
        """SELECT COUNT(*) FROM public."DietitianClinicChanges" WHERE "ChangedByUserID" = @userId""",
        """SELECT COUNT(*) FROM public."DietitianAvailabilityChanges" WHERE "ActorUserID" = @userId""",
        // FR-075: fee payment and waiver actors and price configurers are kept under ON DELETE RESTRICT, like the
        // FR-073 audit actors. Needs Scripts/ApplyPlatformClinicFees.sql (required by this API build anyway).
        """SELECT COUNT(*) FROM public."ClinicPlatformFees" WHERE "PaidByUserID" = @userId""",
        """SELECT COUNT(*) FROM public."ClinicPlatformFees" WHERE "WaivedByUserID" = @userId""",
        """SELECT COUNT(*) FROM public."PlatformFeeSchedules" WHERE "CreatedByUserID" = @userId""",
        // FR-076: the System Administrator who decided a dietitian application is kept (ON DELETE RESTRICT), like the
        // FR-075 actors. Needs Scripts/ApplyDietitianApplications.sql (required by this API build anyway).
        """SELECT COUNT(*) FROM public."DietitianApplications" WHERE "ReviewedByUserID" = @userId""",
        // FR-077 (BR-114): the administrator named in the permanent audit log is kept (ON DELETE RESTRICT).
        // Needs Scripts/ApplyAdminAuditLog.sql (required by this API build anyway).
        """SELECT COUNT(*) FROM public."AdminAuditLog" WHERE "ActorUserID" = @userId""",
        // FR-083: an administrator who granted Premium stays recorded on the period, like the audit log actor.
        """SELECT COUNT(*) FROM public."SubscriptionPeriods" WHERE "GrantedByUserID" = @userId""",
        // FR-077: the administrator named on a suspended account is kept (ON DELETE RESTRICT).
        // Needs Scripts/ApplyUserAccountSuspension.sql (required by this API build anyway).
        """SELECT COUNT(*) FROM public."Users" WHERE "SuspendedByUserID" = @userId"""
    ];

    public const string DeleteUser = """DELETE FROM public."Users" WHERE "UserID" = @userId""";

    /// <summary>
    /// FR-069: the user's appointment deposits that are still unresolved. A Pending attempt can still
    /// be confirmed by the provider, and a RefundPending payment still has to be reversed; both need
    /// their provider reference, so Billing records are not anonymised or deleted until this is zero.
    /// </summary>
    public const string UnresolvedDepositCount = """
        SELECT COUNT(*) FROM public."Payments"
        WHERE "UserID" = @userId
          AND "Purpose" IN ('AppointmentDeposit', 'Subscription')
          AND "Status" IN ('Pending', 'RefundPending')
        """;

    private static string DeleteStatement(string table) => table switch
    {
        "FoodLogItems" => """
            DELETE FROM public."FoodLogItems"
            WHERE "FoodLogID" IN (SELECT "FoodLogID" FROM public."FoodLogs" WHERE "UserID" = @userId)
            """,
        "FoodPhotoAnalysisItems" => """
            DELETE FROM public."FoodPhotoAnalysisItems"
            WHERE "AnalysisID" IN (SELECT "AnalysisID" FROM public."FoodPhotoAnalyses" WHERE "UserID" = @userId)
            """,
        "GroceryListItems" => """
            DELETE FROM public."GroceryListItems"
            WHERE "GroceryListID" IN (SELECT "GroceryListID" FROM public."GroceryLists" WHERE "UserID" = @userId)
            """,
        "AiMessages" => """
            DELETE FROM public."AiMessages"
            WHERE "ConversationID" IN (SELECT "ConversationID" FROM public."AiConversations" WHERE "UserID" = @userId)
            """,
        "MealOptions" => """
            DELETE FROM public."MealOptions"
            WHERE "SlotID" IN (
                SELECT slot."SlotID"
                FROM public."MealSlots" AS slot
                JOIN public."PlanDays" AS day ON day."PlanDayID" = slot."PlanDayID"
                JOIN public."MealPlans" AS plan ON plan."PlanID" = day."PlanID"
                WHERE plan."UserID" = @userId)
            """,
        "RestaurantSlotOptions" => """
            DELETE FROM public."RestaurantSlotOptions"
            WHERE "SlotID" IN (
                SELECT slot."SlotID"
                FROM public."MealSlots" AS slot
                JOIN public."PlanDays" AS day ON day."PlanDayID" = slot."PlanDayID"
                JOIN public."MealPlans" AS plan ON plan."PlanID" = day."PlanID"
                WHERE plan."UserID" = @userId)
            """,
        "ScheduledWaterIntakes" => """
            DELETE FROM public."ScheduledWaterIntakes"
            WHERE "PlanDayID" IN (
                SELECT day."PlanDayID"
                FROM public."PlanDays" AS day
                JOIN public."MealPlans" AS plan ON plan."PlanID" = day."PlanID"
                WHERE plan."UserID" = @userId)
            """,
        "MealSlots" => """
            DELETE FROM public."MealSlots"
            WHERE "PlanDayID" IN (
                SELECT day."PlanDayID"
                FROM public."PlanDays" AS day
                JOIN public."MealPlans" AS plan ON plan."PlanID" = day."PlanID"
                WHERE plan."UserID" = @userId)
            """,
        "PlanDays" => """
            DELETE FROM public."PlanDays"
            WHERE "PlanID" IN (SELECT "PlanID" FROM public."MealPlans" WHERE "UserID" = @userId)
            """,
        "PlanQuestionnaireAnswers" => """
            DELETE FROM public."PlanQuestionnaireAnswers"
            WHERE "QuestionnaireID" IN (SELECT "QuestionnaireID" FROM public."PlanQuestionnaires" WHERE "UserID" = @userId)
            """,
        "ProgressMeasurements" => """
            DELETE FROM public."ProgressMeasurements"
            WHERE "ProgressID" IN (SELECT "ProgressID" FROM public."ProgressRecords" WHERE "UserID" = @userId)
            """,
        _ => $"""DELETE FROM public."{table}" WHERE "UserID" = @userId"""
    };
}
