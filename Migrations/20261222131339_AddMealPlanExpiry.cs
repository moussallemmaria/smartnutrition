using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddMealPlanExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MealPlans_Status",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiredAt",
                schema: "public",
                table: "MealPlans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ExpiredByAssessmentID",
                schema: "public",
                table: "MealPlans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiredOn",
                schema: "public",
                table: "MealPlans",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MealPlans_ExpiredByAssessmentID",
                schema: "public",
                table: "MealPlans",
                column: "ExpiredByAssessmentID");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealPlans_Expiry",
                schema: "public",
                table: "MealPlans",
                sql: "(\"Status\" = 'Expired') = (\"ExpiredAt\" IS NOT NULL AND \"ExpiredOn\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealPlans_Status",
                schema: "public",
                table: "MealPlans",
                sql: "\"Status\" IN ('Draft', 'Active', 'Completed', 'Expired')");

            migrationBuilder.AddForeignKey(
                name: "FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID",
                schema: "public",
                table: "MealPlans",
                column: "ExpiredByAssessmentID",
                principalSchema: "public",
                principalTable: "NutritionAssessments",
                principalColumn: "AssessmentID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropIndex(
                name: "IX_MealPlans_ExpiredByAssessmentID",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealPlans_Expiry",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MealPlans_Status",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropColumn(
                name: "ExpiredAt",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropColumn(
                name: "ExpiredByAssessmentID",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.DropColumn(
                name: "ExpiredOn",
                schema: "public",
                table: "MealPlans");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MealPlans_Status",
                schema: "public",
                table: "MealPlans",
                sql: "\"Status\" IN ('Draft', 'Active', 'Completed')");

        }
    }
}
