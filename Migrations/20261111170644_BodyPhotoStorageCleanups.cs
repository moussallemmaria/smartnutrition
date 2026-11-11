using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class BodyPhotoStorageCleanups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Applied on the shared database with Scripts/ApplyBodyPhotoStorageCleanupsRls.sql.
            migrationBuilder.CreateTable(
                name: "BodyPhotoStorageCleanups",
                schema: "public",
                columns: table => new
                {
                    CleanupID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    BodyAssessmentID = table.Column<Guid>(type: "uuid", nullable: false),
                    Bucket = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    BodyView = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LastFailureCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BodyPhotoStorageCleanups", x => x.CleanupID);
                    table.CheckConstraint("CK_BodyPhotoStorageCleanups_Bucket", "\"Bucket\" = 'nutrition-photos'");
                    table.CheckConstraint(
                        "CK_BodyPhotoStorageCleanups_OwnedPath",
                        "\"StoragePath\" ~ ('^' || \"UserID\"::text || '/[A-Za-z0-9._-]{1,200}$')");
                    table.CheckConstraint(
                        "CK_BodyPhotoStorageCleanups_Status",
                        "\"Status\" IN ('Pending', 'Completed')");
                    table.ForeignKey(
                        name: "FK_BodyPhotoStorageCleanups_BodyAssessments_BodyAssessmentID",
                        column: x => x.BodyAssessmentID,
                        principalSchema: "public",
                        principalTable: "BodyAssessments",
                        principalColumn: "BodyAssessmentID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BodyPhotoStorageCleanups_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BodyPhotoStorageCleanups_BodyAssessmentID",
                schema: "public",
                table: "BodyPhotoStorageCleanups",
                column: "BodyAssessmentID");

            migrationBuilder.CreateIndex(
                name: "IX_BodyPhotoStorageCleanups_UserID_Status",
                schema: "public",
                table: "BodyPhotoStorageCleanups",
                columns: new[] { "UserID", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BodyPhotoStorageCleanups",
                schema: "public");
        }
    }
}
