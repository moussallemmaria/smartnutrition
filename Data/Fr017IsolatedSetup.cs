using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SmartNutrition.Data;

/// <summary>
/// Applies FR-017 schema + meal-swap quota trigger to the isolated Supabase project only.
/// Never targets the shared SmartNutrition project.
/// </summary>
public static class Fr017IsolatedSetup
{
    public static async Task<int> RunAsync(IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var evaluation = Fr017IsolatedProject.Evaluate(configuration);
        if (!evaluation.Ready)
        {
            Console.Error.WriteLine(evaluation.FailureReason);
            return 1;
        }

        Console.WriteLine(
            "FR-017 isolated setup targeting project "
            + evaluation.ProjectRef
            + " as login "
            + evaluation.Login
            + ".");

        try
        {
            await ApplyMigrationsAsync(evaluation.ConnectionString!, cancellationToken);
            Console.WriteLine(
                "Migrations applied through " + DatabaseMigrationRunner.TargetMigration + ".");

            await EnsureApiRoleAsync(evaluation.ConnectionString!, cancellationToken);
            Console.WriteLine("Role " + Fr017IsolatedProject.ApiRoleName + " is present.");

            await ApplyTriggerScriptAsync(evaluation.ConnectionString!, cancellationToken);
            Console.WriteLine("ApplyMealSwapQuotaTrigger.sql applied.");

            var report = await VerifyAsync(evaluation.ConnectionString!, cancellationToken);
            Console.WriteLine(report);
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(DatabaseMigrationRunner.DescribeFailure(exception));
            return 1;
        }
    }

