
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Assessments;
using SmartNutrition.Assistant;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using SmartNutrition.FoodAnalysis;
using SmartNutrition.Notifications;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using SmartNutrition.Restaurants;
using SmartNutrition.Sync;

namespace SmartNutrition
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            // FR-070: in Fr060Isolated only, take the PaymentConfirmationEmail settings (and nothing else) from
            // User Secrets. Every other environment is unchanged.
            SmartNutrition.Payments.PaymentConfirmationEmailUserSecrets.Apply(builder.Configuration, builder.Environment);
            // FR-006: in Fr060Isolated only, take the four NutritionAssistant settings (Endpoint, ApiKey, Model,
            // TimeoutSeconds) from User Secrets so the Body Scan provider's existing fallback can find them.
            SmartNutrition.Assistant.NutritionAssistantUserSecrets.Apply(builder.Configuration, builder.Environment);

            if (Fr017IsolatedProject.IsSetupRequested(args))
            {
                // Isolated project oyfkgluxjnflnppkjyb only. Shared production is refused.
                Environment.ExitCode = await Fr017IsolatedSetup.RunAsync(builder.Configuration);
                return;
            }

            if (Fr023ProviderProbe.IsRequested(args))
            {
                // One controlled OpenAI-compatible call; prints Status/Type/Code only.
                Environment.ExitCode = await Fr023ProviderProbe.RunAsync(builder.Configuration, CancellationToken.None);
                return;
            }

            if (DatabaseMigrationRunner.IsRequested(args))
            {
                if (OAuthLabEnvironment.RefusesDatabaseMigrations(builder.Environment))
                {
                    Console.Error.WriteLine(
                        "OAuthLab refuses migrate-database. Authentication-only lab "
                        + "scaffolding does not create application tables.");
                    Environment.ExitCode = 1;
                    return;
                }

                try
                {
                    await DatabaseMigrationRunner.ApplyPendingAsync(builder.Configuration);
                    Console.WriteLine(
                        "Pending migrations applied through "
                        + DatabaseMigrationRunner.TargetMigration
                        + ".");
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine(DatabaseMigrationRunner.DescribeFailure(exception));
                    Environment.ExitCode = 1;
                }

                return;
            }

            // OAuthLab: Auth → oyfkgluxjnflnppkijyb only; never the shared project.
            // AuthOnly (default) uses a non-routable DB placeholder; app tables are not migrated.
            OAuthLabEnvironment.EnsureSafe(builder.Configuration, builder.Environment);

            // Fr060Isolated: Auth + UserConnection → oyfkgluxjnflnppkijyb only; never shared.
            // Not AuthOnly — restricted smartnutrition_api UserConnection is required.
            Fr060IsolatedEnvironment.EnsureSafe(builder.Configuration, builder.Environment);

            // FR-075 disposable billing tests (test-only, off by default): only with the process flag, in
            // Development, against the marked local database. Fails closed; see Auth/Fr075DisposableTestMode.cs.
            Fr075DisposableTestMode.EnsureSafe(builder.Configuration, builder.Environment);

            // FR-069: MapStaticAssets serves gzip variants from the build output (obj/.../compressed), which only
            // Development finds automatically. Without this, gzip requests for the simulated checkout's JS and CSS
            // returned empty 200 responses in Fr060Isolated, so the checkout page never left "Loading".
            if (Fr060IsolatedEnvironment.IsActive(builder.Environment))
                builder.WebHost.UseStaticWebAssets();

            // Connect Entity Framework Core to Supabase PostgreSQL
            var connectionString = OAuthLabEnvironment.IsActive(builder.Environment)
                ? OAuthLabEnvironment.ResolveConnectionString(
                    builder.Configuration,
                    builder.Environment)
                : Fr060IsolatedEnvironment.IsActive(builder.Environment)
                    ? Fr060IsolatedEnvironment.ResolveDefaultConnection(
                        builder.Configuration,
                        builder.Environment)
                    : builder.Configuration.GetConnectionString("DefaultConnection");

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "The database connection string 'DefaultConnection' is missing.");
            }

            // Refuse permanent processing unless DeletionIsolated hosts all match.
            DeletionHostIdentity.EnsureSafeToEnable(builder.Configuration, builder.Environment);

            // Owner connection for postgres. It bypasses row-level security.
            // Setting a custom session variable, or SET ROLE authenticated, does
            // not by itself make auth.uid() trustworthy on this login. Controllers
            // must not use this context to read or write one user's records.
            builder.Services.AddDbContext<ApplicationDbContext>(options =>
                options.UseNpgsql(connectionString));

            // User data goes through ConnectionStrings:UserConnection, a restricted
            // login without BYPASSRLS. Until it is configured, user-data endpoints
            // answer 503. See Docs/implementation/user-scoped-database-access.md.
            builder.Services.AddSingleton<IUserDatabase, NpgsqlUserDatabase>();
            builder.Services.AddSingleton<ITrustedDatabase, NpgsqlTrustedDatabase>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddScoped<ProfileService>();
            builder.Services.AddScoped<SyncService>();
            builder.Services.Configure<DeletionProcessingOptions>(
                builder.Configuration.GetSection(DeletionProcessingOptions.SectionName));
            builder.Services.AddSingleton<IDeletionProcessingGate, ConfigurationDeletionProcessingGate>();
            builder.Services.AddSingleton(DeletionRetention.Production);
            builder.Services.AddScoped<IDeletionWorkQueue, PostgresDeletionWorkQueue>();
            builder.Services.AddScoped<IRetainedRecordsDatabase, TrustedRetainedRecordsDatabase>();
            builder.Services.AddScoped<IDeletionStepExecutor, PostgresDeletionStepExecutor>();
            builder.Services.AddSingleton<IUserAuthCleanup>(CreateAuthCleanup);
            builder.Services.AddSingleton<IUserStorageCleanup>(CreateStorageCleanup);
            builder.Services.Configure<DeletionCompletionEmailOptions>(
                builder.Configuration.GetSection(DeletionCompletionEmailOptions.SectionName));
            // Scoped: PostgresDeletionRecipientLookup needs ApplicationDbContext.
            builder.Services.AddScoped<IDeletionRecipientLookup, PostgresDeletionRecipientLookup>();
            builder.Services.AddSingleton<IDeletionCompletionMailer>(CreateCompletionMailer);
            builder.Services.AddScoped<DeletionProcessor>();
            // Deletion worker needs a real app database; keep it off for OAuthLab AuthOnly.
            // Fr060Isolated keeps PermanentProcessingEnabled false via appsettings.
            if (!RestaurantCatalogCli.IsRequested(args)
                && !OAuthLabEnvironment.IsActive(builder.Environment))
            {
                builder.Services.AddHostedService<DeletionProcessingWorker>();
            }

            builder.Services.AddScoped<DeletionService>();
            // FR-006: real vision provider only when BodyAssessmentAnalysis:Enabled; otherwise simulated.
            builder.Services.Configure<BodyAssessmentAnalysisOptions>(
                builder.Configuration.GetSection(BodyAssessmentAnalysisOptions.SectionName));
            builder.Services.AddHttpClient(nameof(OpenAiCompatibleBodyAssessmentAiProvider));
            builder.Services.AddSingleton<IBodyAssessmentAiProvider>(CreateBodyAssessmentAiProvider);
            builder.Services.AddSingleton<IBodyPhotoStorage>(CreateBodyPhotoStorage);
            builder.Services.AddScoped<BodyAssessmentService>();
            builder.Services.AddSingleton<NutritionCalculator>();
            builder.Services.AddScoped<INutritionAssessmentService, NutritionAssessmentService>();
            builder.Services.AddScoped<WaterReminderService>();
            builder.Services.AddScoped<AppointmentReminderService>();
            builder.Services.AddScoped<NotificationCategoryPreferenceService>(); // FR-079 meal, drink, new-plan and progress notifications
            builder.Services.AddScoped<SmartNutrition.Tracking.ActivityTrackingService>();
            builder.Services.AddScoped<SmartNutrition.Tracking.WorkoutTrackingService>();
            builder.Services.AddScoped<MealPlanService>();
            builder.Services.AddScoped<AdaptiveMealPlanService>();
            builder.Services.AddScoped<GroceryListService>();
            builder.Services.AddScoped<BudgetOptimizationService>();
            builder.Services.AddScoped<ProgressAnalyticsService>();
            builder.Services.AddScoped<WeeklyNutritionReportService>();
            builder.Services.AddScoped<FavoriteMealService>();
            builder.Services.AddScoped<HomeCookingService>();
            // FR-060 (browse) + FR-061–063 booking/clients/availability.
            builder.Services.AddScoped<SmartNutrition.Professional.DietitianBrowseService>();
            builder.Services.AddScoped<SmartNutrition.Professional.DietitianClientManagementService>();
            builder.Services.AddScoped<SmartNutrition.Professional.DietitianAvailabilityService>();
            builder.Services.AddScoped<SmartNutrition.Professional.DietitianPricingService>();
            builder.Services.Configure<SmartNutrition.Professional.AppointmentBookingOptions>(
                builder.Configuration.GetSection(SmartNutrition.Professional.AppointmentBookingOptions.SectionName));
            builder.Services.AddScoped<SmartNutrition.Professional.AppointmentBookingService>();
            // FR-069: payment methods and providers. Throws here if the Payments section is unsafe;
            // the simulated provider is accepted only in the verified Fr060Isolated environment.
            SmartNutrition.Payments.PaymentServiceCollectionExtensions.AddSmartNutritionPayments(
                builder.Services, builder.Configuration, builder.Environment);
            // FR-069: deposit attempt processing, used by the Phase 4 payment endpoints.
            builder.Services.AddScoped<SmartNutrition.Payments.DepositPaymentService>();
            // FR-070: payment records and confirmations (read-only over the FR-069 Payments table).
            builder.Services.AddScoped<SmartNutrition.Payments.PaymentHistoryService>();
            // FR-071: clinic information and the clinic administrator dashboard (owner-filtered, trusted login).
            builder.Services.AddScoped<SmartNutrition.Clinics.ClinicManagementService>();
            // FR-072: the clinic's dietitian roster (add and remove; only Dietitians.ClinicID changes).
            builder.Services.AddScoped<SmartNutrition.Clinics.ClinicDietitianService>();
            // FR-076 Independent Dietitian Accounts: applications, admin review and the dietitian's own profile.
            builder.Services.AddScoped<SmartNutrition.Professional.DietitianApplicationService>();
            builder.Services.AddScoped<SmartNutrition.Professional.DietitianProfileService>();
            builder.Services.AddScoped<SmartNutrition.Clinics.ClinicAppointmentService>();
            builder.Services.AddScoped<SmartNutrition.Clinics.ClinicStatisticsService>();
            builder.Services.AddScoped<SmartNutrition.Clinics.ClinicAvailabilityService>();
            // FR-075: monthly platform fees (owner- or Admin-filtered, trusted login). Fee payments use the FR-069
            // providers; verified callbacks reach ClinicFeePaymentService through DepositPaymentService.
            builder.Services.AddScoped<SmartNutrition.PlatformFees.PlatformFeeService>();
            builder.Services.AddScoped<SmartNutrition.Admin.AdminAuditService>(); // FR-077 (BR-114)
            builder.Services.AddScoped<SmartNutrition.Admin.AdminAuditLogQueryService>(); // FR-077 Part 13 read-only audit log
            builder.Services.AddScoped<SmartNutrition.Admin.AdminOverviewService>(); // FR-077 overview
            builder.Services.AddScoped<SmartNutrition.Admin.AdminUserDirectoryService>(); // FR-077 user directory
            builder.Services.AddScoped<SmartNutrition.Admin.AdminClinicDirectoryService>(); // FR-077 clinic directory
            builder.Services.AddScoped<SmartNutrition.Admin.AdminClinicCreationService>(); // FR-077 clinic creation
            builder.Services.AddScoped<SmartNutrition.Admin.AdminClinicManagerAssignmentService>(); // FR-077 clinic manager assignment
            builder.Services.AddScoped<SmartNutrition.Admin.AdminDietitianVerificationService>(); // FR-078 dietitian verification
            builder.Services.AddScoped<SmartNutrition.Admin.AdminFoodCatalogService>(); // FR-077 food catalog administration
            builder.Services.AddScoped<SmartNutrition.Admin.AdminMealCatalogService>(); // FR-077 meal and recipe catalog administration
            builder.Services.AddScoped<SmartNutrition.Admin.AdminRestaurantCatalogService>(); // FR-077 restaurant administration
            builder.Services.AddScoped<SmartNutrition.Admin.AdminDishCatalogService>(); // FR-077 restaurant dish administration
            // FR-077 Part 6B: suspend/reactivate. Served only after Part 6C enforces suspension everywhere (404 until then).
            builder.Services.AddScoped<SmartNutrition.Admin.AdminAccountSuspensionService>();
            builder.Services.AddSingleton(new SmartNutrition.Admin.AdminAccountSuspensionGate(Enabled: false));
            builder.Services.AddScoped<SmartNutrition.PlatformFees.ClinicFeePaymentService>();
            // FR-075: monthly fee creation, run by the FR-068 hold sweeper (no timer of its own).
            builder.Services.AddSingleton<SmartNutrition.PlatformFees.PlatformFeeGenerationJob>();
            // FR-070: confirmation emails. Without PaymentConfirmationEmail:SmtpHost and FromAddress (secrets or
            // environment only) nothing is sent and the worker is not started.
            builder.Services.Configure<SmartNutrition.Payments.PaymentConfirmationEmailOptions>(
                builder.Configuration.GetSection(SmartNutrition.Payments.PaymentConfirmationEmailOptions.SectionName));
            var paymentEmailConfigured = builder.Configuration
                .GetSection(SmartNutrition.Payments.PaymentConfirmationEmailOptions.SectionName)
                .Get<SmartNutrition.Payments.PaymentConfirmationEmailOptions>()?.IsConfigured == true;
            if (paymentEmailConfigured)
            {
                builder.Services.AddSingleton<SmartNutrition.Payments.IPaymentConfirmationMailer, SmartNutrition.Payments.SmtpPaymentConfirmationMailer>();
            }
            else
            {
                builder.Services.AddSingleton<SmartNutrition.Payments.IPaymentConfirmationMailer, SmartNutrition.Payments.UnconfiguredPaymentConfirmationMailer>();
            }

            builder.Services.AddSingleton<SmartNutrition.Payments.PaymentConfirmationEmailProcessor>();
            if (paymentEmailConfigured
                && !RestaurantCatalogCli.IsRequested(args)
                && !OAuthLabEnvironment.IsActive(builder.Environment))
            {
                builder.Services.AddHostedService<SmartNutrition.Payments.PaymentConfirmationEmailWorker>();
            }
            // FR-069 Phase 5: background payment verification and reversal retries. No timer of its own: the
            // FR-068 hold sweeper runs it after each sweep. A no-op while no payment provider is registered.
            builder.Services.AddSingleton<SmartNutrition.Payments.PaymentBackgroundProcessor>();
            // FR-068: releases expired 30-minute deposit holds for all users (needs TrustedConnection),
            // then runs the FR-069 background payment work in the same cycle.
            if (!RestaurantCatalogCli.IsRequested(args)
                && !OAuthLabEnvironment.IsActive(builder.Environment))
            {
                builder.Services.AddHostedService<SmartNutrition.Professional.AppointmentHoldSweeper>();
            }
            // FR-083 (proposed): Premium checkout, activation after provider confirmation, renewal, cancellation,
            // admin grants; simulated payments only. The sweeper closes unpaid checkouts after 15 minutes.
            builder.Services.AddScoped<SmartNutrition.Billing.ISubscriptionProviderSource, SmartNutrition.Billing.CatalogSubscriptionProviderSource>();
            builder.Services.AddScoped<SmartNutrition.Billing.SubscriptionOperations>();
            if (!RestaurantCatalogCli.IsRequested(args)
                && !OAuthLabEnvironment.IsActive(builder.Environment))
            {
                builder.Services.AddHostedService<SmartNutrition.Billing.SubscriptionCheckoutSweeper>();
            }
            // Maria's FR-060 directory (names via public.dietitian_public_names).
            // Routed at api/account/dietitian-directory to avoid clashing with browse.
            builder.Services.AddScoped<SmartNutrition.Dietitians.IDietitianNameSource, SmartNutrition.Dietitians.PostgresDietitianNameSource>();
            builder.Services.AddScoped<SmartNutrition.Dietitians.DietitianDirectoryService>();
            builder.Services.Configure<RestaurantCatalogOptions>(
                builder.Configuration.GetSection(RestaurantCatalogOptions.SectionName));
            builder.Services.Configure<ApifyOptions>(
                builder.Configuration.GetSection(ApifyOptions.SectionName));
            builder.Services.Configure<SmartNutrition.Billing.DevelopmentPremiumOptions>(
                builder.Configuration.GetSection(SmartNutrition.Billing.DevelopmentPremiumOptions.SectionName));
            builder.Services.AddSingleton<SmartNutrition.Billing.IPlanAccessLoader, SmartNutrition.Billing.PlanAccessLoader>();
            builder.Services.AddSingleton<FileRestaurantCatalogSource>();
            builder.Services.AddSingleton<IRestaurantCatalogSource, CompositeRestaurantCatalogSource>();
            builder.Services.AddHttpClient<IRestaurantDataProvider, OsmNominatimRestaurantProvider>();
            builder.Services.AddHttpClient<IRestaurantMenuProvider, ApifyTravelEatMenuProvider>();
            builder.Services.AddScoped<RestaurantCatalogImportService>();
            builder.Services.AddScoped<RestaurantMenuImportService>();
            builder.Services.AddScoped<RestaurantRecommendationService>();
            builder.Services.AddScoped<SmartNutrition.Billing.SubscriptionService>();
            builder.Services.Configure<NutritionAssistantOptions>(
                builder.Configuration.GetSection(NutritionAssistantOptions.SectionName));
            builder.Services.Configure<FoodPhotoAnalysisOptions>(
                builder.Configuration.GetSection(FoodPhotoAnalysisOptions.SectionName));
            builder.Services.AddHttpClient(nameof(OpenAiCompatibleNutritionAssistantProvider));
            builder.Services.AddHttpClient(nameof(OpenAiCompatibleFoodPhotoAnalysisProvider));
            builder.Services.AddSingleton<INutritionAssistantProvider>(CreateNutritionAssistantProvider);
            builder.Services.AddSingleton<IFoodPhotoAnalysisProvider>(CreateFoodPhotoAnalysisProvider);
            builder.Services.AddSingleton<SmartNutrition.Admin.AiModelCatalog>(); // FR-077 Part 10 AI settings
            builder.Services.AddScoped<SmartNutrition.Admin.IAiRuntimeSettings, SmartNutrition.Admin.AiRuntimeSettings>();
            builder.Services.AddScoped<SmartNutrition.Admin.AdminAiSettingsService>();
            builder.Services.AddScoped<AiAssistantService>();
            builder.Services.AddScoped<FoodPhotoAnalysisService>();
            builder.Services.AddScoped<SmartNutrition.Progress.ProgressPhotoService>(); // FR-080 progress photos

            // JWT settings come from the host environment or user secrets.
            // HomeController stays public because no fallback authorization policy is set.
            builder.AddSupabaseJwtAuthentication();
            builder.Services.AddApplicationRoleAuthorization();
            builder.Services.AddSuspendedAccountEnforcement(); // FR-077 Part 6C1

            // Sign-up and sign-in call Supabase Auth with the publishable key only.
            builder.AddSupabaseAuthClient();
            // FR-069 Phase 4: payment rate limits (per signed-in user, or per peer IP; 429 with Retry-After).
            SmartNutrition.Payments.PaymentRateLimits.AddPaymentRateLimits(builder.Services);

            // NFR-002: the hosted demo prepares its first requests at start (reads only).
            if (Fr060IsolatedEnvironment.IsActive(builder.Environment) && !RestaurantCatalogCli.IsRequested(args))
            {
                builder.Services.AddHostedService<StartupWarmUp>();
            }

            // Add services to the container.
            // FR-077 Part 9D: a retirement-trigger refusal answers 409, not 500 (nothing is saved).
            builder.Services.AddControllersWithViews(options => options.Filters.Add<SmartNutrition.Controllers.CatalogRetirementRefusalFilter>());

            // The Expo web app runs on port 8081 and calls this API in the browser.
            // OAuthLab / Fr060Isolated are local isolated envs (User Secrets are not loaded).
            if (IsLocalBrowserApiHost(builder.Environment))
            {
                builder.Services.AddCors(options =>
                {
                    options.AddPolicy("ExpoWeb", policy =>
                        policy.SetIsOriginAllowed(IsLocalExpoWebOrigin)
                            .AllowAnyHeader()
                            .AllowAnyMethod());
                });
            }

            var app = builder.Build();

            // FR-069: build the payment catalogue now, so a provider that refuses this environment
            // stops startup instead of failing on the first payment request.
            app.Services.GetRequiredService<SmartNutrition.Payments.PaymentMethodCatalog>();

            if (RestaurantCatalogCli.IsRequested(args))
            {
                Environment.ExitCode = await RestaurantCatalogCli.RunAsync(
                    app.Services,
                    args,
                    CancellationToken.None);
                return;
            }

            // Configure the HTTP request pipeline.
            if (!IsLocalBrowserApiHost(app.Environment))
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseRouting();
            if (IsLocalBrowserApiHost(app.Environment))
            {
                app.UseCors("ExpoWeb");
            }
            app.UseAuthentication();
            // After authentication so per-user limits (FR-069) see the validated user; before authorization
            // so the existing per-IP auth limit still applies to every auth request as before.
            app.UseRateLimiter();
            // FR-077 Part 6C1: protected requests of a suspended account are refused (403), with the status read from
            // the database on every request; failures answer 503. OAuthLab AuthOnly has no database by design.
            if (!(OAuthLabEnvironment.IsActive(app.Environment) && OAuthLabEnvironment.IsAuthOnly(app.Configuration)))
            {
                app.UseSuspendedAccountEnforcement();
            }
            app.UseAuthorization();

            app.MapStaticAssets();
            // Lightweight liveness probe for the Node LAN proxy and startup scripts.
            // No secrets, connection strings, or infrastructure details.
            app.MapGet("/health", () => Results.Json(new { status = "ok", service = "SmartNutrition" }))
                .AllowAnonymous();
            app.MapControllers();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}")
                .WithStaticAssets();

            app.Run();
        }

        private static IDeletionCompletionMailer CreateCompletionMailer(IServiceProvider services)
        {
            var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<DeletionCompletionEmailOptions>>().Value;
            var loggerFactory = services.GetRequiredService<ILoggerFactory>();
            if (string.IsNullOrWhiteSpace(options.SmtpHost))
            {
                return new UnconfiguredDeletionCompletionMailer(
                    loggerFactory.CreateLogger<UnconfiguredDeletionCompletionMailer>());
            }

            return new SmtpDeletionCompletionMailer(
                Microsoft.Extensions.Options.Options.Create(options),
                loggerFactory.CreateLogger<SmtpDeletionCompletionMailer>());
        }

        private static INutritionAssistantProvider CreateNutritionAssistantProvider(IServiceProvider services)
        {
            var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<NutritionAssistantOptions>>();
            if (string.IsNullOrWhiteSpace(options.Value.Endpoint)
                || string.IsNullOrWhiteSpace(options.Value.ApiKey))
            {
                return new UnconfiguredNutritionAssistantProvider();
            }

            return new OpenAiCompatibleNutritionAssistantProvider(
                services.GetRequiredService<System.Net.Http.IHttpClientFactory>(),
                options,
                services.GetRequiredService<ILogger<OpenAiCompatibleNutritionAssistantProvider>>());
        }

        private static IFoodPhotoAnalysisProvider CreateFoodPhotoAnalysisProvider(IServiceProvider services)
        {
            var food = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<FoodPhotoAnalysisOptions>>().Value;
            var assistant = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<NutritionAssistantOptions>>().Value;
            // Prefer FoodPhotoAnalysis:*; fall back to the same OpenAI-compatible credentials as FR-023.
            var endpoint = FirstNonEmpty(food.Endpoint, assistant.Endpoint);
            var apiKey = FirstNonEmpty(food.ApiKey, assistant.ApiKey);
            var (model, timeout) = SmartNutrition.Admin.AiModelCatalog.FoodPhotoDefaults(food, assistant);

            if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(apiKey))
            {
                return new UnconfiguredFoodPhotoAnalysisProvider();
            }

            return new OpenAiCompatibleFoodPhotoAnalysisProvider(
                services.GetRequiredService<System.Net.Http.IHttpClientFactory>(),
                endpoint,
                apiKey,
                model,
                timeout,
                services.GetRequiredService<ILogger<OpenAiCompatibleFoodPhotoAnalysisProvider>>());
        }

        // FR-006. Simulated unless explicitly enabled. Credentials: BodyAssessmentAnalysis:* first,
        // then the existing FoodPhotoAnalysis:* / NutritionAssistant:* vision settings.
        internal static IBodyAssessmentAiProvider CreateBodyAssessmentAiProvider(IServiceProvider services)
        {
            var body = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<BodyAssessmentAnalysisOptions>>().Value;
            if (!body.Enabled)
            {
                return new SimulatedBodyAssessmentAiProvider();
            }

            var food = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<FoodPhotoAnalysisOptions>>().Value;
            var assistant = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<NutritionAssistantOptions>>().Value;
            var endpoint = FirstNonEmpty(body.Endpoint, food.Endpoint, assistant.Endpoint);
            var apiKey = FirstNonEmpty(body.ApiKey, food.ApiKey, assistant.ApiKey);
            var (defaultModel, defaultTimeout) = SmartNutrition.Admin.AiModelCatalog.FoodPhotoDefaults(food, assistant);
            var logger = services.GetRequiredService<ILogger<OpenAiCompatibleBodyAssessmentAiProvider>>();
            if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(apiKey))
            {
                logger.LogWarning("BodyAssessmentAnalysis is enabled but no vision endpoint/API key is configured; using the simulated provider.");
                return new SimulatedBodyAssessmentAiProvider();
            }

            return new OpenAiCompatibleBodyAssessmentAiProvider(
                services.GetRequiredService<System.Net.Http.IHttpClientFactory>(),
                endpoint,
                apiKey,
                FirstNonEmpty(body.Model, defaultModel)!,
                body.TimeoutSeconds > 0 ? body.TimeoutSeconds : Math.Max(defaultTimeout, 60),
                logger);
        }

        private static string? FirstNonEmpty(params string?[] values) =>
            values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        private static IBodyPhotoStorage CreateBodyPhotoStorage(IServiceProvider services)
        {
            var configuration = services.GetRequiredService<IConfiguration>();
            return SupabaseProjectUrl.TryResolve(configuration, out var url)
                ? new SupabaseBodyPhotoStorage(new HttpClientHandler(), url)
                : new UnconfiguredBodyPhotoStorage();
        }

        private static IUserAuthCleanup CreateAuthCleanup(IServiceProvider services) =>
            CreatePrivilegedCleanup<IUserAuthCleanup>(
                services,
                (handler, url, key) => new SupabaseAuthUserDeleter(handler, url, key),
                new UnconfiguredSupabaseAuthDeletion());

        private static IUserStorageCleanup CreateStorageCleanup(IServiceProvider services) =>
            CreatePrivilegedCleanup<IUserStorageCleanup>(
                services,
                (handler, url, key) => new SupabaseStorageObjectDeleter(handler, url, key),
                new UnconfiguredSupabaseStorageDeletion());

        private static TCleanup CreatePrivilegedCleanup<TCleanup>(
            IServiceProvider services,
            Func<HttpMessageHandler, Uri, string, TCleanup> create,
            TCleanup unconfigured)
        {
            var configuration = services.GetRequiredService<IConfiguration>();
            var key = configuration["Deletion:Privileged:AuthAdminKey"];
            if (!PrivilegedDeletionKey.IsServerAdminKey(key)
                || !TryResolvePrivilegedProjectUrl(configuration, out var url))
            {
                return unconfigured;
            }

            return create(new HttpClientHandler(), url, key!);
        }

        // Prefer Deletion:Privileged:ProjectUrl. Otherwise reuse the JWT issuer host.
        private static bool TryResolvePrivilegedProjectUrl(IConfiguration configuration, out Uri url) =>
            SupabaseProjectUrl.TryResolve(configuration, out url);

        private static bool IsLocalBrowserApiHost(IHostEnvironment environment) =>
            environment.IsDevelopment()
            || OAuthLabEnvironment.IsActive(environment)
            || Fr060IsolatedEnvironment.IsActive(environment);

        private static bool IsLocalExpoWebOrigin(string origin)
        {
            // Expo uses 8081, then 8082 and the next free ports when 8081 is taken.
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Port < 8081
                || uri.Port > 8090)
            {
                return false;
            }

            if (uri.Host is "localhost" or "127.0.0.1")
            {
                return true;
            }

            var parts = uri.Host.Split('.');
            return parts.Length == 4
                && parts[0] == "192"
                && parts[1] == "168"
                && parts.All(part => byte.TryParse(part, out _));
        }
    }
}
