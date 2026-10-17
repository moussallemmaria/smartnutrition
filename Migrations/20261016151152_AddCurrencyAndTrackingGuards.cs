using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddCurrencyAndTrackingGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodPhotoAnalyses_Confirmed",
                schema: "public",
                table: "FoodPhotoAnalyses");

            migrationBuilder.AddColumn<string>(
                name: "BudgetCurrency",
                schema: "public",
                table: "UserProfiles",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "WaterLogID",
                schema: "public",
                table: "ScheduledWaterIntakes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                schema: "public",
                table: "RestaurantDishes",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CostCurrency",
                schema: "public",
                table: "MealPlans",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "PreviousMealID",
                schema: "public",
                table: "MealChanges",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "NewMealID",
                schema: "public",
                table: "MealChanges",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "NewDishID",
                schema: "public",
                table: "MealChanges",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PreviousDishID",
                schema: "public",
                table: "MealChanges",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserProfiles_BudgetCurrency",
                schema: "public",
                table: "UserProfiles",
                sql: "(\"DailyBudget\" IS NULL AND \"BudgetCurrency\" IS NULL) OR (\"DailyBudget\" IS NOT NULL AND \"BudgetCurrency\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "UX_ScheduledWaterIntakes_WaterLog",
                schema: "public",
                table: "ScheduledWaterIntakes",
                column: "WaterLogID",
                unique: true,
                filter: "\"WaterLogID\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ScheduledWaterIntakes_Log",
                schema: "public",
                table: "ScheduledWaterIntakes",
                sql: "\"WaterLogID\" IS NULL OR \"Status\" = 'Completed'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RestaurantDishes_PriceCurrency",
                schema: "public",
                table: "RestaurantDishes",
                sql: "(\"Price\" IS NULL AND \"Currency\" IS NULL) OR (\"Price\" IS NOT NULL AND \"Currency\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealPlans_CostCurrency",
                schema: "public",
                table: "MealPlans",
                sql: "(\"EstimatedCost\" IS NULL AND \"CostCurrency\" IS NULL) OR (\"EstimatedCost\" IS NOT NULL AND \"CostCurrency\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_MealChanges_NewDishID",
                schema: "public",
                table: "MealChanges",
                column: "NewDishID");

            migrationBuilder.CreateIndex(
                name: "IX_MealChanges_PreviousDishID",
                schema: "public",
                table: "MealChanges",
                column: "PreviousDishID");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealChanges_Targets",
                schema: "public",
                table: "MealChanges",
                sql: "((\"PreviousMealID\" IS NOT NULL AND \"PreviousDishID\" IS NULL) OR (\"PreviousMealID\" IS NULL AND \"PreviousDishID\" IS NOT NULL))\r\nAND ((\"NewMealID\" IS NOT NULL AND \"NewDishID\" IS NULL) OR (\"NewMealID\" IS NULL AND \"NewDishID\" IS NOT NULL))\r\nAND (\"PreviousMealID\" IS DISTINCT FROM \"NewMealID\" OR \"PreviousDishID\" IS DISTINCT FROM \"NewDishID\")");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodPhotoAnalyses_Confirmed",
                schema: "public",
                table: "FoodPhotoAnalyses",
                sql: "(\"Status\" = 'Confirmed' AND \"FoodLogID\" IS NOT NULL)\r\nOR (\"Status\" <> 'Confirmed' AND \"FoodLogID\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodLogs_AiConfirmed",
                schema: "public",
                table: "FoodLogs",
                sql: "\"Source\" <> 'AI' OR \"ConfirmedByUser\" = TRUE");

            migrationBuilder.AddForeignKey(
                name: "FK_MealChanges_RestaurantDishes_NewDishID",
                schema: "public",
                table: "MealChanges",
                column: "NewDishID",
                principalSchema: "public",
                principalTable: "RestaurantDishes",
                principalColumn: "DishID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MealChanges_RestaurantDishes_PreviousDishID",
                schema: "public",
                table: "MealChanges",
                column: "PreviousDishID",
                principalSchema: "public",
                principalTable: "RestaurantDishes",
                principalColumn: "DishID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduledWaterIntakes_WaterLogs_WaterLogID",
                schema: "public",
                table: "ScheduledWaterIntakes",
                column: "WaterLogID",
                principalSchema: "public",
                principalTable: "WaterLogs",
                principalColumn: "WaterLogID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MealChanges_RestaurantDishes_NewDishID",
                schema: "public",
                table: "MealChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_MealChanges_RestaurantDishes_PreviousDishID",
                schema: "public",
                table: "MealChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduledWaterIntakes_WaterLogs_WaterLogID",
                schema: "public",
                table: "ScheduledWaterIntakes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UserProfiles_BudgetCurrency",
                schema: "public",
                table: "UserProfiles");

            migrationBuilder.DropIndex(
                name: "UX_ScheduledWaterIntakes_WaterLog",
                schema: "public",
                table: "ScheduledWaterIntakes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ScheduledWaterIntakes_Log",
                schema: "public",
                table: "ScheduledWaterIntakes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RestaurantDishes_PriceCurrency",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealPlans_CostCurrency",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropIndex(
                name: "IX_MealChanges_NewDishID",
                schema: "public",
                table: "MealChanges");

            migrationBuilder.DropIndex(
                name: "IX_MealChanges_PreviousDishID",
                schema: "public",
                table: "MealChanges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealChanges_Targets",
                schema: "public",
                table: "MealChanges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodPhotoAnalyses_Confirmed",
                schema: "public",
                table: "FoodPhotoAnalyses");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodLogs_AiConfirmed",
                schema: "public",
                table: "FoodLogs");

            migrationBuilder.DropColumn(
                name: "BudgetCurrency",
                schema: "public",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "WaterLogID",
                schema: "public",
                table: "ScheduledWaterIntakes");

            migrationBuilder.DropColumn(
                name: "Currency",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropColumn(
                name: "CostCurrency",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropColumn(
                name: "NewDishID",
                schema: "public",
                table: "MealChanges");

            migrationBuilder.DropColumn(
                name: "PreviousDishID",
                schema: "public",
                table: "MealChanges");

            migrationBuilder.AlterColumn<Guid>(
                name: "PreviousMealID",
                schema: "public",
                table: "MealChanges",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "NewMealID",
                schema: "public",
                table: "MealChanges",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodPhotoAnalyses_Confirmed",
                schema: "public",
                table: "FoodPhotoAnalyses",
                sql: "\"Status\" <> 'Confirmed' OR \"FoodLogID\" IS NOT NULL");
        }
    }
}
