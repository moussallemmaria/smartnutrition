using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddConsultationCurrencyCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConsultationCurrency",
                schema: "public",
                table: "Dietitians",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConsultationCurrency",
                schema: "public",
                table: "Appointments",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserProfiles_BudgetCurrencyCode",
                schema: "public",
                table: "UserProfiles",
                sql: "\"BudgetCurrency\" IS NULL OR \"BudgetCurrency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RestaurantDishes_CurrencyCode",
                schema: "public",
                table: "RestaurantDishes",
                sql: "\"Currency\" IS NULL OR \"Currency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payments_CurrencyCode",
                schema: "public",
                table: "Payments",
                sql: "\"Currency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealPlans_CostCurrencyCode",
                schema: "public",
                table: "MealPlans",
                sql: "\"CostCurrency\" IS NULL OR \"CostCurrency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FoodPrices_CurrencyCode",
                schema: "public",
                table: "FoodPrices",
                sql: "\"Currency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dietitians_CurrencyCode",
                schema: "public",
                table: "Dietitians",
                sql: "\"ConsultationCurrency\" IS NULL OR \"ConsultationCurrency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dietitians_PriceCurrency",
                schema: "public",
                table: "Dietitians",
                sql: "(\"ConsultationPrice\" IS NULL AND \"ConsultationCurrency\" IS NULL) OR (\"ConsultationPrice\" IS NOT NULL AND \"ConsultationCurrency\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ClinicPlatformFees_CurrencyCode",
                schema: "public",
                table: "ClinicPlatformFees",
                sql: "\"Currency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Appointments_CurrencyCode",
                schema: "public",
                table: "Appointments",
                sql: "\"ConsultationCurrency\" ~ '^[A-Z]{3}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_UserProfiles_BudgetCurrencyCode",
                schema: "public",
                table: "UserProfiles");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RestaurantDishes_CurrencyCode",
                schema: "public",
                table: "RestaurantDishes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payments_CurrencyCode",
                schema: "public",
                table: "Payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealPlans_CostCurrencyCode",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FoodPrices_CurrencyCode",
                schema: "public",
                table: "FoodPrices");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dietitians_CurrencyCode",
                schema: "public",
                table: "Dietitians");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dietitians_PriceCurrency",
                schema: "public",
                table: "Dietitians");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ClinicPlatformFees_CurrencyCode",
                schema: "public",
                table: "ClinicPlatformFees");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Appointments_CurrencyCode",
                schema: "public",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "ConsultationCurrency",
                schema: "public",
                table: "Dietitians");

            migrationBuilder.DropColumn(
                name: "ConsultationCurrency",
                schema: "public",
                table: "Appointments");
        }
    }
}
