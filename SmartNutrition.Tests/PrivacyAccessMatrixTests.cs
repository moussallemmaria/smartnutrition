using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Assessments;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using SmartNutrition.Profiles;
using SmartNutrition.Progress;
using Xunit;

namespace SmartNutrition.Tests;

// NFR-005 Privacy (2026-12-24). SRS criterion: "Access-control and privacy tests shall confirm that protected
// information is available only to authorized roles." One client owns recognisable personal, medical, nutrition,
// progress and photographic data; every role then asks for it through the services the API uses.
// In-memory only: no database, no network, no AI, no permanent deletion.
public sealed class PrivacyAccessMatrixTests
{
    private const string OwnerName = "Privacy Owner";
    private const string ConditionMarker = "ConditionMarkerZQ";
    private const string AllergyMarker = "AllergyMarkerZQ";
    private const string NutritionMarker = "NutritionMarkerZQ";
    private const string ProgressMarker = "ProgressMarkerZQ";
    private const string BodyMarker = "BodySummaryMarkerZQ";
    private const string EmailMarker = "owner.marker@privacy.test";
    private const string BirthMarker = "1987-03-14";
    private const string SignedPrefix = "https://signed.example/";

    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    private static readonly string[] Roles =
        [DomainRules.Roles.User, DomainRules.Roles.Dietitian, DomainRules.Roles.ClinicAdmin, DomainRules.Roles.Admin];

    // ---- 1. The owner and the assigned dietitian: what each may see ----------------------------------------

