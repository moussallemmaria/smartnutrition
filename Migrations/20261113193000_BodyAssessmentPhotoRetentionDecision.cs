using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class BodyAssessmentPhotoRetentionDecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // FR-007. Additive nullable column only. Existing rows stay undecided
            // until the user records Save or Delete for that assessment.
            migrationBuilder.AddColumn<DateTime>(
                name: "PhotoRetentionDecidedAt",
                schema: "public",
                table: "BodyAssessments",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PhotoRetentionDecidedAt",
                schema: "public",
                table: "BodyAssessments");
        }
    }
}
