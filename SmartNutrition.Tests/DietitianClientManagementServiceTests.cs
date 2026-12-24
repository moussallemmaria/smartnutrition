using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

public sealed class DietitianClientManagementServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Dietitian_can_list_only_active_assigned_clients()
    {
        var db = await Fixture.CreateDietitianAsync();
        var mine = await db.SeedAssignedClientAsync("Assigned Client", goal: "Lose weight");
        await db.SeedAssignedClientAsync("Ended Client", status: "Ended");
        await db.SeedUnassignedClientAsync("Unassigned Client");
        var otherDietitian = await Fixture.CreateDietitianAsync();
        await otherDietitian.SeedAssignedClientAsync("Other Dietitian Client");

        var result = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var item = Assert.Single(result.Value!.Items);
        Assert.Equal(mine, item.ClientId);
        Assert.Equal("Assigned Client", item.DisplayName);
        Assert.Equal("Active", item.AssignmentStatus);
        Assert.Equal("Lose weight", item.Goal);
        Assert.Null(GetEmailProperty(item));
        Assert.DoesNotContain("@", JsonSerializer.Serialize(item));
    }

    [Fact]
    public async Task Dietitian_can_open_assigned_client_with_nested_sections()
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedAssignedClientAsync(
            "Maya Client",
            goal: "Maintain",
            withAssessment: true,
            withPlan: true,
            withAppointment: true,
            withProgress: true,
            allergy: "Peanuts",
            preference: "Vegetarian");

        var result = await db.CreateService().GetAsync(db.DietitianId, clientId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var detail = result.Value!;
        Assert.Equal(clientId, detail.Overview.ClientId);
        Assert.Equal("Maya Client", detail.Overview.DisplayName);
        Assert.Equal("Maintain", detail.Overview.Goal);
        Assert.Contains("Peanuts", detail.Overview.Allergies);
        Assert.Contains("Vegetarian", detail.Overview.DietaryPreferences);
        Assert.Single(detail.Assessments);
        Assert.Single(detail.Plans);
        Assert.Single(detail.Appointments);
        Assert.Equal(db.DietitianId, // appointment scoped: only this dietitian's row exists
            (await db.CreateContext().Appointments.SingleAsync()).DietitianID);
        Assert.Single(detail.Progress);
        Assert.Null(GetEmailProperty(detail.Overview));
        Assert.DoesNotContain("@example", JsonSerializer.Serialize(detail));
    }

    // NFR-005: with name-only database rules the restricted login sees no profile row, so the details must come from
    // the trusted login, and only while the assignment is Active there too.
    [Theory]
    [InlineData("Active", true)]
    [InlineData("Ended", false)]
    [InlineData(null, false)]
    public async Task Profile_details_come_from_the_trusted_login_for_active_assignments_only(string? trustedStatus, bool visible)
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedAssignedClientAsync("Name Only Client", goal: "Restricted goal");
        var trusted = await Fixture.CreateDietitianAsync();
        await using (var context = trusted.CreateContext())
        {
            context.UserProfiles.Add(new UserProfile
            {
                UserID = clientId,
                Goal = "Trusted goal",
                ActivityLevel = "Light",
                Gender = "Female",
                HeightCm = 161m,
                WeightKg = 61m,
                PreferredMealsPerDay = 4,
                DateOfBirth = new DateOnly(1991, 3, 7),
                DailyBudget = 98765m,
                BudgetCurrency = "USD",
                PlanningPreferences = "private planning note",
            });
            if (trustedStatus is not null)
            {
                context.ClientAssignments.Add(new ClientAssignment
                {
                    DietitianID = db.DietitianId,
                    UserID = clientId,
                    AssignedAt = Now.UtcDateTime,
                    Status = trustedStatus,
                });
            }

            await context.SaveChangesAsync();
        }

        var service = db.CreateService(trusted);
        var detail = (await service.GetAsync(db.DietitianId, clientId, CancellationToken.None)).Value!;
        var item = Assert.Single((await service.ListAsync(db.DietitianId, null, CancellationToken.None)).Value!.Items);

        Assert.Equal("Name Only Client", detail.Overview.DisplayName);
        Assert.Equal("Name Only Client", item.DisplayName);
        Assert.Equal(visible ? "Trusted goal" : null, detail.Overview.Goal);
        Assert.Equal(visible ? "Trusted goal" : null, item.Goal);
        Assert.Equal(visible ? "Light" : null, detail.Overview.ActivityLevel);
        Assert.Equal(visible ? "Female" : null, detail.Overview.Gender);
        Assert.Equal(visible ? 161m : null, detail.Overview.HeightCm);
        Assert.Equal(visible ? 61m : null, detail.Overview.WeightKg);
        Assert.Equal(visible ? (short)4 : null, detail.Overview.PreferredMealsPerDay);
        var json = JsonSerializer.Serialize(detail) + JsonSerializer.Serialize(item);
        foreach (var hidden in new[] { "1991", "98765", "private planning note" })
        {
            Assert.DoesNotContain(hidden, json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Empty_nested_sections_are_empty_lists_not_null()
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedAssignedClientAsync("Sparse Client");

        var result = await db.CreateService().GetAsync(db.DietitianId, clientId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Empty(result.Value!.Assessments);
        Assert.Empty(result.Value.Plans);
        Assert.Empty(result.Value.Appointments);
        Assert.Empty(result.Value.Progress);
    }

    [Fact]
    public async Task Search_filters_assigned_clients_by_name_and_goal()
    {
        var db = await Fixture.CreateDietitianAsync();
        await db.SeedAssignedClientAsync("Alpha Client", goal: "Cut");
        await db.SeedAssignedClientAsync("Beta Client", goal: "Bulk");

        var byName = await db.CreateService().ListAsync(
            db.DietitianId, new DietitianClientListQuery { Q = "alpha" }, CancellationToken.None);
        Assert.Equal("Alpha Client", Assert.Single(byName.Value!.Items).DisplayName);

        var byGoal = await db.CreateService().ListAsync(
            db.DietitianId, new DietitianClientListQuery { Q = "bulk" }, CancellationToken.None);
        Assert.Equal("Beta Client", Assert.Single(byGoal.Value!.Items).DisplayName);
    }

    [Fact]
    public async Task Dietitian_cannot_list_or_open_another_dietitians_client()
    {
        var owner = await Fixture.CreateDietitianAsync();
        var clientId = await owner.SeedAssignedClientAsync("Owned Client");
        var stranger = await Fixture.CreateDietitianAsync();

        // Share the same in-memory store by copying assignment into stranger's DB is wrong —
        // seed the foreign assignment into stranger's context pointing at stranger's DB users.
        await stranger.SeedForeignAssignmentAsync(owner.DietitianId, clientId, "Owned Client");

        var list = await stranger.CreateService().ListAsync(stranger.DietitianId, null, CancellationToken.None);
        Assert.Empty(list.Value!.Items);

        var detail = await stranger.CreateService().GetAsync(stranger.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, detail.Outcome);
    }

    [Fact]
    public async Task Dietitian_cannot_open_unassigned_client()
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedUnassignedClientAsync("No Assignment");

        var result = await db.CreateService().GetAsync(db.DietitianId, clientId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Appointments_for_other_dietitian_are_not_returned()
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedAssignedClientAsync("Shared Looking Client");
        var other = Guid.NewGuid();
        await using (var context = db.CreateContext())
        {
            context.Users.Add(new User
            {
                UserID = other,
                FullName = "Other Dietitian",
                Email = $"{other:N}@dietitian.test",
                Role = "Dietitian",
                CreatedAt = Now.UtcDateTime,
            });
            context.Dietitians.Add(new Dietitian
            {
                DietitianID = other,
                VerificationStatus = "Verified",
                OffersOnline = true,
                OffersInPerson = false,
            });
            context.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(),
                UserID = clientId,
                DietitianID = other,
                StartsAt = Now.UtcDateTime.AddDays(1),
                EndsAt = Now.UtcDateTime.AddDays(1).AddHours(1),
                Mode = "Online",
                Status = "Booked",
                ConsultationPriceSnapshot = 40m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 20m,
            });
            await context.SaveChangesAsync();
        }

        var result = await db.CreateService().GetAsync(db.DietitianId, clientId, CancellationToken.None);
        Assert.Empty(result.Value!.Appointments);
    }

    [Fact]
    public async Task Unauthenticated_controller_returns_unauthorized()
    {
        var db = await Fixture.CreateDietitianAsync();
        var controller = new DietitianClientController(
            db.CreateService(),
            NullLogger<DietitianClientController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) },
            },
        };

        var result = await controller.List(null, CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Regular_user_and_clinic_admin_are_forbidden()
    {
        foreach (var role in new[] { "User", "ClinicAdmin", "Admin" })
        {
            var db = await Fixture.CreateCallerAsync(role);
            var result = await db.CreateService().ListAsync(db.CallerId, null, CancellationToken.None);
            Assert.Equal(MealPlanOutcome.NotDietitian, result.Outcome);
        }
    }

    [Fact]
    public async Task Authenticated_dietitian_controller_returns_ok()
    {
        var db = await Fixture.CreateDietitianAsync();
        await db.SeedAssignedClientAsync("Controller Client");
        var controller = CreateAuthenticatedController(db, db.DietitianId);

        var result = await controller.List(null, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result);
        var body = Assert.IsType<DietitianClientListResponse>(ok.Value);
        Assert.Single(body.Items);
    }

    [Fact]
    public async Task Empty_assignment_list_is_success_with_no_items()
    {
        var db = await Fixture.CreateDietitianAsync();
        var result = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Empty(result.Value!.Items);
    }

    [Fact]
    public async Task Invalid_client_id_is_not_found()
    {
        var db = await Fixture.CreateDietitianAsync();
        var result = await db.CreateService().GetAsync(db.DietitianId, Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Assigned_client_display_name_is_returned_and_email_is_never_exposed()
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedAssignedClientAsync("Display Name Client");

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        var detail = await db.CreateService().GetAsync(db.DietitianId, clientId, CancellationToken.None);

        Assert.Equal("Display Name Client", Assert.Single(list.Value!.Items).DisplayName);
        Assert.Equal("Display Name Client", detail.Value!.Overview.DisplayName);
        Assert.Null(GetEmailProperty(list.Value.Items[0]));
        Assert.Null(GetEmailProperty(detail.Value.Overview));
        Assert.DoesNotContain("@client.private", JsonSerializer.Serialize(list.Value));
        Assert.DoesNotContain("@client.private", JsonSerializer.Serialize(detail.Value));
    }

    [Fact]
    public async Task Unassigned_client_cannot_be_opened_for_name_or_details()
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedUnassignedClientAsync("Secret Name");

        var detail = await db.CreateService().GetAsync(db.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, detail.Outcome);

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        Assert.DoesNotContain(list.Value!.Items, item => item.ClientId == clientId);
        Assert.DoesNotContain("Secret Name", JsonSerializer.Serialize(list.Value));
    }

    [Fact]
    public async Task Other_dietitian_cannot_retrieve_assigned_client_name()
    {
        var owner = await Fixture.CreateDietitianAsync();
        var clientId = await owner.SeedAssignedClientAsync("Private Assigned Name");
        var stranger = await Fixture.CreateDietitianAsync();
        await stranger.SeedForeignAssignmentAsync(owner.DietitianId, clientId, "Private Assigned Name");

        var list = await stranger.CreateService().ListAsync(stranger.DietitianId, null, CancellationToken.None);
        Assert.Empty(list.Value!.Items);
        Assert.DoesNotContain("Private Assigned Name", JsonSerializer.Serialize(list.Value));

        var detail = await stranger.CreateService().GetAsync(stranger.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, detail.Outcome);
    }

    [Fact]
    public async Task Create_assignment_requires_booked_care_and_rejects_duplicates()
    {
        var db = await Fixture.CreateDietitianAsync();
        var withoutCare = await db.SeedUnassignedClientAsync("No Care Yet");
        var blocked = await db.CreateService().CreateAssignmentAsync(
            db.DietitianId, withoutCare, CancellationToken.None);
        // No Booked/Completed care → closed NotFound (same as missing id under users_select).
        Assert.Equal(MealPlanOutcome.NotFound, blocked.Outcome);

        var withCare = await db.SeedUnassignedClientAsync("Care Client");
        await db.SeedBookedAppointmentAsync(withCare);

        var beforeAssignable = await db.CreateService().ListAssignableAsync(
            db.DietitianId, CancellationToken.None);
        Assert.Contains(beforeAssignable.Value!.Items, item => item.ClientId == withCare);

        var created = await db.CreateService().CreateAssignmentAsync(
            db.DietitianId, withCare, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        Assert.Equal("Active", created.Value!.AssignmentStatus);
        Assert.Equal("Care Client", created.Value.DisplayName);
        Assert.Null(GetEmailProperty(created.Value));

        var duplicate = await db.CreateService().CreateAssignmentAsync(
            db.DietitianId, withCare, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, duplicate.Outcome);

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        Assert.Contains(list.Value!.Items, item => item.ClientId == withCare);

        var afterAssignable = await db.CreateService().ListAssignableAsync(
            db.DietitianId, CancellationToken.None);
        Assert.DoesNotContain(afterAssignable.Value!.Items, item => item.ClientId == withCare);
    }

    [Fact]
    public async Task Create_assignment_cannot_target_another_dietitian_or_missing_client()
    {
        var db = await Fixture.CreateDietitianAsync();
        var otherDietitian = await Fixture.CreateDietitianAsync();
        var missing = await db.CreateService().CreateAssignmentAsync(
            db.DietitianId, Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, missing.Outcome);

        // other dietitian id is Role=Dietitian, not User — no care with caller → NotFound
        await using (var context = db.CreateContext())
        {
            if (!await context.Users.AnyAsync(item => item.UserID == otherDietitian.DietitianId))
            {
                context.Users.Add(new User
                {
                    UserID = otherDietitian.DietitianId,
                    FullName = "Other Dietitian",
                    Email = $"{otherDietitian.DietitianId:N}@dietitian.test",
                    Role = "Dietitian",
                    CreatedAt = Now.UtcDateTime,
                });
                await context.SaveChangesAsync();
            }
        }

        var wrongRole = await db.CreateService().CreateAssignmentAsync(
            db.DietitianId, otherDietitian.DietitianId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, wrongRole.Outcome);
    }

    [Fact]
    public async Task Create_assignment_is_forbidden_for_other_dietitian_without_shared_care()
    {
        var owner = await Fixture.CreateDietitianAsync();
        var clientId = await owner.SeedUnassignedClientAsync("Owner Care Only");
        await owner.SeedBookedAppointmentAsync(clientId);

        var stranger = await Fixture.CreateDietitianAsync();
        var blocked = await stranger.CreateService().CreateAssignmentAsync(
            stranger.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, blocked.Outcome);

        var ownerCreated = await owner.CreateService().CreateAssignmentAsync(
            owner.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, ownerCreated.Outcome);
    }

    [Fact]
    public async Task End_assignment_removes_from_active_list_and_preserves_history()
    {
        var db = await Fixture.CreateDietitianAsync();
        var clientId = await db.SeedAssignedClientAsync(
            "Endable Client",
            withAssessment: true,
            withPlan: true,
            withAppointment: true,
            withProgress: true);

        var ended = await db.CreateService().EndAssignmentAsync(
            db.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, ended.Outcome);
        Assert.Equal("Ended", ended.Value!.AssignmentStatus);

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        Assert.Empty(list.Value!.Items);

        var detail = await db.CreateService().GetAsync(db.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, detail.Outcome);

        await using (var context = db.CreateContext())
        {
            var assignment = Assert.Single(context.ClientAssignments);
            Assert.Equal("Ended", assignment.Status);
            Assert.Equal(clientId, assignment.UserID);
            Assert.Single(context.NutritionAssessments);
            Assert.Single(context.MealPlans);
            Assert.Single(context.Appointments);
            Assert.Single(context.ProgressRecords);
            Assert.Single(context.Users.Where(item => item.UserID == clientId));
        }

        var again = await db.CreateService().EndAssignmentAsync(
            db.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, again.Outcome);
    }

    [Fact]
    public async Task End_assignment_is_forbidden_for_other_dietitian_and_non_dietitian()
    {
        var owner = await Fixture.CreateDietitianAsync();
        var clientId = await owner.SeedAssignedClientAsync("Owned For End");
        var stranger = await Fixture.CreateDietitianAsync();
        await stranger.SeedForeignAssignmentAsync(owner.DietitianId, clientId, "Owned For End");

        var cross = await stranger.CreateService().EndAssignmentAsync(
            stranger.DietitianId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, cross.Outcome);

        var regular = await Fixture.CreateCallerAsync("User");
        var forbidden = await regular.CreateService().EndAssignmentAsync(
            regular.CallerId, clientId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotDietitian, forbidden.Outcome);
    }

    [Fact]
    public async Task Assignable_list_shows_booked_clients_without_active_assignment()
    {
        var db = await Fixture.CreateDietitianAsync();
        var eligible = await db.SeedUnassignedClientAsync("Eligible Client");
        await db.SeedBookedAppointmentAsync(eligible);
        await db.SeedAssignedClientAsync("Already Active");

        var result = await db.CreateService().ListAssignableAsync(db.DietitianId, CancellationToken.None);
        var item = Assert.Single(result.Value!.Items);
        Assert.Equal(eligible, item.ClientId);
        Assert.Equal("Eligible Client", item.DisplayName);
        Assert.Null(GetEmailProperty(item));
    }

    [Fact]
    public async Task Proposed_assigned_client_public_names_script_stays_narrow()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "Scripts", "ProposedAssignedClientPublicNames.sql"));
        Assert.True(File.Exists(path), path);
        var sql = await File.ReadAllTextAsync(path);
        Assert.Contains("list_care_relationship_client_public_names", sql, StringComparison.Ordinal);
        Assert.Contains("SECURITY DEFINER", sql, StringComparison.Ordinal);
        Assert.Contains("auth.uid()", sql, StringComparison.Ordinal);
        Assert.Contains("Active", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("users.\"Email\"", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CREATE POLICY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP POLICY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER TABLE public.\"Users\"", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GRANT EXECUTE", sql, StringComparison.Ordinal);
        Assert.Contains("authenticated", sql, StringComparison.Ordinal);
    }

    private static DietitianClientController CreateAuthenticatedController(Fixture db, Guid userId)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                new Claim("sub", userId.ToString("D")),
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        return new DietitianClientController(db.CreateService(), NullLogger<DietitianClientController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) },
            },
        };
    }

    private static object? GetEmailProperty(object value) =>
        value.GetType().GetProperty("Email")?.GetValue(value)
        ?? value.GetType().GetProperty("email")?.GetValue(value);

    private sealed class Fixture : IUserDatabase, ITrustedDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");

        public Guid DietitianId { get; private set; } = Guid.NewGuid();
        public Guid CallerId => DietitianId;
        public bool IsConfigured => true;

        public static async Task<Fixture> CreateDietitianAsync()
        {
            var fixture = new Fixture();
            await using var db = fixture.CreateContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(new User
            {
                UserID = fixture.DietitianId,
                FullName = "FR061 Demo Dietitian",
                Email = $"{fixture.DietitianId:N}@dietitian.test",
                Role = "Dietitian",
                CreatedAt = Now.UtcDateTime,
            });
            db.Dietitians.Add(new Dietitian
            {
                DietitianID = fixture.DietitianId,
                VerificationStatus = "Verified",
                Specialization = "Sports Nutrition",
                OffersOnline = true,
                OffersInPerson = true,
            });
            await db.SaveChangesAsync();
            return fixture;
        }

        public static async Task<Fixture> CreateCallerAsync(string role)
        {
            var fixture = new Fixture();
            await using var db = fixture.CreateContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(new User
            {
                UserID = fixture.DietitianId,
                FullName = $"Caller {role}",
                Email = $"{fixture.DietitianId:N}@caller.test",
                Role = role,
                CreatedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
            return fixture;
        }

        public ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_name)
                .Options;
            return new ApplicationDbContext(options);
        }

        public DietitianClientManagementService CreateService() =>
            CreateService(this);

        public DietitianClientManagementService CreateService(ITrustedDatabase trusted) =>
            new(this, trusted, new FixedTimeProvider(Now));

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task<Guid> SeedAssignedClientAsync(
            string fullName,
            string status = "Active",
            string? goal = null,
            bool withAssessment = false,
            bool withPlan = false,
            bool withAppointment = false,
            bool withProgress = false,
            string? allergy = null,
            string? preference = null)
        {
            var clientId = Guid.NewGuid();
            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = clientId,
                FullName = fullName,
                Email = $"{clientId:N}@client.private",
                Role = "User",
                CreatedAt = Now.UtcDateTime,
            });
            db.UserProfiles.Add(new UserProfile
            {
                UserID = clientId,
                Goal = goal,
                ActivityLevel = "Moderate",
                HeightCm = 170m,
                WeightKg = 70m,
            });
            db.ClientAssignments.Add(new ClientAssignment
            {
                DietitianID = DietitianId,
                UserID = clientId,
                AssignedAt = Now.UtcDateTime.AddDays(-2),
                Status = status,
            });

            if (allergy is not null)
            {
                var allergenId = Guid.NewGuid();
                db.Allergens.Add(new Allergen { AllergenID = allergenId, Name = allergy });
                db.UserAllergies.Add(new UserAllergy { UserID = clientId, AllergenID = allergenId });
            }

            if (preference is not null)
            {
                var preferenceId = Guid.NewGuid();
                db.DietaryPreferences.Add(new DietaryPreference
                {
                    DietaryPreferenceID = preferenceId,
                    Name = preference,
                });
                db.UserDietaryPreferences.Add(new UserDietaryPreference
                {
                    UserID = clientId,
                    DietaryPreferenceID = preferenceId,
                });
            }

            Guid? assessmentId = null;
            if (withAssessment || withPlan)
            {
                assessmentId = Guid.NewGuid();
                db.NutritionAssessments.Add(new NutritionAssessment
                {
                    AssessmentID = assessmentId.Value,
                    UserID = clientId,
                    AssessedAt = Now.UtcDateTime.AddDays(-1),
                    EstimatedBMI = 22m,
                    EstimatedBMR = 1500m,
                    EstimatedTDEE = 2000m,
                    CalorieTarget = 1800m,
                    ProteinTargetG = 120m,
                    CarbTargetG = 180m,
                    FatTargetG = 60m,
                    WaterTargetMl = 2500,
                    NutritionalDirection = "Balanced",
                });
            }

            if (withPlan)
            {
                db.MealPlans.Add(new MealPlan
                {
                    PlanID = Guid.NewGuid(),
                    UserID = clientId,
                    AssessmentID = assessmentId!.Value,
                    StartDate = DateOnly.FromDateTime(Now.UtcDateTime.Date),
                    EndDate = DateOnly.FromDateTime(Now.UtcDateTime.Date.AddDays(6)),
                    Status = "Active",
                    AdaptationLevel = "Basic",
                });
            }

            if (withAppointment)
            {
                db.Appointments.Add(new Appointment
                {
                    AppointmentID = Guid.NewGuid(),
                    UserID = clientId,
                    DietitianID = DietitianId,
                    StartsAt = Now.UtcDateTime.AddDays(2),
                    EndsAt = Now.UtcDateTime.AddDays(2).AddHours(1),
                    Mode = "Online",
                    Status = "Booked",
                    ConsultationPriceSnapshot = 55m,
                    ConsultationCurrency = "USD",
                    RequiredDepositAmount = 27.5m,
                });
            }

            if (withProgress)
            {
                db.ProgressRecords.Add(new ProgressRecord
                {
                    ProgressID = Guid.NewGuid(),
                    UserID = clientId,
                    RecordedOn = DateOnly.FromDateTime(Now.UtcDateTime.Date),
                    WeightKg = 69.5m,
                    Notes = "Weekly check-in",
                });
            }

            await db.SaveChangesAsync();
            return clientId;
        }

        public async Task<Guid> SeedUnassignedClientAsync(string fullName)
        {
            var clientId = Guid.NewGuid();
            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = clientId,
                FullName = fullName,
                Email = $"{clientId:N}@client.private",
                Role = "User",
                CreatedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
            return clientId;
        }

        public async Task SeedForeignAssignmentAsync(Guid foreignDietitianId, Guid clientId, string fullName)
        {
            await using var db = CreateContext();
            if (!await db.Users.AnyAsync(item => item.UserID == foreignDietitianId))
            {
                db.Users.Add(new User
                {
                    UserID = foreignDietitianId,
                    FullName = "Foreign Dietitian",
                    Email = $"{foreignDietitianId:N}@dietitian.test",
                    Role = "Dietitian",
                    CreatedAt = Now.UtcDateTime,
                });
                db.Dietitians.Add(new Dietitian
                {
                    DietitianID = foreignDietitianId,
                    VerificationStatus = "Verified",
                    OffersOnline = true,
                    OffersInPerson = true,
                });
            }

            if (!await db.Users.AnyAsync(item => item.UserID == clientId))
            {
                db.Users.Add(new User
                {
                    UserID = clientId,
                    FullName = fullName,
                    Email = $"{clientId:N}@client.private",
                    Role = "User",
                    CreatedAt = Now.UtcDateTime,
                });
            }

            db.ClientAssignments.Add(new ClientAssignment
            {
                DietitianID = foreignDietitianId,
                UserID = clientId,
                AssignedAt = Now.UtcDateTime.AddDays(-1),
                Status = "Active",
            });
            await db.SaveChangesAsync();
        }

        public async Task SeedBookedAppointmentAsync(Guid clientId, string status = "Booked")
        {
            await using var db = CreateContext();
            db.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(),
                UserID = clientId,
                DietitianID = DietitianId,
                StartsAt = Now.UtcDateTime.AddDays(1),
                EndsAt = Now.UtcDateTime.AddDays(1).AddHours(1),
                Mode = "Online",
                Status = status,
                ConsultationPriceSnapshot = 40m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 20m,
            });
            await db.SaveChangesAsync();
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
