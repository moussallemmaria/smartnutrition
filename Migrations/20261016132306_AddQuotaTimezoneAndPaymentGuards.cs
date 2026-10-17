using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddQuotaTimezoneAndPaymentGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TimeZone",
                schema: "public",
                table: "UserProfiles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "Asia/Beirut");

            migrationBuilder.CreateTable(
                name: "DailyMealSwapQuotas",
                schema: "public",
                columns: table => new
                {
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    SwapDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FreeSwapsUsed = table.Column<int>(type: "integer", nullable: false),
                    ExtraSwapsUsed = table.Column<int>(type: "integer", nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyMealSwapQuotas", x => new { x.UserID, x.SwapDate });
                    table.CheckConstraint("CK_DailyMealSwapQuotas_Extra", "\"ExtraSwapsUsed\" >= 0");
                    table.CheckConstraint("CK_DailyMealSwapQuotas_Free", "\"FreeSwapsUsed\" IN (0, 1)");
                    table.ForeignKey(
                        name: "FK_DailyMealSwapQuotas_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Payments_OneSucceededDeposit",
                schema: "public",
                table: "Payments",
                column: "AppointmentID",
                unique: true,
                filter: "\"Purpose\" = 'AppointmentDeposit' AND \"Status\" = 'Succeeded'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MediaFiles_OwnedPath",
                schema: "public",
                table: "MediaFiles",
                sql: "\"StoragePath\" ~ ('^' || \"UserID\"::text || '/[A-Za-z0-9._-]{1,200}$')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailyMealSwapQuotas",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "UX_Payments_OneSucceededDeposit",
                schema: "public",
                table: "Payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MediaFiles_OwnedPath",
                schema: "public",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "TimeZone",
                schema: "public",
                table: "UserProfiles");
        }
    }
}
