using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-073 (D1). Declares, for the current trusted transaction only, which appointment the FR-065 reschedule is
/// replacing. The database trigger appointments_clinic_ownership accepts a replacement (an insert with
/// RescheduledFromAppointmentID) only from the trusted backend, only when this setting names that same original,
/// and only when the original is already Rescheduled with the same user and dietitian; it then copies the
/// original's ClinicID and ClinicAttribution exactly. <c>set_config(..., true)</c> ends with the transaction.
/// Only <see cref="AppointmentBookingService.RescheduleAsync"/> calls this, with the original it has just moved
/// to Rescheduled in the same transaction.
/// </summary>
internal static class AppointmentRescheduleSession
{
    public const string OriginalSetting = "smartnutrition.reschedule_original_id";

    public static async Task DeclareAsync(
        ApplicationDbContext db,
        Guid originalAppointmentId,
        CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        var original = originalAppointmentId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config({OriginalSetting}, {original}, true)",
            cancellationToken);
    }
}
