using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SmartNutrition.Assessments;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

[CollectionDefinition("FoodPhotoPostgres", DisableParallelization = true)]
public sealed class FoodPhotoPostgresCollection : ICollectionFixture<object>
{
}

/// <summary>
/// FR-041 multi-instance concurrency against PostgreSQL (FOR UPDATE + unique FoodLog index).
/// 2026-12-23: runs only against the isolated project (oyfkgluxjnflnppkijyb), using
/// ConnectionStrings:DefaultConnection (PostgreSQL owner login) from appsettings.Fr060Isolated.json, and only when
/// FR041_ISOLATED_PG=1 is set. User Secrets (often the shared project) are no longer read. Returns early when not
/// opted in, the file or connection is missing, or the server is unreachable; any other target is refused.
/// </summary>
[Collection("FoodPhotoPostgres")]
public class FoodPhotoConfirmConcurrencyPostgresTests
{
    private static readonly DateTimeOffset ClockNow = new(2026, 12, 3, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Concurrent_confirm_requests_create_exactly_one_food_log()
    {
        if (!TryOpenOwnerConnection(out var connectionString, out var skipReason))
        {
            // Still assert the skip path is intentional so the suite stays green offline.
            Assert.False(string.IsNullOrWhiteSpace(skipReason));
            return;
        }

        await using var setup = await PostgresHarness.CreateAsync(connectionString!);
        var analysisId = await setup.SeedPendingAnalysisAsync();
        var serviceA = setup.CreateService();
        var serviceB = setup.CreateService();

        var results = await Task.WhenAll(
            serviceA.ConfirmAsync(setup.UserId, analysisId, "token", CancellationToken.None),
            serviceB.ConfirmAsync(setup.UserId, analysisId, "token", CancellationToken.None));

        Assert.All(results, result => Assert.Equal(FoodPhotoOutcome.Success, result.Outcome));
        Assert.Equal(results[0].Value!.FoodLogId, results[1].Value!.FoodLogId);
        Assert.Equal("Confirmed", results[0].Value!.Status);
        Assert.Equal("Confirmed", results[1].Value!.Status);

        await using var db = setup.CreateContext();
        Assert.Equal(1, await db.FoodLogs.CountAsync(log => log.UserID == setup.UserId));
        Assert.Equal(1, await db.FoodLogItems.CountAsync(item =>
            db.FoodLogs.Any(log => log.FoodLogID == item.FoodLogID && log.UserID == setup.UserId)));
        var analysis = await db.FoodPhotoAnalyses.SingleAsync(item => item.AnalysisID == analysisId);
        Assert.Equal("Confirmed", analysis.Status);
        Assert.NotNull(analysis.FoodLogID);
        Assert.Equal(
            1,
            await db.FoodPhotoAnalyses.CountAsync(item =>
                item.FoodLogID == analysis.FoodLogID));
    }

    [Fact]
    public async Task Concurrent_confirm_preserves_ownership_boundaries()
    {
        if (!TryOpenOwnerConnection(out var connectionString, out _))
        {
            return;
        }

        await using var setup = await PostgresHarness.CreateAsync(connectionString!);
        var analysisId = await setup.SeedPendingAnalysisAsync();
        var otherUser = await setup.AddUserAsync();
        var service = setup.CreateService();

        var foreign = await service.ConfirmAsync(otherUser, analysisId, "token", CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.NotFound, foreign.Outcome);

        var owned = await service.ConfirmAsync(setup.UserId, analysisId, "token", CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, owned.Outcome);

        await using var db = setup.CreateContext();
        Assert.Equal(1, await db.FoodLogs.CountAsync(log => log.UserID == setup.UserId));
        Assert.Equal(0, await db.FoodLogs.CountAsync(log => log.UserID == otherUser));
    }

    [Fact]
    public async Task Repeated_confirm_after_concurrent_success_stays_idempotent()
    {
        if (!TryOpenOwnerConnection(out var connectionString, out _))
        {
            return;
        }

        await using var setup = await PostgresHarness.CreateAsync(connectionString!);
        var analysisId = await setup.SeedPendingAnalysisAsync();
        var serviceA = setup.CreateService();
        var serviceB = setup.CreateService();

        var concurrent = await Task.WhenAll(
            serviceA.ConfirmAsync(setup.UserId, analysisId, "token", CancellationToken.None),
            serviceB.ConfirmAsync(setup.UserId, analysisId, "token", CancellationToken.None));
        Assert.All(concurrent, result => Assert.Equal(FoodPhotoOutcome.Success, result.Outcome));
        var foodLogId = concurrent[0].Value!.FoodLogId;

        var again = await setup.CreateService().ConfirmAsync(
            setup.UserId,
            analysisId,
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, again.Outcome);
        Assert.Equal(foodLogId, again.Value!.FoodLogId);

        await using var db = setup.CreateContext();
        Assert.Equal(1, await db.FoodLogs.CountAsync(log => log.UserID == setup.UserId));
        Assert.Equal(
            1,
            await db.FoodLogItems.CountAsync(item =>
                db.FoodLogs.Any(log => log.FoodLogID == item.FoodLogID && log.UserID == setup.UserId)));
    }

    [Fact]
    public async Task Invalid_quantity_confirm_leaves_pending_without_food_log_on_postgres()
    {
        if (!TryOpenOwnerConnection(out var connectionString, out _))
        {
            return;
        }

        await using var setup = await PostgresHarness.CreateAsync(connectionString!);
        var analysisId = await setup.SeedPendingAnalysisAsync(quantityGrams: null);
        var result = await setup.CreateService().ConfirmAsync(
            setup.UserId,
            analysisId,
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.InvalidRequest, result.Outcome);
        Assert.Contains("portion", result.Message, StringComparison.OrdinalIgnoreCase);

        await using var db = setup.CreateContext();
        var analysis = await db.FoodPhotoAnalyses.SingleAsync(item => item.AnalysisID == analysisId);
        Assert.Equal("PendingConfirmation", analysis.Status);
        Assert.Null(analysis.FoodLogID);
        Assert.Equal(0, await db.FoodLogs.CountAsync(log => log.UserID == setup.UserId));
    }

    [Fact]
    public async Task Isolated_project_has_no_foodlog_duplicates_and_unique_index()
    {
        if (!TryOpenOwnerConnection(out var connectionString, out _))
        {
            return;
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString!);
        Assert.Equal($"db.{TestDatabaseTargetGuard.IsolatedProjectRef}.supabase.co", builder.Host);
        Assert.DoesNotContain(TestDatabaseTargetGuard.ForbiddenProjectRef, connectionString!, StringComparison.OrdinalIgnoreCase);

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();

        await using (var dup = new NpgsqlCommand(
            """
            SELECT COUNT(*)::int
            FROM (
                SELECT "FoodLogID"
                FROM public."FoodPhotoAnalyses"
                WHERE "FoodLogID" IS NOT NULL
                GROUP BY "FoodLogID"
                HAVING COUNT(*) > 1
            ) d;
            """,
            conn))
        {
            var duplicates = (int)(await dup.ExecuteScalarAsync() ?? 0);
            Assert.Equal(0, duplicates);
        }

        // Verify only: the companion script was applied to the isolated project separately (2026-12-23, owner-approved).
        await using (var index = new NpgsqlCommand(
            """
            SELECT COUNT(*)::int
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            WHERE i.indrelid = 'public."FoodPhotoAnalyses"'::regclass
              AND c.relname = 'UX_FoodPhotoAnalyses_FoodLog'
              AND i.indisunique
              AND i.indisvalid
              AND pg_get_expr(i.indpred, i.indrelid) = '("FoodLogID" IS NOT NULL)';
            """,
            conn))
        {
            var count = (int)(await index.ExecuteScalarAsync() ?? 0);
            Assert.Equal(1, count);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SmartNutrition.csproj")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate SmartNutrition.csproj from test output.");
    }

    private static bool TryOpenOwnerConnection(out string? connectionString, out string skipReason)
    {
        connectionString = null;
        skipReason = string.Empty;
        try
        {
            if (Environment.GetEnvironmentVariable("FR041_ISOLATED_PG") != "1")
            {
                skipReason = "FR041_ISOLATED_PG=1 is not set.";
                return false;
            }

            var settings = Path.Combine(FindRepoRoot(), "appsettings.Fr060Isolated.json");
            if (!File.Exists(settings))
            {
                skipReason = "appsettings.Fr060Isolated.json is not present.";
                return false;
            }

            var config = new ConfigurationBuilder().AddJsonFile(settings, optional: false).Build();
            var cs = config.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(cs))
            {
                skipReason = "DefaultConnection is not configured.";
                return false;
            }

            // Central guard first (refuses the shared project and any non-isolated remote host), then require the
            // isolated pooler and project explicitly, before any SQL runs or any Auth account is created.
            TestDatabaseTargetGuard.Validate(cs, "appsettings.Fr060Isolated.json ConnectionStrings:DefaultConnection");
            var target = new NpgsqlConnectionStringBuilder(cs);
            if (!(target.Host ?? string.Empty).EndsWith(".pooler.supabase.com", StringComparison.Ordinal)
                || !(target.Username ?? string.Empty).EndsWith("." + TestDatabaseTargetGuard.IsolatedProjectRef, StringComparison.Ordinal)
                || cs.Contains(TestDatabaseTargetGuard.ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnsafeTestDatabaseTargetException("FR-041 concurrency tests run only against the isolated project.");
            }

            // 2026-12-23 (Option A): the central guard cannot read the pooler username at connection time, so use the
            // isolated project's direct host, derived from the already verified project identity. The guard is unchanged
            // and validates this derived target too.
            var builder = new NpgsqlConnectionStringBuilder(cs)
            {
                Host = $"db.{TestDatabaseTargetGuard.IsolatedProjectRef}.supabase.co",
                Port = 5432,
                Username = "postgres",
                SslMode = SslMode.Require,
                Timeout = 30,
                CommandTimeout = 60,
                MaxPoolSize = 8,
                KeepAlive = 30
            };
            TestDatabaseTargetGuard.Validate(builder.ConnectionString, "FR-041 isolated direct host");
            if (!string.Equals(builder.Host, $"db.{TestDatabaseTargetGuard.IsolatedProjectRef}.supabase.co", StringComparison.Ordinal)
                || builder.ConnectionString.Contains(TestDatabaseTargetGuard.ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnsafeTestDatabaseTargetException("FR-041 direct host is not the isolated project.");
            }
            if (!string.Equals(builder.Username?.Split('.')[0], "postgres", StringComparison.OrdinalIgnoreCase))
            {
                skipReason = "Unexpected database username for FR-041 concurrency probe.";
                return false;
            }

            // Probe connectivity so offline / flaky pooler runs skip instead of failing the suite.
            using (var probe = new NpgsqlConnection(builder.ConnectionString))
            {
                probe.Open();
                using var cmd = new NpgsqlCommand("SELECT 1", probe);
                cmd.ExecuteScalar();
            }

            connectionString = builder.ConnectionString;
            return true;
        }
        catch (UnsafeTestDatabaseTargetException)
        {
            throw;
        }
        catch (Exception exception) when (Environment.GetEnvironmentVariable("FR041_ISOLATED_PG") == "1")
        {
            // Opted in: a connection failure (DNS, IPv6, network, login) must fail visibly, never pass silently.
            throw new InvalidOperationException("FR-041 isolated connection failed: " + exception.GetType().Name + ": " + exception.Message, exception);
        }
        catch (Exception exception)
        {
            skipReason = exception.Message;
            return false;
        }
    }

    private sealed class PostgresHarness : IAsyncDisposable
    {
        private readonly string _connectionString;
        private readonly List<Guid> _userIds = [];
        private readonly List<Guid> _analysisIds = [];
        private readonly List<Guid> _mediaIds = [];
        private readonly List<Guid> _foodLogIds = [];

        private PostgresHarness(string connectionString, Guid userId)
        {
            _connectionString = connectionString;
            UserId = userId;
            _userIds.Add(userId);
        }

        public Guid UserId { get; }

        public static async Task<PostgresHarness> CreateAsync(string connectionString)
        {
            var harness = new PostgresHarness(connectionString, Guid.NewGuid());
            await harness.EnsureUniqueIndexAsync();
            await harness.InsertUserAsync(harness.UserId);
            return harness;
        }

        public FoodPhotoAnalysisService CreateService() =>
            new(
                new OwnerNpgsqlDatabase(_connectionString),
                new RecordingStorage(),
                new FixedProvider(),
                new FixedTimeProvider(ClockNow),
                PassthroughPlanAccessLoader.Instance);

        public ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(_connectionString)
                .Options;
            return new ApplicationDbContext(options);
        }

        public async Task<Guid> AddUserAsync()
        {
            var userId = Guid.NewGuid();
            await InsertUserAsync(userId);
            _userIds.Add(userId);
            return userId;
        }

        public async Task<Guid> SeedPendingAnalysisAsync(decimal? quantityGrams = 110m)
        {
            await using var db = CreateContext();
            var mediaId = Guid.NewGuid();
            var analysisId = Guid.NewGuid();
            db.MediaFiles.Add(new MediaFile
            {
                MediaID = mediaId,
                UserID = UserId,
                StoragePath = $"{UserId:D}/fr041-concurrency-{mediaId:N}.jpg",
                MediaType = "FoodPhoto",
                CreatedAt = ClockNow.UtcDateTime
            });
            db.FoodPhotoAnalyses.Add(new FoodPhotoAnalysis
            {
                AnalysisID = analysisId,
                UserID = UserId,
                MediaID = mediaId,
                CreatedAt = ClockNow.UtcDateTime,
                Status = "PendingConfirmation"
            });
            db.FoodPhotoAnalysisItems.Add(new FoodPhotoAnalysisItem
            {
                ItemID = Guid.NewGuid(),
                AnalysisID = analysisId,
                Description = "Concurrency chicken",
                QuantityGrams = quantityGrams,
                EstimatedCalories = 180m,
                ProteinG = 30m,
                CarbsG = 0m,
                FatG = 4m,
                IsUserCorrected = false,
                SortOrder = 0
            });
            await db.SaveChangesAsync();
            _mediaIds.Add(mediaId);
            _analysisIds.Add(analysisId);
            return analysisId;
        }

        private async Task EnsureUniqueIndexAsync()
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                """
                CREATE UNIQUE INDEX IF NOT EXISTS "UX_FoodPhotoAnalyses_FoodLog"
                ON public."FoodPhotoAnalyses" ("FoodLogID")
                WHERE "FoodLogID" IS NOT NULL;
                """,
                conn);
            await cmd.ExecuteNonQueryAsync();
        }

