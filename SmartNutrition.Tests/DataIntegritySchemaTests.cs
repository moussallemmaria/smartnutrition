using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// NFR-006. The integrity rules the services rely on stay in the EF model, for each kind of record the requirement
/// names. Reads the model only: it does not show that a database has these rules, or enforces them.
/// </summary>
public class DataIntegritySchemaTests
{
    private static readonly IModel Model = CreateModel();

    [Theory]
    [InlineData(typeof(FoodLog), "MealSlotID", "\"Source\" = 'Plan'")] // one plan log per meal slot
    [InlineData(typeof(FoodPhotoAnalysis), "FoodLogID", "\"FoodLogID\" IS NOT NULL")] // one confirmation per log
    [InlineData(typeof(ScheduledWaterIntake), "WaterLogID", "\"WaterLogID\" IS NOT NULL")] // a drink counts for one occasion
    [InlineData(typeof(ScheduledWaterIntake), "PlanDayID,SortOrder", null)]
    [InlineData(typeof(ProgressMeasurement), "ProgressID,MeasurementName", null)]
    [InlineData(typeof(WeeklyNutritionReport), "UserID,WeekStartDate", null)]
    [InlineData(typeof(PlanDay), "PlanID,PlanDate", null)]
    [InlineData(typeof(PlanQuestionnaire), "ResultingPlanID", "\"ResultingPlanID\" IS NOT NULL")]
    [InlineData(typeof(Payment), "AppointmentID", "'Succeeded'")]
    [InlineData(typeof(Payment), "AppointmentID", "'Pending'")]
    [InlineData(typeof(Payment), "Provider,ProviderReference", "\"ProviderReference\" IS NOT NULL")]
    [InlineData(typeof(ClinicPlatformFee), "ClinicID,PeriodStart", null)]
    public void One_record_rules_are_unique_indexes(Type entity, string columns, string? filterPart)
    {
        Assert.Contains(Model.FindEntityType(entity)!.GetIndexes(), index =>
            index.IsUnique
            && string.Join(",", index.Properties.Select(property => property.Name)) == columns
            && (filterPart is null
                ? index.GetFilter() is null
                : index.GetFilter()?.Contains(filterPart, StringComparison.Ordinal) == true));
    }

    [Theory]
    [InlineData(typeof(FoodLog), "CK_FoodLogs_Quantity")]
    [InlineData(typeof(WaterLog), "CK_WaterLogs_Amount")]
    [InlineData(typeof(ScheduledWaterIntake), "CK_ScheduledWaterIntakes_Log")]
    [InlineData(typeof(ActivityLog), "CK_ActivityLogs_Steps")]
    [InlineData(typeof(Appointment), "CK_Appointments_Time")]
    [InlineData(typeof(Payment), "CK_Payments_Amount")]
    [InlineData(typeof(Payment), "CK_Payments_PurposeTarget")]
    [InlineData(typeof(ProgressRecord), "CK_ProgressRecords_Weight")]
    [InlineData(typeof(MealPlan), "CK_MealPlans_Dates")]
    [InlineData(typeof(MealPlan), "CK_MealPlans_Expiry")]
    public void Value_rules_are_check_constraints(Type entity, string name) =>
        Assert.Contains(Model.FindEntityType(entity)!.GetCheckConstraints(), item => item.Name == name);

    [Theory]
    [InlineData(typeof(FoodLog))]
    [InlineData(typeof(WaterLog))]
    [InlineData(typeof(ActivityLog))]
    [InlineData(typeof(Appointment))]
    [InlineData(typeof(Payment))]
    [InlineData(typeof(ProgressRecord))]
    [InlineData(typeof(MealPlan))]
    public void Every_record_belongs_to_a_user_that_cannot_be_deleted_under_it(Type entity)
    {
        var owner = Assert.Single(Model.FindEntityType(entity)!.GetForeignKeys(), key =>
            key.PrincipalEntityType.ClrType == typeof(User) && key.Properties.Single().Name == "UserID");
        Assert.Equal(DeleteBehavior.Restrict, owner.DeleteBehavior);
    }

    private static IModel CreateModel()
    {
        // Never connects: building the model needs only the provider.
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=localhost;Database=model-only;Username=none").Options);
        return db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;
    }
}
