using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations;

/// <summary>
/// FR-023 / FR-024. Sets Free PlanEntitlements.UsageLimit for monthly AI questions (5)
/// and food photo analyses (3). Do not apply to the shared Supabase project without
/// explicit approval — prefer Scripts/ApplyFreeMonthlyUsageLimits.sql when approved.
/// DatabaseMigrationRunner.TargetMigration remains pinned earlier, so migrate-database
/// will not apply this until that constant is intentionally advanced.
/// </summary>
public partial class SetFreeMonthlyAiAndFoodPhotoLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            schema: "public",
            table: "PlanEntitlements",
            keyColumn: "EntitlementID",
            keyValue: new Guid("f0000001-0000-4000-8000-000000000006"),
            column: "UsageLimit",
            value: 5);

        migrationBuilder.UpdateData(
            schema: "public",
            table: "PlanEntitlements",
            keyColumn: "EntitlementID",
            keyValue: new Guid("f0000001-0000-4000-8000-000000000007"),
            column: "UsageLimit",
            value: 3);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            schema: "public",
            table: "PlanEntitlements",
            keyColumn: "EntitlementID",
            keyValue: new Guid("f0000001-0000-4000-8000-000000000006"),
            column: "UsageLimit",
            value: null);

        migrationBuilder.UpdateData(
            schema: "public",
            table: "PlanEntitlements",
            keyColumn: "EntitlementID",
            keyValue: new Guid("f0000001-0000-4000-8000-000000000007"),
            column: "UsageLimit",
            value: null);
    }
}
