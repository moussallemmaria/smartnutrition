using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartNutrition.Data;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261031210000_RetentionLinkAnonymization")]
    public partial class RetentionLinkAnonymization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Lets an approved anonymize step clear the user link. Existing rows keep their user id.
            // ON DELETE stays RESTRICT, so a leftover link still blocks removal of Users.
            foreach (var table in new[]
            {
                "MedicalConditions",
                "Payments",
                "Subscriptions",
                "FeatureUsageEvents",
                "Appointments"
            })
            {
                // Existing rows keep their user id. Policies are restored unchanged.
                migrationBuilder.Sql(PolicyRewrite.Suspend(table));
                migrationBuilder.AlterColumn<Guid>(
                    name: "UserID",
                    schema: "public",
                    table: table,
                    type: "uuid",
                    nullable: true,
                    oldClrType: typeof(Guid),
                    oldType: "uuid");
                migrationBuilder.Sql(PolicyRewrite.Restore(table));
            }

            migrationBuilder.AddColumn<string>(
                name: "SubjectFingerprint",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountDeletionRequests_SubjectFingerprint",
                schema: "public",
                table: "AccountDeletionRequests",
                column: "SubjectFingerprint");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AccountDeletionRequests_SubjectFingerprint",
                schema: "public",
                table: "AccountDeletionRequests");

            migrationBuilder.DropColumn(
                name: "SubjectFingerprint",
                schema: "public",
                table: "AccountDeletionRequests");

            foreach (var table in new[]
            {
                "MedicalConditions",
                "Payments",
                "Subscriptions",
                "FeatureUsageEvents",
                "Appointments"
            })
            {
                migrationBuilder.AlterColumn<Guid>(
                    name: "UserID",
                    schema: "public",
                    table: table,
                    type: "uuid",
                    nullable: false,
                    oldClrType: typeof(Guid),
                    oldType: "uuid",
                    oldNullable: true);
            }
        }
    }
}
