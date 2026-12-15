using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Clinics;

/// <summary>
/// FR-073. Declares, for the current trusted transaction only, which clinic administrator is acting.
/// The database triggers from Scripts/ApplyAppointmentClinicOwnership.sql read these settings to
/// authorise a Dietitians.ClinicID change (dietitians_protect_clinic) and to record the actor in
/// DietitianClinicChanges and DietitianAvailabilityChanges. The triggers re-check the declared user's
/// stored role and clinic ownership, so a wrong value is rejected rather than trusted.
/// The value always comes from the authenticated caller's ID, never from the request body.
/// <c>set_config(..., true)</c> is transaction-local: it ends with the scope's transaction.
/// </summary>
internal static class ClinicActorSession
{
    public const string ActorUserIdSetting = "smartnutrition.actor_user_id";
    public const string ActorRoleSetting = "smartnutrition.actor_role";

    public static async Task DeclareClinicAdminAsync(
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
            $"SELECT set_config({ActorUserIdSetting}, {actor}, true), set_config({ActorRoleSetting}, {DomainRules.Roles.ClinicAdmin}, true)",
            cancellationToken);
    }
}
