using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    // FR-083 (proposed): keeps the EF model snapshot in step with the model. Not applied anywhere:
    // the database schema comes from the owner-approved Scripts/ProposedFr083SubscriptionManagement.sql
    // (isolated project only), and DatabaseMigrationRunner.TargetMigration stays pinned.
    /// <inheritdoc />
    public partial class AddSubscriptionManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Subscriptions_Status",
                schema: "public",
                table: "Subscriptions");

            migrationBuilder.AddColumn<DateTime>(
                name: "UserCancelledAt",
                schema: "public",
                table: "Subscriptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AdminCancelledAt",
                schema: "public",
                table: "Subscriptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SubscriptionPeriods",
                schema: "public",
                columns: table => new
                {
                    SubscriptionPeriodID = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriptionID = table.Column<Guid>(type: "uuid", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    PaymentID = table.Column<Guid>(type: "uuid", nullable: true),
                    GrantedByUserID = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPeriods", x => x.SubscriptionPeriodID);
                    table.CheckConstraint("CK_SubscriptionPeriods_Dates", "\"StartDate\" <= \"EndDate\"");
                    table.CheckConstraint("CK_SubscriptionPeriods_Provenance", "(\"Source\" = 'Paid' AND \"PaymentID\" IS NOT NULL AND \"GrantedByUserID\" IS NULL) OR (\"Source\" = 'Granted' AND \"PaymentID\" IS NULL AND \"Reason\" IS NOT NULL)");
                    table.CheckConstraint("CK_SubscriptionPeriods_Source", "\"Source\" IN ('Paid', 'Granted')");
                    table.ForeignKey(
                        name: "FK_SubscriptionPeriods_Payments_PaymentID",
                        column: x => x.PaymentID,
                        principalSchema: "public",
                        principalTable: "Payments",
                        principalColumn: "PaymentID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubscriptionPeriods_Subscriptions_SubscriptionID",
                        column: x => x.SubscriptionID,
                        principalSchema: "public",
                        principalTable: "Subscriptions",
                        principalColumn: "SubscriptionID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubscriptionPeriods_Users_GrantedByUserID",
                        column: x => x.GrantedByUserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Subscriptions_Status",
                schema: "public",
                table: "Subscriptions",
                sql: "\"Status\" IN ('Active', 'Expired', 'Cancelled', 'Pending')");

            migrationBuilder.CreateIndex(
                name: "UX_Payments_OnePendingSubscriptionAttempt",
                schema: "public",
                table: "Payments",
                column: "UserID",
                unique: true,
                filter: "\"Purpose\" = 'Subscription' AND \"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPeriods_GrantedByUserID",
                schema: "public",
                table: "SubscriptionPeriods",
                column: "GrantedByUserID");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPeriods_PaymentID",
                schema: "public",
                table: "SubscriptionPeriods",
                column: "PaymentID",
                unique: true,
                filter: "\"PaymentID\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPeriods_SubscriptionID_StartDate",
                schema: "public",
                table: "SubscriptionPeriods",
                columns: new[] { "SubscriptionID", "StartDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Payments_OnePendingSubscriptionAttempt",
                schema: "public",
                table: "Payments");

            migrationBuilder.DropTable(
                name: "SubscriptionPeriods",
                schema: "public");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Subscriptions_Status",
                schema: "public",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "UserCancelledAt",
                schema: "public",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "AdminCancelledAt",
                schema: "public",
                table: "Subscriptions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Subscriptions_Status",
                schema: "public",
                table: "Subscriptions",
                sql: "\"Status\" IN ('Active', 'Expired', 'Cancelled')");
        }
    }
}
