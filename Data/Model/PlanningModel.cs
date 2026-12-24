using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

internal static class PlanningModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MealPlan>(entity =>
        {
            entity.ToTable("MealPlans", "public");
            entity.HasKey(plan => plan.PlanID);
            entity.Property(plan => plan.PlanID).ValueGeneratedNever();
            entity.Property(plan => plan.Status).HasMaxLength(25).IsRequired();
            entity.Property(plan => plan.AdaptationLevel).HasMaxLength(20).IsRequired();
            entity.Property(plan => plan.EstimatedCost).HasPrecision(10, 2);
            entity.Property(plan => plan.CostCurrency).HasMaxLength(3).IsFixedLength();
            entity.ToTable(table => table.HasCheckConstraint("CK_MealPlans_Status", CheckSql.In("Status", DomainRules.PlanStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealPlans_Adaptation",
                CheckSql.In("AdaptationLevel", DomainRules.AdaptationLevels.All)));
            entity.ToTable(table => table.HasCheckConstraint("CK_MealPlans_Dates", "\"StartDate\" <= \"EndDate\""));
            entity.ToTable(table => table.HasCheckConstraint("CK_MealPlans_Cost", CheckSql.NullOrNonNegative("EstimatedCost")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealPlans_CostCurrency",
                CheckSql.BothNullOrBothPresent("EstimatedCost", "CostCurrency")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealPlans_CostCurrencyCode",
                CheckSql.NullOrCurrencyCode("CostCurrency")));
            entity.HasIndex(plan => new { plan.UserID, plan.StartDate });
            entity.HasOne<User>().WithMany().HasForeignKey(plan => plan.UserID);
            entity.HasOne<NutritionAssessment>().WithMany().HasForeignKey(plan => plan.AssessmentID);
            // FR-082. Expiry metadata: ExpiredAt and ExpiredOn are present exactly when Status is Expired.
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealPlans_Expiry",
                "(\"Status\" = 'Expired') = (\"ExpiredAt\" IS NOT NULL AND \"ExpiredOn\" IS NOT NULL)"));
            entity.HasOne<NutritionAssessment>()
                .WithMany()
                .HasForeignKey(plan => plan.ExpiredByAssessmentID)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PlanDay>(entity =>
        {
            entity.ToTable("PlanDays", "public");
            entity.HasKey(day => day.PlanDayID);
            entity.Property(day => day.PlanDayID).ValueGeneratedNever();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanDays_WaterTarget",
                CheckSql.NullOrPositive("WaterTargetMl")));
            entity.HasIndex(day => new { day.PlanID, day.PlanDate }).IsUnique();
            entity.HasOne<MealPlan>().WithMany().HasForeignKey(day => day.PlanID);
        });

        modelBuilder.Entity<ScheduledWaterIntake>(entity =>
        {
            entity.ToTable("ScheduledWaterIntakes", "public");
            entity.HasKey(intake => intake.ScheduledWaterID);
            entity.Property(intake => intake.ScheduledWaterID).ValueGeneratedNever();
            entity.Property(intake => intake.Status).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ScheduledWaterIntakes_Sort",
                "\"SortOrder\" > 0"));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ScheduledWaterIntakes_Status",
                CheckSql.In("Status", DomainRules.WaterScheduleStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ScheduledWaterIntakes_Completion",
                """
                ("Status" = 'Planned' AND "CompletedAt" IS NULL)
                OR ("Status" = 'Completed' AND "CompletedAt" IS NOT NULL)
                """.ReplaceLineEndings("\n")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ScheduledWaterIntakes_Log",
                "\"WaterLogID\" IS NULL OR \"Status\" = 'Completed'"));
            entity.HasIndex(intake => new { intake.PlanDayID, intake.SortOrder }).IsUnique();
            entity.HasIndex(intake => intake.WaterLogID)
                .IsUnique()
                .HasFilter("\"WaterLogID\" IS NOT NULL")
                .HasDatabaseName("UX_ScheduledWaterIntakes_WaterLog");
            entity.HasOne<PlanDay>().WithMany().HasForeignKey(intake => intake.PlanDayID);
            entity.HasOne<WaterLog>().WithMany().HasForeignKey(intake => intake.WaterLogID);
        });

        modelBuilder.Entity<MealSlot>(entity =>
        {
            entity.ToTable("MealSlots", "public");
            entity.HasKey(slot => slot.SlotID);
            entity.Property(slot => slot.SlotID).ValueGeneratedNever();
            entity.Property(slot => slot.SlotType).HasMaxLength(25).IsRequired();
            entity.Property(slot => slot.PreparationMode).HasMaxLength(20).IsRequired();
            entity.Property(slot => slot.Status).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_MealSlots_SlotType", CheckSql.In("SlotType", DomainRules.MealTypes.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealSlots_PreparationMode",
                CheckSql.In("PreparationMode", DomainRules.PreparationModes.All)));
            entity.ToTable(table => table.HasCheckConstraint("CK_MealSlots_Status", CheckSql.In("Status", DomainRules.SlotStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealSlots_Selection",
                """
                ("PreparationMode" = 'Home' AND "SelectedDishID" IS NULL)
                OR ("PreparationMode" = 'Restaurant' AND "SelectedMealID" IS NULL)
                """.ReplaceLineEndings("\n")));
            entity.HasIndex(slot => slot.PlanDayID);
            entity.HasOne<PlanDay>().WithMany().HasForeignKey(slot => slot.PlanDayID);
            entity.HasOne<Meal>().WithMany().HasForeignKey(slot => slot.SelectedMealID);
            entity.HasOne<RestaurantDish>().WithMany().HasForeignKey(slot => slot.SelectedDishID);
        });

        modelBuilder.Entity<MealOption>(entity =>
        {
            entity.ToTable("MealOptions", "public");
            entity.HasKey(option => new { option.SlotID, option.MealID });
            entity.ToTable(table => table.HasCheckConstraint("CK_MealOptions_Rank", "\"OptionRank\" >= 1"));
            entity.HasOne<MealSlot>().WithMany().HasForeignKey(option => option.SlotID);
            entity.HasOne<Meal>().WithMany().HasForeignKey(option => option.MealID);
        });

        modelBuilder.Entity<MealChange>(entity =>
        {
            entity.ToTable("MealChanges", "public");
            entity.HasKey(change => change.ChangeID);
            entity.Property(change => change.ChangeID).ValueGeneratedNever();
            entity.Property(change => change.ChangedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealChanges_Targets",
                """
                (("PreviousMealID" IS NOT NULL AND "PreviousDishID" IS NULL) OR ("PreviousMealID" IS NULL AND "PreviousDishID" IS NOT NULL))
                AND (("NewMealID" IS NOT NULL AND "NewDishID" IS NULL) OR ("NewMealID" IS NULL AND "NewDishID" IS NOT NULL))
                AND ("PreviousMealID" IS DISTINCT FROM "NewMealID" OR "PreviousDishID" IS DISTINCT FROM "NewDishID")
                """.ReplaceLineEndings("\n")));
            entity.HasIndex(change => new { change.UserID, change.ChangedAt });
            entity.HasOne<MealSlot>().WithMany().HasForeignKey(change => change.SlotID);
            entity.HasOne<User>().WithMany().HasForeignKey(change => change.UserID);
            entity.HasOne(change => change.PreviousMeal).WithMany()
                .HasForeignKey(change => change.PreviousMealID);
            entity.HasOne(change => change.NewMeal).WithMany()
                .HasForeignKey(change => change.NewMealID);
            entity.HasOne<RestaurantDish>().WithMany()
                .HasForeignKey(change => change.PreviousDishID)
                .HasConstraintName("FK_MealChanges_RestaurantDishes_PreviousDishID");
            entity.HasOne<RestaurantDish>().WithMany()
                .HasForeignKey(change => change.NewDishID)
                .HasConstraintName("FK_MealChanges_RestaurantDishes_NewDishID");
        });

        modelBuilder.Entity<DailyMealSwapQuota>(entity =>
        {
            entity.ToTable("DailyMealSwapQuotas", "public");
            entity.HasKey(quota => new { quota.UserID, quota.SwapDate });
            entity.Property(quota => quota.TimeZone).HasMaxLength(64).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DailyMealSwapQuotas_Free",
                "\"FreeSwapsUsed\" IN (0, 1)"));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DailyMealSwapQuotas_Extra",
                "\"ExtraSwapsUsed\" >= 0"));
            entity.HasOne<User>().WithMany().HasForeignKey(quota => quota.UserID);
        });

        modelBuilder.Entity<RestaurantSlotOption>(entity =>
        {
            entity.ToTable("RestaurantSlotOptions", "public");
            entity.HasKey(option => new { option.SlotID, option.DishID });
            entity.ToTable(table => table.HasCheckConstraint("CK_RestaurantSlotOptions_Rank", "\"OptionRank\" >= 1"));
            entity.HasOne<MealSlot>().WithMany().HasForeignKey(option => option.SlotID);
            entity.HasOne<RestaurantDish>().WithMany().HasForeignKey(option => option.DishID);
        });

        modelBuilder.Entity<PlanQuestionnaire>(entity =>
        {
            entity.ToTable("PlanQuestionnaires", "public");
            entity.HasKey(questionnaire => questionnaire.QuestionnaireID);
            entity.Property(questionnaire => questionnaire.QuestionnaireID).ValueGeneratedNever();
            entity.Property(questionnaire => questionnaire.Status).HasMaxLength(25).IsRequired();
            entity.Property(questionnaire => questionnaire.CreatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanQuestionnaires_Status",
                CheckSql.In("Status", DomainRules.QuestionnaireStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanQuestionnaires_Completed",
                "\"Status\" <> 'Completed' OR \"CompletedAt\" IS NOT NULL"));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanQuestionnaires_Result",
                "\"ResultingPlanID\" IS NULL OR \"Status\" = 'Completed'"));
            entity.HasIndex(questionnaire => questionnaire.ResultingPlanID)
                .IsUnique()
                .HasFilter("\"ResultingPlanID\" IS NOT NULL")
                .HasDatabaseName("UX_PlanQuestionnaires_ResultingPlan");
            entity.HasIndex(questionnaire => questionnaire.PreviousPlanID)
                .IsUnique()
                .HasFilter("\"PreviousPlanID\" IS NOT NULL AND \"Status\" = 'Pending'")
                .HasDatabaseName("UX_PlanQuestionnaires_OnePendingPrevious");
            entity.HasIndex(questionnaire => questionnaire.UserID);
            entity.HasOne<User>().WithMany().HasForeignKey(questionnaire => questionnaire.UserID);
            entity.HasOne(questionnaire => questionnaire.PreviousPlan).WithMany()
                .HasForeignKey(questionnaire => questionnaire.PreviousPlanID);
            entity.HasOne(questionnaire => questionnaire.ResultingPlan).WithMany()
                .HasForeignKey(questionnaire => questionnaire.ResultingPlanID);
        });

        modelBuilder.Entity<PlanQuestionnaireAnswer>(entity =>
        {
            entity.ToTable("PlanQuestionnaireAnswers", "public");
            entity.HasKey(answer => answer.AnswerID);
            entity.Property(answer => answer.AnswerID).ValueGeneratedNever();
            entity.Property(answer => answer.QuestionCode).HasMaxLength(80).IsRequired();
            entity.Property(answer => answer.QuestionKind).HasMaxLength(20).IsRequired();
            entity.Property(answer => answer.AnswerText).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanQuestionnaireAnswers_Kind",
                CheckSql.In("QuestionKind", DomainRules.QuestionKinds.All)));
            entity.HasIndex(answer => new { answer.QuestionnaireID, answer.QuestionCode }).IsUnique();
            entity.HasOne<PlanQuestionnaire>().WithMany().HasForeignKey(answer => answer.QuestionnaireID);
        });
    }
}