        private async Task InsertUserAsync(Guid userId)
        {
            // Production Supabase requires auth.users before public."Users" (FK_Users_auth_users_id).
            await using (var conn = new NpgsqlConnection(_connectionString))
            {
                await conn.OpenAsync();
                await using var auth = new NpgsqlCommand(
                    """
                    INSERT INTO auth.users (
                        instance_id, id, aud, role, email, encrypted_password,
                        email_confirmed_at, raw_app_meta_data, raw_user_meta_data,
                        created_at, updated_at,
                        confirmation_token, recovery_token, email_change_token_new, email_change
                    )
                    VALUES (
                        '00000000-0000-0000-0000-000000000000'::uuid,
                        @id, 'authenticated', 'authenticated', @email, crypt('fr041-test', gen_salt('bf')),
                        now(), '{"provider":"email","providers":["email"]}'::jsonb, '{}'::jsonb,
                        now(), now(),
                        '', '', '', ''
                    )
                    ON CONFLICT (id) DO NOTHING;
                    """,
                    conn);
                auth.Parameters.AddWithValue("id", userId);
                auth.Parameters.AddWithValue("email", $"fr041-{userId:N}@test.invalid");
                await auth.ExecuteNonQueryAsync();
            }

            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "FR041 Concurrency",
                Email = $"fr041-{userId:N}@test.invalid",
                Role = "User",
                CreatedAt = ClockNow.UtcDateTime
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
                Goal = "MaintainWeight",
                PreferredMealsPerDay = 3,
                TimeZone = "UTC"
            });
            await db.SaveChangesAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await using var db = CreateContext();
            var foodLogIds = await db.FoodPhotoAnalyses
                .Where(item => _analysisIds.Contains(item.AnalysisID) && item.FoodLogID != null)
                .Select(item => item.FoodLogID!.Value)
                .ToListAsync();
            _foodLogIds.AddRange(foodLogIds);

            if (_analysisIds.Count > 0)
            {
                await db.FoodPhotoAnalysisItems
                    .Where(item => _analysisIds.Contains(item.AnalysisID))
                    .ExecuteDeleteAsync();
                await db.FoodPhotoAnalyses
                    .Where(item => _analysisIds.Contains(item.AnalysisID))
                    .ExecuteDeleteAsync();
            }

            if (_foodLogIds.Count > 0)
            {
                await db.FoodLogItems
                    .Where(item => _foodLogIds.Contains(item.FoodLogID))
                    .ExecuteDeleteAsync();
                await db.FoodLogs
                    .Where(item => _foodLogIds.Contains(item.FoodLogID))
                    .ExecuteDeleteAsync();
            }

            if (_mediaIds.Count > 0)
            {
                await db.MediaFiles
                    .Where(item => _mediaIds.Contains(item.MediaID))
                    .ExecuteDeleteAsync();
            }

            if (_userIds.Count > 0)
            {
                await db.UserProfiles
                    .Where(item => _userIds.Contains(item.UserID))
                    .ExecuteDeleteAsync();
                await db.Users
                    .Where(item => _userIds.Contains(item.UserID))
                    .ExecuteDeleteAsync();

                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();
                await using var deleteAuth = new NpgsqlCommand(
                    """
                    DELETE FROM auth.users
                    WHERE id = ANY(@ids)
                      AND email LIKE 'fr041-%@test.invalid';
                    """,
                    conn);
                deleteAuth.Parameters.AddWithValue("ids", _userIds.ToArray());
                await deleteAuth.ExecuteNonQueryAsync();
            }
        }
    }

    private sealed class OwnerNpgsqlDatabase(string connectionString) : IUserDatabase
    {
        public bool IsConfigured => true;

        public async Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(connection)
                .Options;
            var db = new ApplicationDbContext(options);
            await db.Database.UseTransactionAsync(transaction, cancellationToken);
            return UserDatabaseScope.ForNpgsql(connection, transaction, db);
        }
    }

    private sealed class FixedProvider : IFoodPhotoAnalysisProvider
    {
        public bool IsConfigured => true;

        public Task<FoodPhotoAnalysisProviderResult> AnalyzeAsync(
            FoodPhotoAnalysisProviderRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FoodPhotoAnalysisProviderResult(
                [new FoodPhotoDetectedItem("Unused", 100m, 100m, 10m, 10m, 1m)],
                IsLiveProvider: true,
                ProviderName: "Fixed"));
    }

    private sealed class RecordingStorage : IBodyPhotoStorage
    {
        public Task<BodyPhotoStorageResult> UploadAsync(
            Guid userId,
            string accessToken,
            string safeFileName,
            string contentType,
            Stream content,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Success,
                StoragePath: $"{userId:D}/{safeFileName}"));

        public Task<BodyPhotoStorageResult> DeleteAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success));

        public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            int expiresInSeconds,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Success,
                SignedUrl: $"https://example.test/{storagePath}",
                ExpiresAt: ClockNow.AddMinutes(15)));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
