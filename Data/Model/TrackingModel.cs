using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

internal static class TrackingModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NutritionAssessment>(entity =>
        {
            entity.ToTable("NutritionAssessments", "public");
            entity.HasKey(assessment => assessment.AssessmentID);
            entity.Property(assessment => assessment.AssessmentID).ValueGeneratedNever();
            entity.Property(assessment => assessment.AssessedAt).IsRequired();
            entity.Property(assessment => assessment.EstimatedBMI).HasPrecision(5, 2);
            entity.Property(assessment => assessment.EstimatedBMR).HasPrecision(8, 2);
            entity.Property(assessment => assessment.EstimatedTDEE).HasPrecision(8, 2);
            entity.Property(assessment => assessment.CalorieTarget).HasPrecision(8, 2);
            entity.Property(assessment => assessment.ProteinTargetG).HasPrecision(8, 2);
            entity.Property(assessment => assessment.CarbTargetG).HasPrecision(8, 2);
            entity.Property(assessment => assessment.FatTargetG).HasPrecision(8, 2);
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_BMI", CheckSql.Positive("EstimatedBMI")));
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_BMR", CheckSql.Positive("EstimatedBMR")));
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_TDEE", CheckSql.Positive("EstimatedTDEE")));
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_Calories", CheckSql.Positive("CalorieTarget")));
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_Protein", CheckSql.NonNegative("ProteinTargetG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_Carbs", CheckSql.NonNegative("CarbTargetG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_Fat", CheckSql.NonNegative("FatTargetG")));
            entity.Property(assessment => assessment.NutritionalDirection);
            entity.ToTable(table => table.HasCheckConstraint("CK_NutritionAssessments_Water", CheckSql.Positive("WaterTargetMl")));
            entity.HasIndex(assessment => new { assessment.UserID, assessment.AssessedAt });
            entity.HasOne<User>().WithMany().HasForeignKey(assessment => assessment.UserID);
        });

        modelBuilder.Entity<BodyAssessment>(entity =>
        {
            entity.ToTable("BodyAssessments", "public");
            entity.HasKey(assessment => assessment.BodyAssessmentID);
            entity.Property(assessment => assessment.BodyAssessmentID).ValueGeneratedNever();
            entity.Property(assessment => assessment.CreatedAt).IsRequired();
            // FR-007. Null until Save/Delete is recorded for this assessment.
            entity.Property(assessment => assessment.PhotoRetentionDecidedAt);
            entity.HasIndex(assessment => new { assessment.UserID, assessment.CreatedAt });
            entity.HasOne<User>().WithMany().HasForeignKey(assessment => assessment.UserID);
        });

        modelBuilder.Entity<MediaFile>(entity =>
        {
            entity.ToTable("MediaFiles", "public");
            entity.HasKey(file => file.MediaID);
            entity.Property(file => file.MediaID).ValueGeneratedNever();
            entity.Property(file => file.StoragePath).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MediaFiles_OwnedPath",
                "\"StoragePath\" ~ ('^' || \"UserID\"::text || '/[A-Za-z0-9._-]{1,200}$')"));
            entity.Property(file => file.MediaType).HasMaxLength(30).IsRequired();
            entity.Property(file => file.BodyView).HasMaxLength(20);
            entity.Property(file => file.CreatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_MediaFiles_MediaType", CheckSql.In("MediaType", DomainRules.MediaTypes.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MediaFiles_BodyView",
                $"\"BodyView\" IS NULL OR (\"MediaType\" = 'BodyPhoto' AND {CheckSql.In("BodyView", DomainRules.BodyViews.All)})"));
            entity.HasIndex(file => file.UserID);
            entity.HasOne<User>().WithMany().HasForeignKey(file => file.UserID);
            entity.HasOne<BodyAssessment>().WithMany().HasForeignKey(file => file.BodyAssessmentID);
            entity.HasOne<ProgressRecord>().WithMany().HasForeignKey(file => file.ProgressRecordID);
        });

        modelBuilder.Entity<BodyPhotoStorageCleanup>(entity =>
        {
            entity.ToTable("BodyPhotoStorageCleanups", "public");
            entity.HasKey(cleanup => cleanup.CleanupID);
            entity.Property(cleanup => cleanup.CleanupID).ValueGeneratedNever();
            entity.Property(cleanup => cleanup.Bucket).HasMaxLength(100).IsRequired();
            entity.Property(cleanup => cleanup.StoragePath).HasMaxLength(260).IsRequired();
            entity.Property(cleanup => cleanup.BodyView).HasMaxLength(20);
            entity.Property(cleanup => cleanup.Status).HasMaxLength(20).IsRequired();
            entity.Property(cleanup => cleanup.LastFailureCode).HasMaxLength(80);
            entity.Property(cleanup => cleanup.CreatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_BodyPhotoStorageCleanups_OwnedPath",
                "\"StoragePath\" ~ ('^' || \"UserID\"::text || '/[A-Za-z0-9._-]{1,200}$')"));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_BodyPhotoStorageCleanups_Status",
                CheckSql.In("Status", BodyPhotoCleanupStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_BodyPhotoStorageCleanups_Bucket",
                $"\"Bucket\" = '{MediaPathGuard.BucketName}'"));
            entity.HasIndex(cleanup => new { cleanup.UserID, cleanup.Status });
            entity.HasIndex(cleanup => cleanup.BodyAssessmentID);
            entity.HasOne<User>().WithMany().HasForeignKey(cleanup => cleanup.UserID);
            entity.HasOne<BodyAssessment>().WithMany().HasForeignKey(cleanup => cleanup.BodyAssessmentID);
        });

        modelBuilder.Entity<FoodLog>(entity =>
        {
            entity.ToTable("FoodLogs", "public");
            entity.HasKey(log => log.FoodLogID);
            entity.Property(log => log.FoodLogID).ValueGeneratedNever();
            entity.Property(log => log.ConsumedAt).IsRequired();
            entity.Property(log => log.QuantityGrams).HasPrecision(9, 2);
            entity.Property(log => log.EstimatedCalories).HasPrecision(8, 2);
            entity.Property(log => log.ProteinG).HasPrecision(8, 2);
            entity.Property(log => log.CarbsG).HasPrecision(8, 2);
            entity.Property(log => log.FatG).HasPrecision(8, 2);
            entity.Property(log => log.Source).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodLogs_Quantity", CheckSql.Positive("QuantityGrams")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodLogs_Calories", CheckSql.NullOrNonNegative("EstimatedCalories")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodLogs_Protein", CheckSql.NullOrNonNegative("ProteinG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodLogs_Carbs", CheckSql.NullOrNonNegative("CarbsG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodLogs_Fat", CheckSql.NullOrNonNegative("FatG")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogs_CatalogTarget",
                "\"MealID\" IS NULL OR \"DishID\" IS NULL"));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodLogs_Source", CheckSql.In("Source", DomainRules.FoodLogSources.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogs_AiConfirmed",
                "\"Source\" <> 'AI' OR \"ConfirmedByUser\" = TRUE"));
            entity.HasIndex(log => new { log.UserID, log.ConsumedAt });
            entity.HasIndex(log => log.MealSlotID);
            // FR-014. At most one Plan food log per scheduled slot. Manual/AI logs
            // (and Plan rows without a slot) are excluded by the filter.
            entity.HasIndex(log => log.MealSlotID)
                .IsUnique()
                .HasDatabaseName("UX_FoodLogs_PlanMealSlot")
                .HasFilter("\"Source\" = 'Plan' AND \"MealSlotID\" IS NOT NULL");
            entity.HasIndex(log => log.DishID);
            entity.HasOne<User>().WithMany().HasForeignKey(log => log.UserID);
            entity.HasOne<Meal>().WithMany().HasForeignKey(log => log.MealID);
            entity.HasOne<RestaurantDish>().WithMany().HasForeignKey(log => log.DishID);
            entity.HasOne<MealSlot>().WithMany().HasForeignKey(log => log.MealSlotID);
        });

        modelBuilder.Entity<FoodLogItem>(entity =>
        {
            entity.ToTable("FoodLogItems", "public");
            entity.HasKey(item => item.FoodLogItemID);
            entity.Property(item => item.FoodLogItemID).ValueGeneratedNever();
            entity.Property(item => item.Description).HasMaxLength(160).IsRequired();
            entity.Property(item => item.QuantityGrams).HasPrecision(9, 2);
            entity.Property(item => item.EstimatedCalories).HasPrecision(8, 2);
            entity.Property(item => item.ProteinG).HasPrecision(8, 2);
            entity.Property(item => item.CarbsG).HasPrecision(8, 2);
            entity.Property(item => item.FatG).HasPrecision(8, 2);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogItems_Quantity",
                CheckSql.Positive("QuantityGrams")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogItems_Calories",
                CheckSql.NullOrNonNegative("EstimatedCalories")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogItems_Protein",
                CheckSql.NullOrNonNegative("ProteinG")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogItems_Carbs",
                CheckSql.NullOrNonNegative("CarbsG")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogItems_Fat",
                CheckSql.NullOrNonNegative("FatG")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodLogItems_Sort",
                "\"SortOrder\" >= 0"));
            entity.HasIndex(item => new { item.FoodLogID, item.SortOrder }).IsUnique();
            entity.HasOne<FoodLog>().WithMany().HasForeignKey(item => item.FoodLogID);
            entity.HasOne<Food>().WithMany().HasForeignKey(item => item.FoodID);
        });

        modelBuilder.Entity<WaterLog>(entity =>
        {
            entity.ToTable("WaterLogs", "public");
            entity.HasKey(log => log.WaterLogID);
            entity.Property(log => log.WaterLogID).ValueGeneratedNever();
            entity.Property(log => log.ConsumedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_WaterLogs_Amount", CheckSql.Positive("AmountMl")));
            entity.HasIndex(log => new { log.UserID, log.ConsumedAt });
            entity.HasOne<User>().WithMany().HasForeignKey(log => log.UserID);
        });

        modelBuilder.Entity<ActivityLog>(entity =>
        {
            entity.ToTable("ActivityLogs", "public");
            entity.HasKey(log => log.ActivityID);
            entity.Property(log => log.ActivityID).ValueGeneratedNever();
            entity.Property(log => log.ActivityType).HasMaxLength(80).IsRequired();
            entity.Property(log => log.Source).HasMaxLength(20);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ActivityLogs_Source",
                $"\"Source\" IS NULL OR {CheckSql.In("Source", DomainRules.ActivitySources.All)}"));
            entity.ToTable(table => table.HasCheckConstraint("CK_ActivityLogs_Duration", CheckSql.NullOrPositive("DurationMinutes")));
            entity.ToTable(table => table.HasCheckConstraint("CK_ActivityLogs_Steps", CheckSql.NullOrNonNegative("Steps")));
            entity.HasIndex(log => new { log.UserID, log.ActivityDate });
            entity.HasOne<User>().WithMany().HasForeignKey(log => log.UserID);
        });

        modelBuilder.Entity<ProgressRecord>(entity =>
        {
            entity.ToTable("ProgressRecords", "public");
            entity.HasKey(record => record.ProgressID);
            entity.Property(record => record.ProgressID).ValueGeneratedNever();
            entity.Property(record => record.WeightKg).HasPrecision(6, 2);
            entity.ToTable(table => table.HasCheckConstraint("CK_ProgressRecords_Weight", CheckSql.NullOrPositive("WeightKg")));
            entity.HasIndex(record => new { record.UserID, record.RecordedOn });
            entity.HasOne<User>().WithMany().HasForeignKey(record => record.UserID);
        });

        modelBuilder.Entity<ProgressMeasurement>(entity =>
        {
            entity.ToTable("ProgressMeasurements", "public");
            entity.HasKey(measurement => measurement.MeasurementID);
            entity.Property(measurement => measurement.MeasurementID).ValueGeneratedNever();
            entity.Property(measurement => measurement.MeasurementName).HasMaxLength(40).IsRequired();
            entity.Property(measurement => measurement.ValueCm).HasPrecision(6, 2);
            entity.ToTable(table => table.HasCheckConstraint("CK_ProgressMeasurements_Value", CheckSql.Positive("ValueCm")));
            entity.HasIndex(measurement => new { measurement.ProgressID, measurement.MeasurementName }).IsUnique();
            entity.HasOne<ProgressRecord>().WithMany().HasForeignKey(measurement => measurement.ProgressID);
        });

        modelBuilder.Entity<FoodPhotoAnalysis>(entity =>
        {
            entity.ToTable("FoodPhotoAnalyses", "public");
            entity.HasKey(analysis => analysis.AnalysisID);
            entity.Property(analysis => analysis.AnalysisID).ValueGeneratedNever();
            entity.Property(analysis => analysis.CreatedAt).IsRequired();
            entity.Property(analysis => analysis.Status).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodPhotoAnalyses_Status",
                CheckSql.In("Status", DomainRules.AnalysisStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodPhotoAnalyses_Confirmed",
                """
                ("Status" = 'Confirmed' AND "FoodLogID" IS NOT NULL)
                OR ("Status" <> 'Confirmed' AND "FoodLogID" IS NULL)
                """.ReplaceLineEndings("\n")));
            entity.HasIndex(analysis => new { analysis.UserID, analysis.CreatedAt });
            // FR-041. At most one analysis may claim a given FoodLog (confirmed rows only).
            entity.HasIndex(analysis => analysis.FoodLogID)
                .IsUnique()
                .HasFilter("\"FoodLogID\" IS NOT NULL")
                .HasDatabaseName("UX_FoodPhotoAnalyses_FoodLog");
            entity.HasOne<User>().WithMany().HasForeignKey(analysis => analysis.UserID);
            entity.HasOne<MediaFile>().WithMany().HasForeignKey(analysis => analysis.MediaID);
            entity.HasOne<FoodLog>().WithMany().HasForeignKey(analysis => analysis.FoodLogID);
        });

        modelBuilder.Entity<FoodPhotoAnalysisItem>(entity =>
        {
            entity.ToTable("FoodPhotoAnalysisItems", "public");
            entity.HasKey(item => item.ItemID);
            entity.Property(item => item.ItemID).ValueGeneratedNever();
            entity.Property(item => item.Description).HasMaxLength(160).IsRequired();
            entity.Property(item => item.QuantityGrams).HasPrecision(9, 2);
            entity.Property(item => item.EstimatedCalories).HasPrecision(8, 2);
            entity.Property(item => item.ProteinG).HasPrecision(8, 2);
            entity.Property(item => item.CarbsG).HasPrecision(8, 2);
            entity.Property(item => item.FatG).HasPrecision(8, 2);
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodPhotoAnalysisItems_Quantity", CheckSql.NullOrPositive("QuantityGrams")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodPhotoAnalysisItems_Calories", CheckSql.NullOrNonNegative("EstimatedCalories")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodPhotoAnalysisItems_Protein", CheckSql.NullOrNonNegative("ProteinG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodPhotoAnalysisItems_Carbs", CheckSql.NullOrNonNegative("CarbsG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_FoodPhotoAnalysisItems_Fat", CheckSql.NullOrNonNegative("FatG")));
            entity.HasIndex(item => item.AnalysisID);
            entity.HasIndex(item => item.FoodLogItemID)
                .IsUnique()
                .HasFilter("\"FoodLogItemID\" IS NOT NULL")
                .HasDatabaseName("UX_FoodPhotoAnalysisItems_FoodLogItem");
            entity.HasOne<FoodPhotoAnalysis>().WithMany().HasForeignKey(item => item.AnalysisID);
            entity.HasOne<Food>().WithMany().HasForeignKey(item => item.FoodID);
            entity.HasOne<FoodLogItem>().WithMany().HasForeignKey(item => item.FoodLogItemID);
        });

        modelBuilder.Entity<GroceryList>(entity =>
        {
            entity.ToTable("GroceryLists", "public");
            entity.HasKey(list => list.GroceryListID);
            entity.Property(list => list.GroceryListID).ValueGeneratedNever();
            entity.Property(list => list.ListType).HasMaxLength(20).IsRequired();
            entity.Property(list => list.CreatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_GroceryLists_Type", CheckSql.In("ListType", DomainRules.GroceryListTypes.All)));
            entity.HasIndex(list => list.UserID);
            entity.HasOne<User>().WithMany().HasForeignKey(list => list.UserID);
            entity.HasOne<MealPlan>().WithMany().HasForeignKey(list => list.PlanID);
        });

        modelBuilder.Entity<GroceryListItem>(entity =>
        {
            entity.ToTable("GroceryListItems", "public");
            entity.HasKey(item => item.ItemID);
            entity.Property(item => item.ItemID).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(160).IsRequired();
            entity.Property(item => item.QuantityGrams).HasPrecision(9, 2);
            entity.ToTable(table => table.HasCheckConstraint("CK_GroceryListItems_Quantity", CheckSql.Positive("QuantityGrams")));
            entity.HasIndex(item => item.GroceryListID);
            entity.HasOne<GroceryList>().WithMany().HasForeignKey(item => item.GroceryListID);
            entity.HasOne<Food>().WithMany().HasForeignKey(item => item.FoodID);
        });

        modelBuilder.Entity<AiConversation>(entity =>
        {
            entity.ToTable("AiConversations", "public");
            entity.HasKey(conversation => conversation.ConversationID);
            entity.Property(conversation => conversation.ConversationID).ValueGeneratedNever();
            entity.Property(conversation => conversation.CreatedAt).IsRequired();
            entity.HasIndex(conversation => new { conversation.UserID, conversation.CreatedAt });
            entity.HasOne<User>().WithMany().HasForeignKey(conversation => conversation.UserID);
        });

        modelBuilder.Entity<AiMessage>(entity =>
        {
            entity.ToTable("AiMessages", "public");
            entity.HasKey(message => message.MessageID);
            entity.Property(message => message.MessageID).ValueGeneratedNever();
            entity.Property(message => message.Sender).HasMaxLength(20).IsRequired();
            entity.Property(message => message.Outcome).HasMaxLength(20).IsRequired();
            entity.Property(message => message.Body).IsRequired();
            entity.Property(message => message.CreatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_AiMessages_Sender", CheckSql.In("Sender", DomainRules.MessageSenders.All)));
            entity.ToTable(table => table.HasCheckConstraint("CK_AiMessages_Outcome", CheckSql.In("Outcome", DomainRules.MessageOutcomes.All)));
            entity.HasIndex(message => new { message.ConversationID, message.CreatedAt });
            entity.HasOne<AiConversation>().WithMany().HasForeignKey(message => message.ConversationID);
        });

        modelBuilder.Entity<WeeklyNutritionReport>(entity =>
        {
            entity.ToTable("WeeklyNutritionReports", "public");
            entity.HasKey(report => report.ReportID);
            entity.Property(report => report.ReportID).ValueGeneratedNever();
            entity.Property(report => report.CreatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_WeeklyNutritionReports_Dates", "\"WeekStartDate\" <= \"WeekEndDate\""));
            entity.HasIndex(report => new { report.UserID, report.WeekStartDate }).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(report => report.UserID);
        });
    }
}
