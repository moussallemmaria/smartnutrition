using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.PlatformFees;

/// <summary>
/// FR-075. Declares, for the current trusted transaction only, which System Administrator is acting. The triggers
/// from Scripts/ApplyPlatformClinicFees.sql (protect_platform_fee_schedule, protect_clinic_platform_fee) read these
/// settings and re-check that the declared user's stored role is Admin, so a wrong value is rejected rather than
/// trusted. The value always comes from the authenticated caller's ID, never from the request body.
/// <c>set_config(..., true)</c> is transaction-local: it ends with the scope's transaction.
/// </summary>
internal static class PlatformFeeActorSession
{
    public static async Task DeclareSystemAdminAsync(
        ApplicationDbContext db,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        var actor = actorUserId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config({ClinicActorSession.ActorUserIdSetting}, {actor}, true), set_config({ClinicActorSession.ActorRoleSetting}, {DomainRules.Roles.Admin}, true)",
            cancellationToken);
    }
}
