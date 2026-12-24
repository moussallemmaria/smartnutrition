using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-076 Independent Dietitian Accounts: applications, admin review, own profile and the Verified gate.</summary>
public sealed class DietitianApplicationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
    private const string ApplicantEmail = "applicant@fr076.test";

    // ------------------------------------------------------------------ submission

    [Fact]
    public async Task Submit_StoresPendingApplication_WithTokenEmail_AndGrantsNothing()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();

        var result = await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(DietitianApplicationService.AccountApplication, result.Value!.AccountState);
        Assert.False(result.Value.CanApply);
        Assert.Equal("Pending", result.Value.Application!.Status);
        Assert.Equal(ApplicantEmail, result.Value.Application.Email);
        Assert.Equal(["English", "Arabic"], result.Value.Application.Languages);
        await using var db = w.Context();
        Assert.False(await db.Users.AnyAsync(u => u.UserID == applicant));
        Assert.False(await db.Dietitians.AnyAsync(d => d.DietitianID == applicant));
    }

    [Theory]
    [InlineData("fullName", "A", "Clinical nutrition", "English", true, false, null)]
    [InlineData("specialization", "Dana Haddad", "x", "English", true, false, null)]
    [InlineData("languages", "Dana Haddad", "Clinical nutrition", "", true, false, null)]
    [InlineData("languages", "Dana Haddad", "Clinical nutrition", "Eng1ish", true, false, null)]
    [InlineData("modes", "Dana Haddad", "Clinical nutrition", "English", false, false, null)]
    [InlineData("professionalDescription", "Dana Haddad", "Clinical nutrition", "English", true, false, "tab\there")]
    public async Task Submit_RejectsInvalidDetails(
        string field, string name, string specialization, string language, bool online, bool inPerson, string? description)
    {
        var w = await World.CreateAsync();
        var request = new SubmitDietitianApplicationRequest
        {
            FullName = name,
            Specialization = specialization,
            Languages = language.Length == 0 ? [] : [language],
            OffersOnline = online,
            OffersInPerson = inPerson,
            ProfessionalDescription = description,
        };

        var result = await w.Applications().SubmitAsync(Guid.NewGuid(), ApplicantEmail, request, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(field));
        await using var db = w.Context();
        Assert.Equal(0, await db.DietitianApplications.CountAsync());
    }

    [Fact]
    public async Task Submit_RejectsTooManyLanguages_LongDescription_AndMissingEmail()
    {
        var w = await World.CreateAsync();
        var request = new SubmitDietitianApplicationRequest
        {
            FullName = "Dana Haddad",
            Specialization = "Clinical nutrition",
            Languages = Enumerable.Range(0, 11).Select(i => "Lang" + new string((char)('a' + i), 2)).ToList(),
            OffersOnline = true,
            ProfessionalDescription = new string('x', 1001),
        };

        var result = await w.Applications().SubmitAsync(Guid.NewGuid(), null, request, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey("languages"));
        Assert.True(result.Errors.ContainsKey("professionalDescription"));
        Assert.True(result.Errors.ContainsKey("email"));
    }

    [Fact]
    public void Submit_NormalizesAndDeduplicatesLanguages()
    {
        var languages = DietitianApplicationService.NormalizeLanguages(
            ["  English ", "english", "French  Creole", "", "O'odham", "Haitian-Creole"], out var error);

        Assert.Null(error);
        Assert.Equal(["English", "French Creole", "O'odham", "Haitian-Creole"], languages);
    }

    [Theory]
    [InlineData("Regular")]
    [InlineData("User")]
    [InlineData("Dietitian")]
    [InlineData("ClinicAdmin")]
    [InlineData("Admin")]
    public async Task Submit_RefusesExistingAccounts_OfAnyRole(string role)
    {
        var w = await World.CreateAsync();
        var existing = await w.AddUserAsync(role == "Regular" ? DomainRules.Roles.User : role);

        var result = await w.Applications().SubmitAsync(existing, ApplicantEmail, Valid(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(DietitianApplicationService.Messages.ExistingAccount, result.Message);
        await using var db = w.Context();
        Assert.Equal(0, await db.DietitianApplications.CountAsync());
    }

    [Fact]
    public async Task Submit_RefusesEmailAlreadyUsedByAnotherAccount()
    {
        var w = await World.CreateAsync();
        await w.AddUserAsync(DomainRules.Roles.User, email: "APPLICANT@fr076.test");

        var result = await w.Applications().SubmitAsync(Guid.NewGuid(), ApplicantEmail, Valid(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
    }

    [Fact]
    public async Task Submit_RefusesSecondPendingApplication()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();
        await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);

        var second = await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, second.Outcome);
        Assert.Equal(DietitianApplicationService.Messages.AlreadyPending, second.Message);
        await using var db = w.Context();
        Assert.Equal(1, await db.DietitianApplications.CountAsync());
    }

    [Fact]
    public async Task Status_ReportsNone_Regular_AndDietitian()
    {
        var w = await World.CreateAsync();
        var regular = await w.AddUserAsync(DomainRules.Roles.User);

        var none = await w.Applications().GetOwnStatusAsync(Guid.NewGuid(), CancellationToken.None);
        var reg = await w.Applications().GetOwnStatusAsync(regular, CancellationToken.None);

        Assert.Equal(DietitianApplicationService.AccountNone, none.Value!.AccountState);
        Assert.True(none.Value.CanApply);
        Assert.Null(none.Value.Application);
        Assert.Equal(DietitianApplicationService.AccountRegular, reg.Value!.AccountState);
        Assert.False(reg.Value.CanApply);
    }

    [Fact]
    public async Task Status_NeverReturnsAnotherApplicantsApplication()
    {
        var w = await World.CreateAsync();
        await w.Applications().SubmitAsync(Guid.NewGuid(), "other@fr076.test", Valid(), CancellationToken.None);

        var mine = await w.Applications().GetOwnStatusAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Null(mine.Value!.Application);
        Assert.Equal(DietitianApplicationService.AccountNone, mine.Value.AccountState);
    }

    // ------------------------------------------------------------------ admin review

    [Theory]
    [InlineData("User")]
    [InlineData("Dietitian")]
    [InlineData("ClinicAdmin")]
    public async Task AdminActions_RefuseEveryOtherRole(string role)
    {
        var w = await World.CreateAsync();
        var caller = await w.AddUserAsync(role);
        var applicationId = await w.SubmitAsync();

        var list = await w.Applications().ListAsync(caller, null, CancellationToken.None);
        var approve = await w.Applications().ApproveAsync(caller, applicationId, CancellationToken.None);
        var reject = await w.Applications().RejectAsync(caller, applicationId, new() { Reason = "Not eligible" }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, list.Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, approve.Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, reject.Outcome);
        await using var db = w.Context();
        Assert.Equal("Pending", (await db.DietitianApplications.SingleAsync()).Status);
        Assert.Equal(0, await db.Dietitians.CountAsync());
    }

    [Fact]
    public async Task AdminActions_RefuseCallerWithoutAccount()
    {
        var w = await World.CreateAsync();
        var applicationId = await w.SubmitAsync();

        var approve = await w.Applications().ApproveAsync(Guid.NewGuid(), applicationId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, approve.Outcome);
    }

    [Fact]
    public async Task List_ShowsPendingFirst_FiltersByStatus_AndCounts()
    {
        var w = await World.CreateAsync();
        var first = await w.SubmitAsync();
        await w.SubmitAsync();
        await w.Applications().RejectAsync(w.AdminId, first, new() { Reason = "Missing license" }, CancellationToken.None);

        var all = await w.Applications().ListAsync(w.AdminId, null, CancellationToken.None);
        var rejected = await w.Applications().ListAsync(w.AdminId, "rejected", CancellationToken.None);
        var invalid = await w.Applications().ListAsync(w.AdminId, "Deleted", CancellationToken.None);

        Assert.Equal(1, all.Value!.PendingCount);
        Assert.Equal(["Pending", "Rejected"], all.Value.Applications.Select(a => a.Status));
        Assert.Single(rejected.Value!.Applications);
        Assert.Equal("Platform Admin", rejected.Value.Applications[0].ReviewedByName);
        Assert.Equal(ClinicManagementOutcome.Invalid, invalid.Outcome);
    }

    [Fact]
    public async Task Approve_CreatesVerifiedIndependentDietitian_AndRecordsDecision()
    {
        var w = await World.CreateAsync();
        var applicationId = await w.SubmitAsync();

        var result = await w.Applications().ApproveAsync(w.AdminId, applicationId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal("Approved", result.Value!.Status);
        Assert.Equal("Platform Admin", result.Value.ReviewedByName);
        Assert.NotNull(result.Value.ReviewedAt);
        await using var db = w.Context();
        var application = await db.DietitianApplications.SingleAsync();
        var user = await db.Users.SingleAsync(u => u.UserID == application.ApplicantUserID);
        var dietitian = await db.Dietitians.SingleAsync(d => d.DietitianID == application.ApplicantUserID);
        Assert.Equal(DomainRules.Roles.Dietitian, user.Role);
        Assert.Equal("Dana Haddad", user.FullName);
        Assert.Equal(application.Email, user.Email);
        Assert.Equal("Verified", dietitian.VerificationStatus);
        Assert.Null(dietitian.ClinicID);
        Assert.Equal("Clinical nutrition", dietitian.Specialization);
        Assert.True(dietitian.OffersOnline);
        Assert.False(dietitian.OffersInPerson);
        Assert.Null(dietitian.ConsultationPrice);
        Assert.Equal(["Arabic", "English"],
            (await db.DietitianLanguages.Where(l => l.DietitianID == user.UserID).Select(l => l.LanguageName).ToListAsync()).Order());
        Assert.Equal(w.AdminId, application.ReviewedByUserID);
        Assert.Null(application.RejectionReason);
    }

    [Fact]
    public async Task Decisions_AreFinal_NoDuplicateApprovalOrLaterRejection()
    {
        var w = await World.CreateAsync();
        var applicationId = await w.SubmitAsync();
        await w.Applications().ApproveAsync(w.AdminId, applicationId, CancellationToken.None);

        var again = await w.Applications().ApproveAsync(w.AdminId, applicationId, CancellationToken.None);
        var reject = await w.Applications().RejectAsync(w.AdminId, applicationId, new() { Reason = "Changed mind" }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, again.Outcome);
        Assert.Equal(DietitianApplicationService.Messages.AlreadyReviewedApproved, again.Message);
        Assert.Equal(ClinicManagementOutcome.Conflict, reject.Outcome);
        await using var db = w.Context();
        Assert.Equal(1, await db.Dietitians.CountAsync());
        Assert.Equal("Approved", (await db.DietitianApplications.SingleAsync()).Status);
    }

    [Fact]
    public async Task Approve_RefusedWhenApplicantAlreadyHasAnAccount()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();
        await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);
        await w.AddUserAsync(DomainRules.Roles.User, id: applicant, email: "late@fr076.test");
        await using (var db0 = w.Context())
        {
            Assert.Equal(1, await db0.DietitianApplications.CountAsync());
        }

        var result = await w.Applications().ApproveAsync(w.AdminId, await w.ApplicationIdAsync(applicant), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        await using var db = w.Context();
        Assert.Equal(DomainRules.Roles.User, (await db.Users.SingleAsync(u => u.UserID == applicant)).Role);
        Assert.Equal("Pending", (await db.DietitianApplications.SingleAsync()).Status);
    }

    [Fact]
    public async Task Approve_UnknownApplication_IsNotFound()
    {
        var w = await World.CreateAsync();

        var result = await w.Applications().ApproveAsync(w.AdminId, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.NotFound, result.Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("no")]
    [InlineData("bad\u0001reason")]
    public async Task Reject_RequiresAValidReason(string? reason)
    {
        var w = await World.CreateAsync();
        var applicationId = await w.SubmitAsync();

        var result = await w.Applications().RejectAsync(w.AdminId, applicationId, new() { Reason = reason }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey("reason"));
        await using var db = w.Context();
        Assert.Equal("Pending", (await db.DietitianApplications.SingleAsync()).Status);
    }

    [Fact]
    public async Task Reject_GrantsNothing_KeepsHistory_AndAllowsANewApplication()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();
        await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);
        var applicationId = await w.ApplicationIdAsync(applicant);

        var rejected = await w.Applications().RejectAsync(w.AdminId, applicationId, new() { Reason = "  License not verifiable  " }, CancellationToken.None);
        var status = await w.Applications().GetOwnStatusAsync(applicant, CancellationToken.None);
        var again = await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);

        Assert.Equal("Rejected", rejected.Value!.Status);
        Assert.Equal("License not verifiable", rejected.Value.RejectionReason);
        Assert.Equal("Rejected", status.Value!.Application!.Status);
        Assert.Equal("License not verifiable", status.Value.Application.RejectionReason);
        Assert.True(status.Value.CanApply);
        Assert.Equal(ClinicManagementOutcome.Ok, again.Outcome);
        await using var db = w.Context();
        Assert.False(await db.Users.AnyAsync(u => u.UserID == applicant));
        Assert.Equal(["Pending", "Rejected"],
            (await db.DietitianApplications.Where(a => a.ApplicantUserID == applicant).Select(a => a.Status).ToListAsync()).Order());
    }

    [Fact]
    public async Task ApprovedApplicant_CannotApplyAgain_AndShowsAsDietitianAccount()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();
        await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);
        await w.Applications().ApproveAsync(w.AdminId, await w.ApplicationIdAsync(applicant), CancellationToken.None);

        var status = await w.Applications().GetOwnStatusAsync(applicant, CancellationToken.None);
        var again = await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);

        Assert.Equal(DietitianApplicationService.AccountDietitian, status.Value!.AccountState);
        Assert.False(status.Value.CanApply);
        Assert.Equal(ClinicManagementOutcome.Conflict, again.Outcome);
    }

    [Theory]
    [InlineData("dietitian_application_requires_system_administrator")]
    [InlineData("UX_DietitianApplications_OnePendingPerApplicant")]
    public void DatabaseRefusal_RecognizesTriggerAndIndexCodes(string code)
    {
        var exception = new DbUpdateException("save failed", new InvalidOperationException("P0001: " + code));

        Assert.Equal(code, DietitianApplicationService.DatabaseRefusal(exception));
        Assert.Null(DietitianApplicationService.DatabaseRefusal(new InvalidOperationException("other")));
    }

    // ------------------------------------------------------------------ own profile

    [Fact]
    public async Task Profile_ShowsIndependentDietitian()
    {
        var w = await World.CreateAsync();
        var id = await w.AddDietitianAsync("Verified", clinicId: null);

        var result = await w.Profiles().GetAsync(id, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal("Independent", result.Value!.Affiliation);
        Assert.Equal("Independent dietitian", result.Value.AffiliationLabel);
        Assert.Null(result.Value.ClinicName);
        Assert.Equal("Verified", result.Value.VerificationStatus);
        Assert.True(result.Value.CanEdit);
    }

    [Fact]
    public async Task Profile_ShowsClinicMembership()
    {
        var w = await World.CreateAsync();
        var clinic = await w.AddClinicAsync("Cedar Clinic");
        var id = await w.AddDietitianAsync("Verified", clinic);

        var result = await w.Profiles().GetAsync(id, CancellationToken.None);

        Assert.Equal("ClinicMember", result.Value!.Affiliation);
        Assert.Equal("Member of Cedar Clinic", result.Value.AffiliationLabel);
        Assert.Equal("Cedar Clinic", result.Value.ClinicName);
    }

    [Theory]
    [InlineData("User")]
    [InlineData("ClinicAdmin")]
    [InlineData("Admin")]
    public async Task Profile_RefusesOtherRoles(string role)
    {
        var w = await World.CreateAsync();
        var caller = await w.AddUserAsync(role);

        var get = await w.Profiles().GetAsync(caller, CancellationToken.None);
        var put = await w.Profiles().UpdateAsync(caller, ValidUpdate(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, get.Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, put.Outcome);
    }

    [Fact]
    public async Task Profile_RefusesApplicantWithoutAccount()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();
        await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);

        var get = await w.Profiles().GetAsync(applicant, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, get.Outcome);
    }

    [Fact]
    public async Task ProfileUpdate_ChangesOnlyEditableFields()
    {
        var w = await World.CreateAsync();
        var clinic = await w.AddClinicAsync("Cedar Clinic");
        var id = await w.AddDietitianAsync("Verified", clinic, price: 40m);

        var result = await w.Profiles().UpdateAsync(id, ValidUpdate(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal("Sports nutrition", result.Value!.Specialization);
        Assert.Equal(["French", "Spanish"], result.Value.Languages);
        Assert.False(result.Value.OffersOnline);
        Assert.True(result.Value.OffersInPerson);
        await using var db = w.Context();
        var dietitian = await db.Dietitians.SingleAsync(d => d.DietitianID == id);
        Assert.Equal(clinic, dietitian.ClinicID);
        Assert.Equal("Verified", dietitian.VerificationStatus);
        Assert.Equal(40m, dietitian.ConsultationPrice);
        Assert.Equal(DomainRules.Roles.Dietitian, (await db.Users.SingleAsync(u => u.UserID == id)).Role);
    }

    [Fact]
    public async Task ProfileUpdate_RefusedForPendingDietitian()
    {
        var w = await World.CreateAsync();
        var id = await w.AddDietitianAsync("Pending", null);

        var get = await w.Profiles().GetAsync(id, CancellationToken.None);
        var put = await w.Profiles().UpdateAsync(id, ValidUpdate(), CancellationToken.None);

        Assert.False(get.Value!.CanEdit);
        Assert.Equal(ClinicManagementOutcome.Forbidden, put.Outcome);
        Assert.Equal(DietitianProfileService.Messages.NotVerified, put.Message);
        await using var db = w.Context();
        Assert.Equal("Clinical nutrition", (await db.Dietitians.SingleAsync(d => d.DietitianID == id)).Specialization);
    }

    [Fact]
    public async Task ProfileUpdate_ValidatesInput()
    {
        var w = await World.CreateAsync();
        var id = await w.AddDietitianAsync("Verified", null);

        var result = await w.Profiles().UpdateAsync(
            id, new UpdateDietitianProfileRequest { Specialization = "", Languages = [], OffersOnline = false, OffersInPerson = false },
            CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey("specialization"));
        Assert.True(result.Errors.ContainsKey("languages"));
        Assert.True(result.Errors.ContainsKey("modes"));
    }

    [Fact]
    public async Task ProfileUpdate_MissingDietitianRow_IsNotFound()
    {
        var w = await World.CreateAsync();
        var id = await w.AddUserAsync(DomainRules.Roles.Dietitian);

        var result = await w.Profiles().GetAsync(id, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.NotFound, result.Outcome);
    }

    // ------------------------------------------------------------------ provider gate (BR-097)

    [Theory]
    [InlineData("Pending")]
    [InlineData("Rejected")]
    public async Task UnverifiedDietitian_CannotUseAvailabilityOrClientManagement(string status)
    {
        var w = await World.CreateAsync();
        var id = await w.AddDietitianAsync(status, null);

        var availability = await new DietitianAvailabilityService(w, new Clock(Now)).ListAsync(id, null, CancellationToken.None);
        var clients = await new DietitianClientManagementService(w, w, new Clock(Now)).ListAsync(id, null, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.DietitianNotVerified, availability.Outcome);
        Assert.Equal(MealPlanOutcome.DietitianNotVerified, clients.Outcome);
    }

    [Fact]
    public async Task ApprovedIndependentDietitian_CanUseAvailabilityAndClientManagement()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();
        await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);
        await w.Applications().ApproveAsync(w.AdminId, await w.ApplicationIdAsync(applicant), CancellationToken.None);

        var availability = await new DietitianAvailabilityService(w, new Clock(Now)).ListAsync(applicant, null, CancellationToken.None);
        var clients = await new DietitianClientManagementService(w, w, new Clock(Now)).ListAsync(applicant, null, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, availability.Outcome);
        Assert.Equal(MealPlanOutcome.Success, clients.Outcome);
    }

    [Fact]
    public async Task PendingApplicant_HasNoProviderAccess()
    {
        var w = await World.CreateAsync();
        var applicant = Guid.NewGuid();
        await w.Applications().SubmitAsync(applicant, ApplicantEmail, Valid(), CancellationToken.None);

        var availability = await new DietitianAvailabilityService(w, new Clock(Now)).ListAsync(applicant, null, CancellationToken.None);
        var clients = await new DietitianClientManagementService(w, w, new Clock(Now)).ListAsync(applicant, null, CancellationToken.None);

        Assert.NotEqual(MealPlanOutcome.Success, availability.Outcome);
        Assert.NotEqual(MealPlanOutcome.Success, clients.Outcome);
    }

    // ------------------------------------------------------------------ helpers

    private static SubmitDietitianApplicationRequest Valid() => new()
    {
        FullName = "  Dana   Haddad ",
        Specialization = "Clinical nutrition",
        Languages = ["English", "Arabic", "english"],
        OffersOnline = true,
        OffersInPerson = false,
        ProfessionalDescription = "Registered dietitian.\nTen years in practice.",
    };

    private static UpdateDietitianProfileRequest ValidUpdate() => new()
    {
        Specialization = "Sports nutrition",
        Languages = ["Spanish", "French"],
        OffersOnline = false,
        OffersInPerson = true,
    };

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class World : ITrustedDatabase, IUserDatabase
    {
        private readonly string _name = "fr076-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var w = new World();
            await w.AddUserAsync(DomainRules.Roles.Admin, id: w.AdminId, name: "Platform Admin");
            return w;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public DietitianApplicationService Applications() => new(this, new Clock(Now));

        public DietitianProfileService Profiles() => new(this);

        public async Task<Guid> AddUserAsync(string role, Guid? id = null, string? email = null, string? name = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = name ?? role + " Person",
                Email = email ?? $"{userId:N}@fr076.test",
                Role = role,
                CreatedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task<Guid> AddClinicAsync(string name)
        {
            var manager = await AddUserAsync(DomainRules.Roles.ClinicAdmin);
            var clinic = new Clinic { ClinicID = Guid.NewGuid(), ClinicName = name, ManagerUserID = manager };
            await using var db = Context();
            db.Clinics.Add(clinic);
            await db.SaveChangesAsync();
            return clinic.ClinicID;
        }

        public async Task<Guid> AddDietitianAsync(string status, Guid? clinicId, decimal? price = null)
        {
            var id = await AddUserAsync(DomainRules.Roles.Dietitian);
            await using var db = Context();
            db.Dietitians.Add(new Dietitian
            {
                DietitianID = id,
                Specialization = "Clinical nutrition",
                VerificationStatus = status,
                ClinicID = clinicId,
                OffersOnline = true,
                ConsultationPrice = price,
                ConsultationCurrency = price is null ? null : "USD",
            });
            db.DietitianLanguages.Add(new DietitianLanguage { DietitianID = id, LanguageName = "English" });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<Guid> SubmitAsync()
        {
            var applicant = Guid.NewGuid();
            var result = await Applications().SubmitAsync(applicant, $"{applicant:N}@apply.test", Valid(), CancellationToken.None);
            Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
            return result.Value!.Application!.ApplicationId;
        }

        public async Task<Guid> ApplicationIdAsync(Guid applicant)
        {
            await using var db = Context();
            return await db.DietitianApplications
                .Where(a => a.ApplicantUserID == applicant)
                .OrderByDescending(a => a.SubmittedAt)
                .Select(a => a.ApplicationID)
                .FirstAsync();
        }
    }
}
