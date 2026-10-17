using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddSrsStorageGaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PlanningPreferences",
                schema: "public",
                table: "UserProfiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CarbsG",
                schema: "public",
                table: "RestaurantDishes",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FatG",
                schema: "public",
                table: "RestaurantDishes",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ProteinG",
                schema: "public",
                table: "RestaurantDishes",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QuestionKind",
                schema: "public",
                table: "PlanQuestionnaireAnswers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "NutritionalDirection",
                schema: "public",
                table: "NutritionAssessments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BodyView",
                schema: "public",
                table: "MediaFiles",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CarbsG",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FatG",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ProteinG",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CarbsG",
                schema: "public",
                table: "FoodLogs",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DishID",
                schema: "public",
                table: "FoodLogs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FatG",
                schema: "public",
                table: "FoodLogs",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MealSlotID",
                schema: "public",
                table: "FoodLogs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ProteinG",
                schema: "public",
                table: "FoodLogs",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CarbsG",
                schema: "public",
                table: "FoodLogItems",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FatG",
                schema: "public",
                table: "FoodLogItems",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ProteinG",
                schema: "public",
                table: "FoodLogItems",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                schema: "public",
                table: "ActivityLogs",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccountDeletionRequests",
                schema: "public",
                columns: table => new
                {
                    DeletionRequestID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountDeletionRequests", x => x.DeletionRequestID);
                    table.ForeignKey(
                        name: "FK_AccountDeletionRequests_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RestaurantDishes_Carbs",
                schema: "public",
                table: "RestaurantDishes",
                sql: "\"CarbsG\" IS NULL OR \"CarbsG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RestaurantDishes_Fat",
                schema: "public",
                table: "RestaurantDishes",
                sql: "\"FatG\" IS NULL OR \"FatG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RestaurantDishes_Protein",
                schema: "public",
                table: "RestaurantDishes",
                sql: "\"ProteinG\" IS NULL OR \"ProteinG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlanQuestionnaireAnswers_Kind",
                schema: "public",
                table: "PlanQuestionnaireAnswers",
                sql: "\"QuestionKind\" IN ('Core', 'Dynamic')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MediaFiles_BodyView",
                schema: "public",
                table: "MediaFiles",
                sql: "\"BodyView\" IS NULL OR (\"MediaType\" = 'BodyPhoto' AND \"BodyView\" IN ('Front', 'Side', 'Back'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodPhotoAnalysisItems_Carbs",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                sql: "\"CarbsG\" IS NULL OR \"CarbsG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodPhotoAnalysisItems_Fat",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                sql: "\"FatG\" IS NULL OR \"FatG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodPhotoAnalysisItems_Protein",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                sql: "\"ProteinG\" IS NULL OR \"ProteinG\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_FoodLogs_DishID",
                schema: "public",
                table: "FoodLogs",
                column: "DishID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodLogs_MealSlotID",
                schema: "public",
                table: "FoodLogs",
                column: "MealSlotID");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogs_Carbs",
                schema: "public",
                table: "FoodLogs",
                sql: "\"CarbsG\" IS NULL OR \"CarbsG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogs_CatalogTarget",
                schema: "public",
                table: "FoodLogs",
                sql: "\"MealID\" IS NULL OR \"DishID\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogs_Fat",
                schema: "public",
                table: "FoodLogs",
                sql: "\"FatG\" IS NULL OR \"FatG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogs_Protein",
                schema: "public",
                table: "FoodLogs",
                sql: "\"ProteinG\" IS NULL OR \"ProteinG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogItems_Carbs",
                schema: "public",
                table: "FoodLogItems",
                sql: "\"CarbsG\" IS NULL OR \"CarbsG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogItems_Fat",
                schema: "public",
                table: "FoodLogItems",
                sql: "\"FatG\" IS NULL OR \"FatG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogItems_Protein",
                schema: "public",
                table: "FoodLogItems",
                sql: "\"ProteinG\" IS NULL OR \"ProteinG\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActivityLogs_Source",
                schema: "public",
                table: "ActivityLogs",
                sql: "\"Source\" IS NULL OR \"Source\" IN ('Phone', 'FitnessService', 'Manual')");

            migrationBuilder.CreateIndex(
                name: "IX_AccountDeletionRequests_UserID_RequestedAt",
                schema: "public",
                table: "AccountDeletionRequests",
                columns: new[] { "UserID", "RequestedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_FoodLogs_MealSlots_MealSlotID",
                schema: "public",
                table: "FoodLogs",
                column: "MealSlotID",
                principalSchema: "public",
                principalTable: "MealSlots",
                principalColumn: "SlotID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FoodLogs_RestaurantDishes_DishID",
                schema: "public",
                table: "FoodLogs",
                column: "DishID",
                principalSchema: "public",
                principalTable: "RestaurantDishes",
                principalColumn: "DishID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FoodLogs_MealSlots_MealSlotID",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_FoodLogs_RestaurantDishes_DishID",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropTable(
                name: "AccountDeletionRequests",
                schema: "public");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RestaurantDishes_Carbs",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RestaurantDishes_Fat",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RestaurantDishes_Protein",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlanQuestionnaireAnswers_Kind",
                schema: "public",
                table: "PlanQuestionnaireAnswers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MediaFiles_BodyView",
                schema: "public",
                table: "MediaFiles");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodPhotoAnalysisItems_Carbs",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodPhotoAnalysisItems_Fat",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodPhotoAnalysisItems_Protein",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropIndex(
                name: "IX_FoodLogs_DishID",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropIndex(
                name: "IX_FoodLogs_MealSlotID",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogs_Carbs",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogs_CatalogTarget",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogs_Fat",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogs_Protein",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogItems_Carbs",
                schema: "public",
                table: "FoodLogItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogItems_Fat",
                schema: "public",
                table: "FoodLogItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogItems_Protein",
                schema: "public",
                table: "FoodLogItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ActivityLogs_Source",
                schema: "public",
                table: "ActivityLogs");

            migrationBuilder.DropColumn(
                name: "PlanningPreferences",
                schema: "public",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "CarbsG",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropColumn(
                name: "FatG",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropColumn(
                name: "ProteinG",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropColumn(
                name: "QuestionKind",
                schema: "public",
                table: "PlanQuestionnaireAnswers");

            migrationBuilder.DropColumn(
                name: "NutritionalDirection",
                schema: "public",
                table: "NutritionAssessments");

            migrationBuilder.DropColumn(
                name: "BodyView",
                schema: "public",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "CarbsG",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropColumn(
                name: "FatG",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropColumn(
                name: "ProteinG",
                schema: "public",
                table: "FoodPhotoAnalysisItems");

            migrationBuilder.DropColumn(
                name: "CarbsG",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropColumn(
                name: "DishID",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropColumn(
                name: "FatG",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropColumn(
                name: "MealSlotID",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropColumn(
                name: "ProteinG",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropColumn(
                name: "CarbsG",
                schema: "public",
                table: "FoodLogItems");

            migrationBuilder.DropColumn(
                name: "FatG",
                schema: "public",
                table: "FoodLogItems");

            migrationBuilder.DropColumn(
                name: "ProteinG",
                schema: "public",
                table: "FoodLogItems");

            migrationBuilder.DropColumn(
                name: "Source",
                schema: "public",
                table: "ActivityLogs");
        }
    }
}