    private static async Task ApplyMigrationsAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        await using var context = new ApplicationDbContext(options);
        await context.Database.MigrateAsync(DatabaseMigrationRunner.TargetMigration, cancellationToken);
    }

    private static async Task EnsureApiRoleAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using (var exists = new NpgsqlCommand(
            """
            SELECT EXISTS (
              SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = @role
            );
            """,
            connection))
        {
            exists.Parameters.AddWithValue("role", Fr017IsolatedProject.ApiRoleName);
            var present = (bool)(await exists.ExecuteScalarAsync(cancellationToken) ?? false);
            if (present)
            {
                return;
            }
        }

        await using var create = new NpgsqlCommand(
            """
            CREATE ROLE smartnutrition_api LOGIN NOINHERIT NOBYPASSRLS NOSUPERUSER NOCREATEDB NOCREATEROLE;
            """,
            connection);
        await create.ExecuteNonQueryAsync(cancellationToken);

        await using var grantAuth = new NpgsqlCommand(
            """
            DO $grant$
            BEGIN
              IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'authenticated') THEN
                EXECUTE 'GRANT authenticated TO smartnutrition_api WITH INHERIT FALSE, SET TRUE';
              END IF;
            END
            $grant$;
            """,
            connection);
        await grantAuth.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ApplyTriggerScriptAsync(string connectionString, CancellationToken cancellationToken)
    {
        var scriptPath = FindScript("ApplyMealSwapQuotaTrigger.sql");
        var sql = await File.ReadAllTextAsync(scriptPath, cancellationToken);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<string> VerifyAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var summary = new StringBuilder();
        summary.AppendLine("FR-017 isolated verification:");

        var triggerPresent = await ScalarBoolAsync(
            connection,
            "SELECT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'meal_changes_enforce_swap');",
            cancellationToken);
        summary.AppendLine("- trigger meal_changes_enforce_swap: " + (triggerPresent ? "present" : "MISSING"));

        var functionPresent = await ScalarBoolAsync(
            connection,
            "SELECT EXISTS (SELECT 1 FROM pg_proc WHERE proname = 'enforce_meal_swap');",
            cancellationToken);
        summary.AppendLine("- function enforce_meal_swap: " + (functionPresent ? "present" : "MISSING"));

        var apiExecute = await ScalarBoolAsync(
            connection,
            "SELECT has_function_privilege('smartnutrition_api', 'public.enforce_meal_swap()', 'EXECUTE');",
            cancellationToken);
        summary.AppendLine("- smartnutrition_api EXECUTE: " + (apiExecute ? "yes" : "no"));

        var authenticatedExecute = await ScalarBoolAsync(
            connection,
            """
            SELECT CASE
              WHEN EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'authenticated')
              THEN has_function_privilege('authenticated', 'public.enforce_meal_swap()', 'EXECUTE')
              ELSE false
            END;
            """,
            cancellationToken);
        summary.AppendLine("- authenticated EXECUTE: " + (authenticatedExecute ? "yes (unexpected)" : "no"));

        var trustedExecute = await ScalarBoolAsync(
            connection,
            """
            SELECT CASE
              WHEN EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_trusted')
              THEN has_function_privilege('smartnutrition_trusted', 'public.enforce_meal_swap()', 'EXECUTE')
              ELSE false
            END;
            """,
            cancellationToken);
        summary.AppendLine("- smartnutrition_trusted EXECUTE: " + (trustedExecute ? "yes (unexpected)" : "no"));

        var concurrency = await RunConcurrencyProbeAsync(connectionString, cancellationToken);
        summary.AppendLine("- concurrent free-swap probe: " + concurrency);

        if (!triggerPresent || !functionPresent || !apiExecute || authenticatedExecute || trustedExecute
            || !concurrency.StartsWith("ok", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("FR-017 isolated verification failed. See report above.");
        }

        return summary.ToString().TrimEnd();
    }

    private static async Task<string> RunConcurrencyProbeAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        var userId = Guid.Parse("01701701-0000-4000-8000-000000000017");
        var planId = Guid.Parse("01701702-0000-4000-8000-000000000017");
        var dayId = Guid.Parse("01701703-0000-4000-8000-000000000017");
        var slotA = Guid.Parse("01701704-0000-4000-8000-000000000017");
        var slotB = Guid.Parse("01701705-0000-4000-8000-000000000017");
        var assessmentId = Guid.Parse("01701708-0000-4000-8000-000000000017");
        var beirut = TimeZoneInfo.FindSystemTimeZoneById("Asia/Beirut");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, beirut));

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using (var db = new ApplicationDbContext(options))
        {
            await CleanupProbeAsync(db, userId, cancellationToken);

            var meals = await db.Meals.AsNoTracking().OrderBy(item => item.Name).Take(2)
                .Select(item => item.MealID).ToListAsync(cancellationToken);
            if (meals.Count < 2)
            {
                return "failed: need at least two seeded meals";
            }

            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "FR017 Probe",
                Email = "fr017-probe@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            db.UserProfiles.Add(new UserProfile
            {
                UserID = userId,
                DateOfBirth = new DateOnly(1995, 1, 1),
                Gender = "Female",
                HeightCm = 165m,
                WeightKg = 60m,
                ActivityLevel = "ModeratelyActive",
                WorkoutType = "Mixed",
                Goal = "LoseWeight",
                PreferredMealsPerDay = 3,
                TimeZone = "Asia/Beirut"
            });
            db.NutritionAssessments.Add(new NutritionAssessment
            {
                AssessmentID = assessmentId,
                UserID = userId,
                AssessedAt = DateTime.UtcNow,
                EstimatedBMI = 22m,
                EstimatedBMR = 1400m,
                EstimatedTDEE = 2000m,
                CalorieTarget = 2000m,
                ProteinTargetG = 100m,
                CarbTargetG = 200m,
                FatTargetG = 70m,
                WaterTargetMl = 2000
            });
            db.MealPlans.Add(new MealPlan
            {
                PlanID = planId,
                UserID = userId,
                AssessmentID = assessmentId,
                StartDate = today,
                EndDate = today.AddDays(2),
                Status = "Active"
            });
            db.PlanDays.Add(new PlanDay
            {
                PlanDayID = dayId,
                PlanID = planId,
                PlanDate = today
            });
            db.MealSlots.AddRange(
                new MealSlot { SlotID = slotA, PlanDayID = dayId, SlotType = "Breakfast" },
                new MealSlot { SlotID = slotB, PlanDayID = dayId, SlotType = "Lunch" });
            await db.SaveChangesAsync(cancellationToken);

            var mealOne = meals[0];
            var mealTwo = meals[1];

            var sequential = await InsertPairAsync(
                connectionString,
                userId,
                slotA,
                slotB,
                mealOne,
                mealTwo,
                Guid.Parse("01701706-0000-4000-8000-000000000017"),
                Guid.Parse("01701707-0000-4000-8000-000000000017"),
                parallel: false,
                cancellationToken);
            if (sequential != "1/1")
            {
                return "failed sequential " + sequential;
            }

            await using (var reset = new ApplicationDbContext(options))
            {
                await reset.MealChanges.Where(item => item.UserID == userId).ExecuteDeleteAsync(cancellationToken);
                await reset.DailyMealSwapQuotas.Where(item => item.UserID == userId).ExecuteDeleteAsync(cancellationToken);
            }

            var raced = await InsertPairAsync(
                connectionString,
                userId,
                slotA,
                slotB,
                mealOne,
                mealTwo,
                Guid.Parse("01701709-0000-4000-8000-000000000017"),
                Guid.Parse("0170170a-0000-4000-8000-000000000017"),
                parallel: true,
                cancellationToken);
            if (raced != "1/1")
            {
                return "failed race " + raced;
            }

            return "ok (sequential 1/1 + concurrent 1/1)";
        }
    }

    private static async Task CleanupProbeAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await db.MealChanges.Where(item => item.UserID == userId).ExecuteDeleteAsync(cancellationToken);
        await db.DailyMealSwapQuotas.Where(item => item.UserID == userId).ExecuteDeleteAsync(cancellationToken);
        await db.MealOptions.Where(item =>
            db.MealSlots.Any(slot => slot.SlotID == item.SlotID
                && db.PlanDays.Any(day => day.PlanDayID == slot.PlanDayID
                    && db.MealPlans.Any(plan => plan.PlanID == day.PlanID && plan.UserID == userId))))
            .ExecuteDeleteAsync(cancellationToken);
        await db.MealSlots.Where(slot =>
            db.PlanDays.Any(day => day.PlanDayID == slot.PlanDayID
                && db.MealPlans.Any(plan => plan.PlanID == day.PlanID && plan.UserID == userId)))
            .ExecuteDeleteAsync(cancellationToken);
        await db.PlanDays.Where(day =>
            db.MealPlans.Any(plan => plan.PlanID == day.PlanID && plan.UserID == userId))
            .ExecuteDeleteAsync(cancellationToken);
        await db.MealPlans.Where(plan => plan.UserID == userId).ExecuteDeleteAsync(cancellationToken);
        await db.NutritionAssessments.Where(item => item.UserID == userId).ExecuteDeleteAsync(cancellationToken);
        await db.UserProfiles.Where(item => item.UserID == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Users.Where(item => item.UserID == userId).ExecuteDeleteAsync(cancellationToken);
    }

    private static async Task<string> InsertPairAsync(
        string connectionString,
        Guid userId,
        Guid slotA,
        Guid slotB,
        Guid mealOne,
        Guid mealTwo,
        Guid changeA,
        Guid changeB,
        bool parallel,
        CancellationToken cancellationToken)
    {
        var success = 0;
        var limited = 0;
        var other = 0;

        async Task OneAsync(Guid changeId, Guid slotId, Guid previous, Guid next)
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);
                await using var insert = new NpgsqlCommand(
                    """
                    INSERT INTO public."MealChanges" (
                      "ChangeID", "SlotID", "UserID", "ChangedAt", "PreviousMealID", "NewMealID")
                    VALUES (@change, @slot, @user, clock_timestamp(), @previous, @next);
                    """,
                    connection);
                insert.Parameters.AddWithValue("change", changeId);
                insert.Parameters.AddWithValue("slot", slotId);
                insert.Parameters.AddWithValue("user", userId);
                insert.Parameters.AddWithValue("previous", previous);
                insert.Parameters.AddWithValue("next", next);
                await insert.ExecuteNonQueryAsync(cancellationToken);
                Interlocked.Increment(ref success);
            }
            catch (PostgresException exception) when (exception.MessageText.Contains(
                "free_swap_limit",
                StringComparison.Ordinal))
            {
                Interlocked.Increment(ref limited);
            }
            catch
            {
                Interlocked.Increment(ref other);
            }
        }

        if (parallel)
        {
            await Task.WhenAll(
                OneAsync(changeA, slotA, mealOne, mealTwo),
                OneAsync(changeB, slotB, mealTwo, mealOne));
        }
        else
        {
            await OneAsync(changeA, slotA, mealOne, mealTwo);
            await OneAsync(changeB, slotB, mealTwo, mealOne);
        }

        return other == 0 ? $"{success}/{limited}" : $"errors={other} success={success} limited={limited}";
    }

    private static async Task<bool> ScalarBoolAsync(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    private static string FindScript(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "Scripts", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            // Content root when running via dotnet run from the repo.
            candidate = Path.Combine(directory.FullName, "SmartNutrition", "Scripts", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"{fileName} was not found.");
    }
}
