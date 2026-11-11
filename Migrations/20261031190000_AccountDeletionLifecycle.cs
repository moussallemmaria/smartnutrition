using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartNutrition.Data;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261031190000_AccountDeletionLifecycle")]
    public partial class AccountDeletionLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing rows stay Unreviewed, with no scheduled date, so they are not processed.
            migrationBuilder.AddColumn<string>(
                name: "Status",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Unreviewed");

            migrationBuilder.AddColumn<DateTime>(
                name: "ScheduledDeletionAt",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAt",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProcessingStartedAt",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProcessedAt",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FailureCount",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastFailureAt",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureCode",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProgressCheckpoint",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReminderSentAt",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ReviewedForProcessing",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // PostgreSQL refuses to change a column that a row-level policy still references.
            migrationBuilder.Sql(PolicyRewrite.Suspend("AccountDeletionRequests"));

            migrationBuilder.AlterColumn<Guid>(
                name: "UserID",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.Sql(PolicyRewrite.Restore("AccountDeletionRequests"));

            migrationBuilder.DropForeignKey(
                name: "FK_AccountDeletionRequests_Users_UserID",
                schema: "public",
                table: "AccountDeletionRequests");

            migrationBuilder.AddForeignKey(
                name: "FK_AccountDeletionRequests_Users_UserID",
                schema: "public",
                table: "AccountDeletionRequests",
                column: "UserID",
                principalSchema: "public",
                principalTable: "Users",
                principalColumn: "UserID",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.CreateIndex(
                name: "IX_AccountDeletionRequests_UserID",
                schema: "public",
                table: "AccountDeletionRequests",
                column: "UserID",
                unique: true,
                filter: "\"Status\" IN ('Pending', 'Processing', 'Failed')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountDeletionRequests_Status",
                schema: "public",
                table: "AccountDeletionRequests",
                sql: "\"Status\" IN ('Unreviewed', 'Pending', 'Cancelled', 'Processing', 'Completed', 'Failed')");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_Type",
                schema: "public",
                table: "Notifications");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_Type",
                schema: "public",
                table: "Notifications",
                sql: "\"NotificationType\" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress', 'AccountDeletion')");

            migrationBuilder.DropCheckConstraint(
                name: "CK_NotificationPreferences_Type",
                schema: "public",
                table: "NotificationPreferences");

            migrationBuilder.AddCheckConstraint(
                name: "CK_NotificationPreferences_Type",
                schema: "public",
                table: "NotificationPreferences",
                sql: "\"NotificationType\" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress', 'AccountDeletion')");

            // The signed-in user may mark their own request Cancelled. This does not
            // delete the row or any account data.
            migrationBuilder.Sql(
                """
                GRANT UPDATE ("Status", "CancelledAt") ON TABLE public."AccountDeletionRequests" TO authenticated;
                DROP POLICY IF EXISTS deletion_requests_update ON public."AccountDeletionRequests";
                CREATE POLICY deletion_requests_update ON public."AccountDeletionRequests"
                    FOR UPDATE TO authenticated
                    USING ("UserID" = auth.uid())
                    WITH CHECK ("UserID" = auth.uid() AND "Status" = 'Cancelled');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP POLICY IF EXISTS deletion_requests_update ON public."AccountDeletionRequests";
                REVOKE UPDATE ("Status", "CancelledAt") ON TABLE public."AccountDeletionRequests" FROM authenticated;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_NotificationPreferences_Type",
                schema: "public",
                table: "NotificationPreferences");

            migrationBuilder.AddCheckConstraint(
                name: "CK_NotificationPreferences_Type",
                schema: "public",
                table: "NotificationPreferences",
                sql: "\"NotificationType\" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress')");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_Type",
                schema: "public",
                table: "Notifications");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_Type",
                schema: "public",
                table: "Notifications",
                sql: "\"NotificationType\" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress')");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountDeletionRequests_Status",
                schema: "public",
                table: "AccountDeletionRequests");

            migrationBuilder.DropIndex(
                name: "IX_AccountDeletionRequests_UserID",
                schema: "public",
                table: "AccountDeletionRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountDeletionRequests_Users_UserID",
                schema: "public",
                table: "AccountDeletionRequests");

            migrationBuilder.AlterColumn<Guid>(
                name: "UserID",
                schema: "public",
                table: "AccountDeletionRequests",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountDeletionRequests_Users_UserID",
                schema: "public",
                table: "AccountDeletionRequests",
                column: "UserID",
                principalSchema: "public",
                principalTable: "Users",
                principalColumn: "UserID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.DropColumn(name: "ReviewedForProcessing", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "ReminderSentAt", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "ProgressCheckpoint", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "FailureCode", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "LastFailureAt", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "FailureCount", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "ProcessedAt", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "ProcessingStartedAt", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "CancelledAt", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "ScheduledDeletionAt", schema: "public", table: "AccountDeletionRequests");
            migrationBuilder.DropColumn(name: "Status", schema: "public", table: "AccountDeletionRequests");
        }
    }
}