    [Fact]
    public async Task The_owner_reads_their_own_personal_medical_and_photographic_data()
    {
        var world = await World.CreateAsync();

        var profile = await world.Profiles().GetAsync(world.OwnerId, CancellationToken.None);
        Assert.Equal(ProfileOutcome.Success, profile.Outcome);
        var profileJson = JsonSerializer.Serialize(profile.Value);
        foreach (var marker in new[] { EmailMarker, BirthMarker, ConditionMarker })
        {
            Assert.Contains(marker, profileJson, StringComparison.Ordinal);
        }

        var photos = await world.ProgressPhotos().ListAsync(world.OwnerId, "jwt", CancellationToken.None);
        Assert.Equal(ProgressPhotoOutcome.Success, photos.Outcome);
        Assert.StartsWith(SignedPrefix, Assert.Single(photos.Value!.Photos).Url, StringComparison.Ordinal);

        var body = await world.BodyAssessments().GetAsync(world.OwnerId, "jwt", world.BodyAssessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, body.Outcome);
        Assert.Contains(BodyMarker, JsonSerializer.Serialize(body.Value), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_assigned_dietitian_sees_care_data_but_no_email_birth_date_condition_or_photo()
    {
        var world = await World.CreateAsync();
        var dietitian = await world.AddDietitianAsync("Verified", assignment: "Active");

        var detail = await world.Clients().GetAsync(dietitian, world.OwnerId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, detail.Outcome);
        var json = JsonSerializer.Serialize(detail.Value);
        foreach (var shown in new[] { OwnerName, AllergyMarker, NutritionMarker, ProgressMarker })
        {
            Assert.Contains(shown, json, StringComparison.Ordinal);
        }

        foreach (var hidden in new[] { EmailMarker, BirthMarker, ConditionMarker, BodyMarker, SignedPrefix, world.ProgressPhotoPath, world.BodyPhotoPath })
        {
            Assert.DoesNotContain(hidden, json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- 2. Everyone else is refused ------------------------------------------------------------------------

    [Theory]
    [InlineData("Verified", null, MealPlanOutcome.NotFound)]                 // never assigned
    [InlineData("Verified", "Ended", MealPlanOutcome.NotFound)]              // care relationship over
    [InlineData("Pending", "Active", MealPlanOutcome.DietitianNotVerified)]  // assigned but not verified
    [InlineData("Rejected", "Active", MealPlanOutcome.DietitianNotVerified)]
    public async Task A_dietitian_without_active_verified_care_gets_nothing(
        string verification, string? assignment, MealPlanOutcome expected)
    {
        var world = await World.CreateAsync();
        var dietitian = await world.AddDietitianAsync(verification, assignment);

        var detail = await world.Clients().GetAsync(dietitian, world.OwnerId, CancellationToken.None);
        Assert.Equal(expected, detail.Outcome);
        Assert.Null(detail.Value);

        var list = await world.Clients().ListAsync(dietitian, null, CancellationToken.None);
        AssertNoOwnerData(world, list.Value);
    }

    [Fact]
    public async Task Ending_the_assignment_removes_the_dietitians_access_at_once()
    {
        var world = await World.CreateAsync();
        var dietitian = await world.AddDietitianAsync("Verified", assignment: "Active");
        var clients = world.Clients();
        Assert.Equal(MealPlanOutcome.Success, (await clients.GetAsync(dietitian, world.OwnerId, CancellationToken.None)).Outcome);

        Assert.Equal(MealPlanOutcome.Success, (await clients.EndAssignmentAsync(dietitian, world.OwnerId, CancellationToken.None)).Outcome);

        var after = await clients.GetAsync(dietitian, world.OwnerId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, after.Outcome);
        Assert.Null(after.Value);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    [InlineData(DomainRules.Roles.Admin)]
    public async Task Only_dietitians_reach_client_records(string role)
    {
        var world = await World.CreateAsync();
        var caller = await world.AddUserAsync(role);

        var detail = await world.Clients().GetAsync(caller, world.OwnerId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotDietitian, detail.Outcome);
        Assert.Null(detail.Value);
        Assert.Null((await world.Clients().ListAsync(caller, null, CancellationToken.None)).Value);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    [InlineData(DomainRules.Roles.Admin)]
    public async Task No_other_account_reads_the_owners_profile_or_photos(string role)
    {
        Assert.Contains(role, Roles);
        var world = await World.CreateAsync();
        // The strongest case for a dietitian: verified and actively assigned to the owner.
        var caller = role == DomainRules.Roles.Dietitian
            ? await world.AddDietitianAsync("Verified", assignment: "Active")
            : await world.AddUserAsync(role);

        var profile = await world.Profiles().GetAsync(caller, CancellationToken.None);
        Assert.NotEqual(ProfileOutcome.Success, profile.Outcome);
        Assert.Null(profile.Value);

        var progress = await world.ProgressPhotos().ListAsync(caller, "jwt", CancellationToken.None);
        AssertNoOwnerData(world, progress.Value);
        if (role != DomainRules.Roles.User)
        {
            Assert.Equal(ProgressPhotoOutcome.UnsupportedRole, progress.Outcome);
        }

        var delete = await world.ProgressPhotos().DeleteAsync(caller, "jwt", world.ProgressPhotoId, CancellationToken.None);
        Assert.NotEqual(ProgressPhotoOutcome.Success, delete.Outcome);

        var body = await world.BodyAssessments().GetAsync(caller, "jwt", world.BodyAssessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, body.Outcome);
        Assert.Null(body.Value);
        Assert.NotEqual(BodyAssessmentOutcome.Success,
            (await world.BodyAssessments().GetLatestAsync(caller, "jwt", CancellationToken.None)).Outcome);

        Assert.Equal(0, world.Storage.Calls); // no link was signed and no object was touched for the caller
        await using var db = world.Context();
        Assert.Equal(2, await db.MediaFiles.CountAsync(file => file.UserID == world.OwnerId));
    }

    // ---- 3. The API surface -----------------------------------------------------------------------------------

    /// <summary>
    /// Every action that accepts another person's id. All others act on the token subject only, so a caller has no
    /// way to name somebody else's record. A new entry needs a privacy review.
    /// </summary>
    private static readonly string[] ActionsNamingAnotherPerson =
    [
        "AdminAccountStatusController.Reactivate",
        "AdminAccountStatusController.Suspend",
        // FR-083: platform administrators only, never on their own account, every change audited
        // (AdminSubscriptionViewTests, SubscriptionOperationsTests.Non_admin_grant_is_refused_...).
        "AdminSubscriptionController.Cancel",
        "AdminSubscriptionController.Grant",
        "AdminSubscriptionController.View",
        "DietitianClientController.CreateAssignment",
        "DietitianClientController.EndAssignment",
        "DietitianClientController.Get",
    ];

    [Fact]
    public void Only_reviewed_endpoints_accept_another_persons_id()
    {
        string[] names = ["userId", "clientId", "clientUserId", "ownerId", "patientId", "accountId"];
        bool IsPerson(string? name) => names.Contains(name, StringComparer.OrdinalIgnoreCase);

        var found = Controllers()
            .SelectMany(controller => Actions(controller).Select(action => (controller, action)))
            .Where(item => item.action.GetParameters().Any(parameter =>
                IsPerson(parameter.Name)
                || (IsApplicationType(parameter.ParameterType)
                    && parameter.ParameterType.GetProperties().Any(property => IsPerson(property.Name)))))
            .Select(item => $"{item.controller.Name}.{item.action.Name}")
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(ActionsNamingAnotherPerson, found);
    }

    [Theory]
    [InlineData(typeof(DietitianClientController))]
    [InlineData(typeof(DietitianAppointmentsController))]
    [InlineData(typeof(ClinicAppointmentsController))]
    [InlineData(typeof(ClinicManagementController))]
    [InlineData(typeof(ClinicStatisticsController))]
    [InlineData(typeof(ClinicDietitiansController))]
    public void Professional_responses_have_no_field_for_contact_medical_or_photo_data(Type controller)
    {
        string[] forbidden =
            ["email", "phone", "birth", "medical", "condition", "photo", "storagepath", "signedurl", "bodyassessment", "providerreference", "budget"];

        var roots = Actions(controller)
            .SelectMany(action => action.GetCustomAttributes<ProducesResponseTypeAttribute>())
            .Where(attribute => attribute.StatusCode is >= 200 and < 300 && attribute.Type != typeof(void))
            .Select(attribute => attribute.Type)
            .ToHashSet();
        Assert.NotEmpty(roots);

        var fields = Fields(roots).ToArray();
        Assert.NotEmpty(fields);
        var leaks = fields
            .Where(field => forbidden.Any(word => field.Split('.')[1].Contains(word, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        Assert.True(leaks.Length == 0, "Fields to review: " + string.Join(", ", leaks));
    }

    // ---- 4. The user's control over deletion --------------------------------------------------------------------

    [Fact]
    public async Task Requesting_and_cancelling_account_deletion_is_the_users_choice_and_removes_nothing()
    {
        var world = await World.CreateAsync();
        var service = new DeletionService(world, new Clock());
        var before = await world.CountOwnerRowsAsync();

        var requested = await service.RequestAsync(world.OwnerId, CancellationToken.None);
        Assert.Equal(DeletionOutcome.Success, requested.Outcome);
        Assert.Equal(before, await world.CountOwnerRowsAsync());

        // Another account can neither see nor cancel the request.
        var stranger = await world.AddUserAsync(DomainRules.Roles.User);
        Assert.Null((await service.GetActiveAsync(stranger, CancellationToken.None)).Value);
        Assert.Equal(DeletionOutcome.NotCancellable, (await service.CancelAsync(stranger, CancellationToken.None)).Outcome);
        Assert.NotNull((await service.GetActiveAsync(world.OwnerId, CancellationToken.None)).Value);

        Assert.Equal(DeletionOutcome.Success, (await service.CancelAsync(world.OwnerId, CancellationToken.None)).Outcome);
        Assert.Equal(before, await world.CountOwnerRowsAsync());
    }

    [Fact]
    public async Task The_owner_can_delete_their_own_progress_photo()
    {
        var world = await World.CreateAsync();

        var deleted = await world.ProgressPhotos().DeleteAsync(world.OwnerId, "jwt", world.ProgressPhotoId, CancellationToken.None);

        Assert.Equal(ProgressPhotoOutcome.Success, deleted.Outcome);
        Assert.Equal([world.ProgressPhotoPath], world.Storage.Deleted);
        Assert.Empty((await world.ProgressPhotos().ListAsync(world.OwnerId, "jwt", CancellationToken.None)).Value!.Photos);
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Fr060Isolated.example.json")]
    [InlineData("appsettings.DeletionIsolated.example.json")]
    public void Permanent_deletion_stays_disabled_in_committed_settings(string file)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AdminAuditServiceTests.RepoRoot(), file), optional: false)
            .Build();
        Assert.False(configuration.GetValue<bool>($"{DeletionProcessingOptions.SectionName}:PermanentProcessingEnabled"));
        Assert.False(new DeletionProcessingOptions().PermanentProcessingEnabled);
    }

    // The policy change for the isolated project: text checks only, no SQL is run.
    [Theory]
    [InlineData("ProposedNfr005PrivacyPolicies.sql", "VerifyNfr005PrivacyPoliciesIsolated.sql", "RollbackNfr005PrivacyPolicies.sql")]
    [InlineData("ProposedNfr005ProfileNameOnly.sql", "VerifyNfr005ProfileNameOnlyIsolated.sql", "RollbackNfr005ProfileNameOnly.sql")]
    public void Proposed_policy_change_is_the_one_the_rollback_only_check_exercises(string proposedFile, string verifyFile, string rollbackFile)
    {
        static string Read(string name) =>
            File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", name)).ReplaceLineEndings("\n");
        static string Change(string sql) => sql[sql.IndexOf("-- BEGIN PROPOSED CHANGE", StringComparison.Ordinal)..sql.IndexOf("-- END PROPOSED CHANGE", StringComparison.Ordinal)];

        var proposed = Read(proposedFile);
        var verify = Read(verifyFile);
        Assert.Equal(Change(proposed), Change(verify));
        Assert.DoesNotContain("is_admin", Change(proposed), StringComparison.Ordinal);
        Assert.DoesNotContain("is_assigned_dietitian", Change(proposed), StringComparison.Ordinal);

        Assert.DoesNotMatch(@"(?m)^\s*COMMIT\s*;", verify);
        Assert.EndsWith("ROLLBACK;", verify.TrimEnd(), StringComparison.Ordinal);
        foreach (var sql in new[] { proposed, verify, Read(rollbackFile) })
        {
            Assert.Contains("Isolated project only", sql, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"(?im)^\s*(DELETE|TRUNCATE|DROP TABLE|UPDATE)\b", sql);
        }
    }

    // Running the base script again must not bring back the wider access.
    [Fact]
    public void Base_script_keeps_photos_and_profiles_owner_only_and_administrators_out_of_health_rows()
    {
        var sql = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", "ProposedSupabaseAuthRlsAndStorage.sql"))
            .ReplaceLineEndings("\n");
        string Policy(string name)
        {
            var start = sql.IndexOf("CREATE POLICY " + name + " ", StringComparison.Ordinal);
            Assert.True(start >= 0, name);
            return sql[start..sql.IndexOf(';', start)];
        }

        Assert.DoesNotContain("CREATE POLICY media_dietitian_read ", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE POLICY user_profiles_dietitian_read ", sql, StringComparison.Ordinal);
        foreach (var name in new[] { "nutrition_photos_select", "media_own", "body_assessments_own", "medical_conditions_own", "user_profiles_own", "users_select" })
        {
            Assert.Contains("auth.uid()", Policy(name), StringComparison.Ordinal);
            Assert.DoesNotContain("is_admin", Policy(name), StringComparison.Ordinal);
            Assert.DoesNotContain("is_assigned_dietitian", Policy(name), StringComparison.Ordinal);
        }

        // Kept on purpose: needed for care.
        Assert.Contains("is_assigned_dietitian", Policy("medical_conditions_dietitian_read"), StringComparison.Ordinal);
        Assert.Contains("is_assigned_dietitian", Policy("body_assessments_dietitian_read"), StringComparison.Ordinal);
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    private static void AssertNoOwnerData(World world, object? value)
    {
        var json = JsonSerializer.Serialize(value);
        foreach (var marker in new[]
                 {
                     world.OwnerId.ToString(), OwnerName, EmailMarker, BirthMarker, ConditionMarker, AllergyMarker,
                     NutritionMarker, ProgressMarker, BodyMarker, SignedPrefix,
                 })
        {
            Assert.DoesNotContain(marker, json, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static IEnumerable<Type> Controllers() =>
        typeof(HomeController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract && type.IsPublic);

    private static IEnumerable<MethodInfo> Actions(Type controller) =>
        controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName && method.GetCustomAttribute<NonActionAttribute>() is null);

    private static bool IsApplicationType(Type type) =>
        type.Namespace?.StartsWith("SmartNutrition", StringComparison.Ordinal) == true && !type.IsEnum;

    private static IEnumerable<string> Fields(IEnumerable<Type> roots)
    {
        var seen = new HashSet<Type>();
        var queue = new Queue<Type>(roots);
        while (queue.TryDequeue(out var type))
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            foreach (var argument in type.IsArray ? [type.GetElementType()!] : type.GetGenericArguments())
            {
                queue.Enqueue(argument);
            }

            if (!IsApplicationType(type) || !seen.Add(type))
            {
                continue;
            }

            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                queue.Enqueue(property.PropertyType);
                yield return $"{type.Name}.{property.Name}";
            }
        }
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingStorage : IBodyPhotoStorage
    {
        public int Calls { get; private set; }
        public List<string> Deleted { get; } = [];

        public Task<BodyPhotoStorageResult> UploadAsync(Guid userId, string accessToken, string safeFileName, string contentType, Stream content, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No upload is expected.");

        public Task<BodyPhotoStorageResult> DeleteAsync(Guid userId, string accessToken, string storagePath, CancellationToken cancellationToken)
        {
            Calls++;
            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            Deleted.Add(storagePath);
            return Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, storagePath));
        }

        public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(Guid userId, string accessToken, string storagePath, int expiresInSeconds, CancellationToken cancellationToken)
        {
            Calls++;
            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            return Task.FromResult(new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Success, SignedPrefix + "photo", Now.AddSeconds(expiresInSeconds)));
        }
    }

    private sealed class World : IUserDatabase, ITrustedDatabase
    {
        private readonly string _name = "nfr005-" + Guid.NewGuid().ToString("N");

        public Guid OwnerId { get; } = Guid.NewGuid();
        public Guid BodyAssessmentId { get; } = Guid.NewGuid();
        public Guid ProgressPhotoId { get; } = Guid.NewGuid();
        public string ProgressPhotoPath => $"{OwnerId:D}/progress-marker.jpg";
        public string BodyPhotoPath => $"{OwnerId:D}/body-marker.jpg";
        public RecordingStorage Storage { get; } = new();
        public bool IsConfigured => true;

        public DietitianClientManagementService Clients() => new(this, this, new Clock());
        public ProfileService Profiles() => new(this, new Clock());
        public ProgressPhotoService ProgressPhotos() => new(this, Storage, new Clock());
        public BodyAssessmentService BodyAssessments() =>
            new(this, Storage, new SimulatedBodyAssessmentAiProvider(), new Clock(), NullLogger<BodyAssessmentService>.Instance);

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            var at = Now.UtcDateTime;
            var allergen = Guid.NewGuid();
            await using var db = world.Context();
            db.Users.Add(new User { UserID = world.OwnerId, FullName = OwnerName, Email = EmailMarker, Role = DomainRules.Roles.User, CreatedAt = at });
            db.UserProfiles.Add(new UserProfile
            {
                UserID = world.OwnerId, DateOfBirth = DateOnly.Parse(BirthMarker), Gender = "Female", HeightCm = 165m, WeightKg = 62m,
                Goal = "MaintainWeight", ActivityLevel = "Moderate",
            });
            db.MedicalConditions.Add(new MedicalCondition { ConditionID = Guid.NewGuid(), UserID = world.OwnerId, ConditionName = ConditionMarker, RecordedAt = at });
            db.Allergens.Add(new Allergen { AllergenID = allergen, Name = AllergyMarker });
            db.UserAllergies.Add(new UserAllergy { UserID = world.OwnerId, AllergenID = allergen });
            db.NutritionAssessments.Add(new NutritionAssessment
            {
                AssessmentID = Guid.NewGuid(), UserID = world.OwnerId, AssessedAt = at, CalorieTarget = 1800m, ProteinTargetG = 110m,
                CarbTargetG = 180m, FatTargetG = 60m, WaterTargetMl = 2200, NutritionalDirection = NutritionMarker,
            });
            db.ProgressRecords.Add(new ProgressRecord
            {
                ProgressID = Guid.NewGuid(), UserID = world.OwnerId, RecordedOn = DateOnly.FromDateTime(at), WeightKg = 62m, Notes = ProgressMarker,
            });
            db.BodyAssessments.Add(new BodyAssessment { BodyAssessmentID = world.BodyAssessmentId, UserID = world.OwnerId, CreatedAt = at, EstimateSummary = BodyMarker });
            db.MediaFiles.Add(new MediaFile { MediaID = world.ProgressPhotoId, UserID = world.OwnerId, MediaType = "ProgressPhoto", StoragePath = world.ProgressPhotoPath, CreatedAt = at });
            db.MediaFiles.Add(new MediaFile
            {
                MediaID = Guid.NewGuid(), UserID = world.OwnerId, BodyAssessmentID = world.BodyAssessmentId, MediaType = "BodyPhoto", BodyView = "Front",
                StoragePath = world.BodyPhotoPath, CreatedAt = at,
            });
            await db.SaveChangesAsync();
            return world;
        }

        public async Task<Guid> AddUserAsync(string role)
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = id, FullName = "Caller", Email = $"{id:N}@caller.test", Role = role, CreatedAt = Now.UtcDateTime });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<Guid> AddDietitianAsync(string verification, string? assignment)
        {
            var id = await AddUserAsync(DomainRules.Roles.Dietitian);
            await using var db = Context();
            db.Dietitians.Add(new Dietitian { DietitianID = id, VerificationStatus = verification, OffersOnline = true });
            if (assignment is not null)
            {
                db.ClientAssignments.Add(new ClientAssignment { DietitianID = id, UserID = OwnerId, AssignedAt = Now.UtcDateTime, Status = assignment });
            }

            await db.SaveChangesAsync();
            return id;
        }

        public async Task<int> CountOwnerRowsAsync()
        {
            await using var db = Context();
            return await db.Users.CountAsync(row => row.UserID == OwnerId)
                + await db.UserProfiles.CountAsync(row => row.UserID == OwnerId)
                + await db.MedicalConditions.CountAsync(row => row.UserID == OwnerId)
                + await db.UserAllergies.CountAsync(row => row.UserID == OwnerId)
                + await db.NutritionAssessments.CountAsync(row => row.UserID == OwnerId)
                + await db.ProgressRecords.CountAsync(row => row.UserID == OwnerId)
                + await db.BodyAssessments.CountAsync(row => row.UserID == OwnerId)
                + await db.MediaFiles.CountAsync(row => row.UserID == OwnerId);
        }
    }
}
