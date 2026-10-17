using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddConfirmedRequirementGaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RestaurantSlotOptions_Rank",
                schema: "public",
                table: "RestaurantSlotOptions");

            migrationBuilder.DropIndex(
                name: "IX_PlanQuestionnaires_PreviousPlanID",
                schema: "public",
                table: "PlanQuestionnaires");

            migrationBuilder.DropIndex(
                name: "IX_PlanQuestionnaires_ResultingPlanID",
                schema: "public",
                table: "PlanQuestionnaires");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealOptions_Rank",
                schema: "public",
                table: "MealOptions");

            migrationBuilder.AddColumn<int>(
                name: "WaterTargetMl",
                schema: "public",
                table: "PlanDays",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EstimatedBMR",
                schema: "public",
                table: "NutritionAssessments",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false);

            migrationBuilder.AddColumn<Guid>(
                name: "FoodLogItemID",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FeatureUsageEvents",
                schema: "public",
                columns: table => new
                {
                    UsageEventID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    FeatureCode = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeatureUsageEvents", x => x.UsageEventID);
                    table.CheckConstraint("CK_FeatureUsageEvents_Feature", "\"FeatureCode\" IN ('AiAssistant', 'FoodPhotoAnalysis', 'RestaurantRecommendations')");
                    table.ForeignKey(
                        name: "FK_FeatureUsageEvents_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodLogItems",
                schema: "public",
                columns: table => new
                {
                    FoodLogItemID = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodLogID = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodID = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    QuantityGrams = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    EstimatedCalories = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodLogItems", x => x.FoodLogItemID);
                    table.CheckConstraint("CK_FoodLogItems_Calories", "\"EstimatedCalories\" IS NULL OR \"EstimatedCalories\" >= 0");
                    table.CheckConstraint("CK_FoodLogItems_Quantity", "\"QuantityGrams\" > 0");
                    table.CheckConstraint("CK_FoodLogItems_Sort", "\"SortOrder\" >= 0");
                    table.ForeignKey(
                        name: "FK_FoodLogItems_FoodLogs_FoodLogID",
                        column: x => x.FoodLogID,
                        principalSchema: "public",
                        principalTable: "FoodLogs",
                        principalColumn: "FoodLogID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodLogItems_Foods_FoodID",
                        column: x => x.FoodID,
                        principalSchema: "public",
                        principalTable: "Foods",
                        principalColumn: "FoodID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodPrices",
                schema: "public",
                columns: table => new
                {
                    FoodPriceID = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodID = table.Column<Guid>(type: "uuid", nullable: false),
                    PricePer100g = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    EffectiveOn = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodPrices", x => x.FoodPriceID);
                    table.CheckConstraint("CK_FoodPrices_Amount", "\"PricePer100g\" > 0");
                    table.CheckConstraint("CK_FoodPrices_Source", "\"Source\" IN ('Recorded', 'Estimate')");
                    table.ForeignKey(
                        name: "FK_FoodPrices_Foods_FoodID",
                        column: x => x.FoodID,
                        principalSchema: "public",
                        principalTable: "Foods",
                        principalColumn: "FoodID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ScheduledWaterIntakes",
                schema: "public",
                columns: table => new
                {
                    ScheduledWaterID = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanDayID = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<short>(type: "smallint", nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduledWaterIntakes", x => x.ScheduledWaterID);
                    table.CheckConstraint("CK_ScheduledWaterIntakes_Completion", "(\"Status\" = 'Planned' AND \"CompletedAt\" IS NULL)\r\nOR (\"Status\" = 'Completed' AND \"CompletedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_ScheduledWaterIntakes_Sort", "\"SortOrder\" > 0");
                    table.CheckConstraint("CK_ScheduledWaterIntakes_Status", "\"Status\" IN ('Planned', 'Completed')");
                    table.ForeignKey(
                        name: "FK_ScheduledWaterIntakes_PlanDays_PlanDayID",
                        column: x => x.PlanDayID,
                        principalSchema: "public",
                        principalTable: "PlanDays",
                        principalColumn: "PlanDayID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RestaurantSlotOptions_Rank",
                schema: "public",
                table: "RestaurantSlotOptions",
                sql: "\"OptionRank\" >= 1");

            migrationBuilder.CreateIndex(
                name: "UX_PlanQuestionnaires_OnePendingPrevious",
                schema: "public",
                table: "PlanQuestionnaires",
                column: "PreviousPlanID",
                unique: true,
                filter: "\"PreviousPlanID\" IS NOT NULL AND \"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "UX_PlanQuestionnaires_ResultingPlan",
                schema: "public",
                table: "PlanQuestionnaires",
                column: "ResultingPlanID",
                unique: true,
                filter: "\"ResultingPlanID\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlanQuestionnaires_Result",
                schema: "public",
                table: "PlanQuestionnaires",
                sql: "\"ResultingPlanID\" IS NULL OR \"Status\" = 'Completed'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlanDays_WaterTarget",
                schema: "public",
                table: "PlanDays",
                sql: "\"WaterTargetMl\" IS NULL OR \"WaterTargetMl\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_NutritionAssessments_BMR",
                schema: "public",
                table: "NutritionAssessments",
                sql: "\"EstimatedBMR\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealSlots_Selection",
                schema: "public",
                table: "MealSlots",
                sql: "(\"PreparationMode\" = 'Home' AND \"SelectedDishID\" IS NULL)\r\nOR (\"PreparationMode\" = 'Restaurant' AND \"SelectedMealID\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealOptions_Rank",
                schema: "public",
                table: "MealOptions",
                sql: "\"OptionRank\" >= 1");

            migrationBuilder.CreateIndex(
                name: "UX_FoodPhotoAnalysisItems_FoodLogItem",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                column: "FoodLogItemID",
                unique: true,
                filter: "\"FoodLogItemID\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FeatureUsageEvents_UserID_FeatureCode_UsedAt",
                schema: "public",
                table: "FeatureUsageEvents",
                columns: new[] { "UserID", "FeatureCode", "UsedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodLogItems_FoodID",
                schema: "public",
                table: "FoodLogItems",
                column: "FoodID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodLogItems_FoodLogID_SortOrder",
                schema: "public",
                table: "FoodLogItems",
                columns: new[] { "FoodLogID", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FoodPrices_FoodID_Currency_EffectiveOn",
                schema: "public",
                table: "FoodPrices",
                columns: new[] { "FoodID", "Currency", "EffectiveOn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledWaterIntakes_PlanDayID_SortOrder",
                schema: "public",
                table: "ScheduledWaterIntakes",
                columns: new[] { "PlanDayID", "SortOrder" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_FoodPhotoAnalysisItems_FoodLogItems_FoodLogItemID",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                column: "FoodLogItemID",
                principalSchema: "public",
                principalTable: "FoodLogItems",
                principalColumn: "FoodLogItemID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FoodPhotoAnalysisItems_FoodLogItems_FoodLogItemID",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropTable(
                name: "FeatureUsageEvents",
                schema: "public");

            migrationBuilder.DropTable(
                name: "FoodLogItems",
                schema: "public");

            migrationBuilder.DropTable(
                name: "FoodPrices",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ScheduledWaterIntakes",
                schema: "public");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RestaurantSlotOptions_Rank",
                schema: "public",
                table: "RestaurantSlotOptions");

            migrationBuilder.DropIndex(
                name: "UX_PlanQuestionnaires_OnePendingPrevious",
                schema: "public",
                table: "PlanQuestionnaires");

            migrationBuilder.DropIndex(
                name: "UX_PlanQuestionnaires_ResultingPlan",
                schema: "public",
                table: "PlanQuestionnaires");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlanQuestionnaires_Result",
                schema: "public",
                table: "PlanQuestionnaires");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlanDays_WaterTarget",
                schema: "public",
                table: "PlanDays");

            migrationBuilder.DropCheckConstraint(
                name: "CK_NutritionAssessments_BMR",
                schema: "public",
                table: "NutritionAssessments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealSlots_Selection",
                schema: "public",
                table: "MealSlots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealOptions_Rank",
                schema: "public",
                table: "MealOptions");

            migrationBuilder.DropIndex(
                name: "UX_FoodPhotoAnalysisItems_FoodLogItem",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropColumn(
                name: "WaterTargetMl",
                schema: "public",
                table: "PlanDays");

            migrationBuilder.DropColumn(
                name: "EstimatedBMR",
                schema: "public",
                table: "NutritionAssessments");

            migrationBuilder.DropColumn(
                name: "FoodLogItemID",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RestaurantSlotOptions_Rank",
                schema: "public",
                table: "RestaurantSlotOptions",
                sql: "\"OptionRank\" BETWEEN 1 AND 3");

            migrationBuilder.CreateIndex(
                name: "IX_PlanQuestionnaires_PreviousPlanID",
                schema: "public",
                table: "PlanQuestionnaires",
                column: "PreviousPlanID");

            migrationBuilder.CreateIndex(
                name: "IX_PlanQuestionnaires_ResultingPlanID",
                schema: "public",
                table: "PlanQuestionnaires",
                column: "ResultingPlanID");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealOptions_Rank",
                schema: "public",
                table: "MealOptions",
                sql: "\"OptionRank\" BETWEEN 1 AND 3");
        }
    }
}
