using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Assessments;
using SmartNutrition.Assistant;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using SmartNutrition.Models.Account;
using Xunit;

namespace SmartNutrition.Tests;

// FR-006 real vision provider. Uses tiny synthetic byte arrays with image signatures only:
// no real photographs, no network, no database server.
public sealed class BodyAssessmentAiFr006Tests
{
    private static readonly byte[] FrontJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02, 0x03, 0xF1];
    private static readonly byte[] SideJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x04, 0x05, 0x06, 0xF2];
    private static readonly byte[] BackPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x07, 0x08];

    private const string OkAnswer = """
        {"status":"ok","reason":null,
         "image_quality":[{"view":"Front","usable":true,"issue":null},{"view":"Side","usable":true,"issue":null},{"view":"Back","usable":true,"issue":null}],
         "body_fat_percent_range":{"low":18,"high":24},
         "body_composition_notes":"Moderate muscle definition in the arms and shoulders.",
         "visible_characteristics":["Upright posture","Even shoulder line"],
         "confidence":"medium",
         "limitations":["Loose clothing hides the waist outline."]}
        """;

    // ---------- provider: request ----------

    [Fact]
    public async Task Real_provider_sends_each_uploaded_view_with_its_own_bytes_and_asks_not_to_store()
    {
        var handler = new RecordingHandler(_ => Completion(OkAnswer));
        var provider = Provider(handler);

        await provider.AnalyzeAsync(Request(("Front", "image/jpeg", FrontJpeg), ("Side", "image/jpeg", SideJpeg), ("Back", "image/png", BackPng)), default);

        var sent = Assert.Single(handler.Bodies);
        var json = JsonNode.Parse(sent)!;
        Assert.Equal("test-vision-model", json["model"]!.GetValue<string>());
        Assert.False(json["store"]!.GetValue<bool>());
        var parts = json["messages"]![1]!["content"]!.AsArray();
        var images = parts.Where(part => part!["type"]!.GetValue<string>() == "image_url")
            .Select(part => part!["image_url"]!["url"]!.GetValue<string>())
            .ToList();
        Assert.Equal(
            [
                "data:image/jpeg;base64," + Convert.ToBase64String(FrontJpeg),
                "data:image/jpeg;base64," + Convert.ToBase64String(SideJpeg),
                "data:image/png;base64," + Convert.ToBase64String(BackPng)
            ],
            images);
        var labels = parts.Where(part => part!["type"]!.GetValue<string>() == "text")
            .Select(part => part!["text"]!.GetValue<string>())
            .ToList();
        Assert.Contains("View: Front", labels);
        Assert.Contains("View: Side", labels);
        Assert.Contains("View: Back", labels);
        Assert.Equal("Bearer", handler.Authorization?.Scheme);
        Assert.Equal("test-only-key", handler.Authorization?.Parameter);
        var system = json["messages"]![0]!["content"]!.GetValue<string>();
        Assert.Contains("never diagnose", system);
        Assert.Contains("at least 4 percentage points wide", system);
    }

    [Fact]
    public async Task Missing_views_are_named_and_photos_without_bytes_are_never_sent()
    {
        var handler = new RecordingHandler(_ => Completion(OkAnswer));
        await Provider(handler).AnalyzeAsync(Request(("Front", "image/jpeg", FrontJpeg), ("Side", "image/jpeg", [])), default);

        var json = JsonNode.Parse(Assert.Single(handler.Bodies))!;
        var parts = json["messages"]![1]!["content"]!.AsArray();
        Assert.Single(parts, part => part!["type"]!.GetValue<string>() == "image_url");
        Assert.Contains("Views not provided: Side, Back.", parts[0]!["text"]!.GetValue<string>());

        var none = new RecordingHandler(_ => Completion(OkAnswer));
        await Assert.ThrowsAsync<BodyAssessmentAnalysisNotUsableException>(
            () => Provider(none).AnalyzeAsync(Request(("Front", "image/jpeg", [])), default));
        Assert.Empty(none.Bodies);
    }

    // ---------- provider: result parsing ----------

    [Fact]
    public async Task Structured_result_is_parsed_and_the_summary_is_qualified_as_an_estimate()
    {
        var result = await Provider(new RecordingHandler(_ => Completion(OkAnswer)))
            .AnalyzeAsync(AllThreeViews(), default);

        Assert.False(result.IsSimulated);
        Assert.Equal(OpenAiCompatibleBodyAssessmentAiProvider.ProviderName, result.ProviderName);
        var estimate = Assert.IsType<BodyAssessmentEstimate>(result.Estimate);
        Assert.Equal(18, estimate.BodyFatPercentLow);
        Assert.Equal(24, estimate.BodyFatPercentHigh);
        Assert.Equal("medium", estimate.Confidence);
        Assert.Equal(["Upright posture", "Even shoulder line"], estimate.VisibleCharacteristics);
        Assert.Contains(BodyAssessmentEstimateParser.FixedLimitation, estimate.Limitations);
        Assert.Contains("Loose clothing hides the waist outline.", estimate.Limitations);
        Assert.All(estimate.ImageQuality, item => Assert.True(item.Usable));

        Assert.StartsWith("AI ESTIMATE — not a medical or laboratory measurement.", result.Summary);
        Assert.Contains("Estimated body fat: 18–24% (confidence: medium).", result.Summary);
        Assert.DoesNotContain("SIMULATED", result.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("""{"low":20,"high":21}""")] // narrower than the model was told: false precision
    [InlineData("""{"low":24,"high":18}""")] // reversed
    [InlineData("""{"low":40,"high":75}""")] // outside a plausible range
    [InlineData("""{"low":10,"high":40}""")] // too wide to be informative
    [InlineData("""{"low":22}""")] // a single number
    [InlineData("""{"low":"18","high":"24"}""")] // not numbers
    [InlineData("null")]
    public void Unsupported_body_fat_values_are_dropped_and_never_invented(string range)
    {
        var estimate = BodyAssessmentEstimateParser.Parse(
            Answer(range: range),
            ["Front", "Side", "Back"]);

        Assert.Null(estimate.BodyFatPercentLow);
        Assert.Null(estimate.BodyFatPercentHigh);
        Assert.Contains(estimate.Limitations, item => item.Contains("body-fat range", StringComparison.Ordinal));
        Assert.Contains("not estimated", BodyAssessmentEstimateParser.FormatSummary(estimate, ["Front", "Side", "Back"]));
    }

    [Fact]
    public void Medical_or_appearance_judgments_are_not_shown()
    {
        var estimate = BodyAssessmentEstimateParser.Parse(
            Answer(
                notes: "Signs consistent with obesity.",
                characteristics: """["Possible scoliosis","Attractive physique","Broad shoulders"]""",
                limitations: """["Cannot diagnose disease"]"""),
            ["Front", "Side", "Back"]);

        Assert.Null(estimate.BodyCompositionNotes);
        Assert.Equal(["Broad shoulders"], estimate.VisibleCharacteristics);
        Assert.DoesNotContain(estimate.Limitations, item => item.Contains("diagnose", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Confidence_is_low_unless_all_three_views_are_usable()
    {
        var twoViews = BodyAssessmentEstimateParser.Parse(Answer(confidence: "medium"), ["Front", "Side"]);
        Assert.Equal("low", twoViews.Confidence);
        Assert.Contains(twoViews.Limitations, item => item.StartsWith("Not assessed: Back view", StringComparison.Ordinal));

        var claimedHigh = BodyAssessmentEstimateParser.Parse(Answer(confidence: "high"), ["Front", "Side", "Back"]);
        Assert.Equal("low", claimedHigh.Confidence);

        var oneUnusable = BodyAssessmentEstimateParser.Parse(
            Answer(confidence: "medium", quality: """[{"view":"Front","usable":true},{"view":"Side","usable":false,"issue":"too dark"},{"view":"Back","usable":true}]"""),
            ["Front", "Side", "Back"]);
        Assert.Equal("low", oneUnusable.Confidence);
        Assert.Contains(oneUnusable.ImageQuality, item => item is { View: "Side", Usable: false, Issue: "too dark" });
    }

    [Fact]
    public void Refusals_and_insufficient_images_save_nothing_and_explain_why()
    {
        var refused = Assert.Throws<BodyAssessmentAnalysisNotUsableException>(
            () => BodyAssessmentEstimateParser.Parse("""{"status":"refused","reason":"cannot help"}""", ["Front"]));
        Assert.Contains("declined", refused.Message);

        var insufficient = Assert.Throws<BodyAssessmentAnalysisNotUsableException>(
            () => BodyAssessmentEstimateParser.Parse(
                """{"status":"insufficient_images","image_quality":[{"view":"Front","usable":false,"issue":"body cropped at the waist"}]}""",
                ["Front"]));
        Assert.Contains("Front: body cropped at the waist", insufficient.Message);
        Assert.Contains("No estimate was saved", insufficient.Message);

        // "ok" but every view unusable is treated as insufficient, not as an estimate.
        Assert.Throws<BodyAssessmentAnalysisNotUsableException>(
            () => BodyAssessmentEstimateParser.Parse(
                Answer(quality: """[{"view":"Front","usable":false,"issue":"blurry"}]"""),
                ["Front"]));

        // "ok" with nothing supported at all is not saved as an empty assessment.
        Assert.Throws<BodyAssessmentAnalysisNotUsableException>(
            () => BodyAssessmentEstimateParser.Parse(
                Answer(range: "null", notes: null, characteristics: "[]"),
                ["Front", "Side", "Back"]));
    }

    [Fact]
    public async Task Provider_refusal_field_is_handled_as_not_usable()
    {
        var body = JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { content = (string?)null, refusal = "I can't help with that." } } }
        });
        var provider = Provider(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));

        await Assert.ThrowsAsync<BodyAssessmentAnalysisNotUsableException>(() => provider.AnalyzeAsync(AllThreeViews(), default));
    }

    // ---------- provider: errors, timeouts, logging ----------

    [Fact]
    public async Task Provider_errors_timeouts_and_unreadable_answers_are_unavailable_and_never_log_image_data()
    {
        var logs = new ListLogger<OpenAiCompatibleBodyAssessmentAiProvider>();

        var serverError = Provider(
            new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("""{"error":{"type":"server_error","message":"boom"}}""")
            }),
            logs);
        var failed = await Assert.ThrowsAsync<BodyAssessmentAnalysisUnavailableException>(() => serverError.AnalyzeAsync(AllThreeViews(), default));
        Assert.Equal(OpenAiCompatibleBodyAssessmentAiProvider.ClientSafeProviderErrorMessage, failed.Message);

        var quota = Provider(
            new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("""{"error":{"type":"insufficient_quota","code":"insufficient_quota","message":"no credits"}}""")
            }),
            logs);
        var noCredits = await Assert.ThrowsAsync<BodyAssessmentAnalysisUnavailableException>(() => quota.AnalyzeAsync(AllThreeViews(), default));
        Assert.Contains("no remaining credits", noCredits.Message);

        var slow = Provider(new DelayHandler(TimeSpan.FromSeconds(5)), logs, timeoutSeconds: 1);
        var timedOut = await Assert.ThrowsAsync<BodyAssessmentAnalysisUnavailableException>(() => slow.AnalyzeAsync(AllThreeViews(), default));
        Assert.Equal(OpenAiCompatibleBodyAssessmentAiProvider.ClientSafeTimeoutMessage, timedOut.Message);

        var network = Provider(new RecordingHandler(_ => throw new HttpRequestException("connection refused")), logs);
        await Assert.ThrowsAsync<BodyAssessmentAnalysisUnavailableException>(() => network.AnalyzeAsync(AllThreeViews(), default));

        foreach (var content in new[] { "not json", """{"status":"maybe"}""", "" })
        {
            var unreadable = Provider(new RecordingHandler(_ => Completion(content)), logs);
            await Assert.ThrowsAsync<BodyAssessmentAnalysisUnavailableException>(() => unreadable.AnalyzeAsync(AllThreeViews(), default));
        }

        Assert.NotEmpty(logs.Messages);
        foreach (var message in logs.Messages)
        {
            Assert.DoesNotContain("base64", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Convert.ToBase64String(FrontJpeg), message, StringComparison.Ordinal);
            Assert.DoesNotContain("test-only-key", message, StringComparison.Ordinal);
            Assert.DoesNotContain("data:image", message, StringComparison.Ordinal);
        }
    }

    // ---------- configuration: simulated fallback ----------

    [Fact]
    public void Simulated_provider_is_used_unless_the_real_provider_is_enabled_and_configured()
    {
        Assert.IsType<SimulatedBodyAssessmentAiProvider>(Program.CreateBodyAssessmentAiProvider(Services(enabled: false, apiKey: "test-only-key")));
        Assert.IsType<SimulatedBodyAssessmentAiProvider>(Program.CreateBodyAssessmentAiProvider(Services(enabled: true, apiKey: null)));
        var real = Program.CreateBodyAssessmentAiProvider(Services(enabled: true, apiKey: "test-only-key"));
        Assert.IsType<OpenAiCompatibleBodyAssessmentAiProvider>(real);
        Assert.True(real.SendsPhotosToExternalProvider);
        Assert.False(new SimulatedBodyAssessmentAiProvider().SendsPhotosToExternalProvider);
    }

    // ---------- service: consent, ownership, storage ----------

    private const string V2 = BodyAssessmentConsent.CurrentVersion;

    [Fact]
    public void Consent_version_is_v3()
    {
        Assert.Equal("fr006-consent-v3", BodyAssessmentConsent.CurrentVersion);
        Assert.True(BodyAssessmentConsent.IsCurrent("fr006-consent-v3"));
        Assert.False(BodyAssessmentConsent.IsCurrent(null));
        Assert.False(BodyAssessmentConsent.IsCurrent(""));
        Assert.False(BodyAssessmentConsent.IsCurrent("fr006-consent-v1"));
        Assert.False(BodyAssessmentConsent.IsCurrent("fr006-consent-v2"));
        Assert.False(BodyAssessmentConsent.IsCurrent("FR006-CONSENT-V3"));
        Assert.False(BodyAssessmentConsent.IsCurrent(" fr006-consent-v3"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fr006-consent-v1")]
    [InlineData("fr006-consent-v2")]
    [InlineData("fr006-consent-v4")]
    public async Task Missing_or_outdated_consent_version_reads_and_sends_nothing(string? version)
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var storage = new PhotoStorage(database);
        var ai = new RecordingAi(external: true);
        var service = Service(database, storage, ai);

        var result = await service.AnalyzeAsync(
            database.UserId, database.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: version);

        Assert.Equal(BodyAssessmentOutcome.ExternalAiConsentRequired, result.Outcome);
        Assert.Contains("updated", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(storage.Downloads);
        Assert.Empty(ai.Requests);
        Assert.Null(await database.SummaryAsync());
    }

    [Fact]
    public async Task Simulated_fallback_ignores_the_consent_version()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var storage = new PhotoStorage(database);
        var service = Service(database, storage, new RecordingAi(external: false));

        var result = await service.AnalyzeAsync(database.UserId, database.AssessmentId, default, consentVersion: "old");

        Assert.Equal(BodyAssessmentOutcome.Success, result.Outcome);
        Assert.Empty(storage.Downloads);
        Assert.Null(service.DescribeProvider().ConsentVersion);
        Assert.Null(service.DescribeProvider().ProviderCountry);
    }

    [Fact]
    public async Task Declined_consent_makes_no_external_request_and_reads_no_photos()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var storage = new PhotoStorage(database);
        var ai = new RecordingAi(external: true);
        var service = Service(database, storage, ai);

        var result = await service.AnalyzeAsync(database.UserId, database.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: false);

        Assert.Equal(BodyAssessmentOutcome.ExternalAiConsentRequired, result.Outcome);
        Assert.Empty(ai.Requests);
        Assert.Empty(storage.Downloads);
        Assert.Null(await database.SummaryAsync());
        Assert.True(service.DescribeProvider().ExternalAiConsentRequired);
    }

    [Fact]
    public async Task Accepted_consent_sends_the_owners_stored_bytes_and_saves_a_real_estimate()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var storage = new PhotoStorage(database);
        var ai = new RecordingAi(external: true);
        var service = Service(database, storage, ai);

        var result = await service.AnalyzeAsync(database.UserId, database.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2);

        Assert.Equal(BodyAssessmentOutcome.Success, result.Outcome);
        var request = Assert.Single(ai.Requests);
        Assert.Equal(database.UserId, request.UserId);
        Assert.Equal(["Back", "Front", "Side"], request.Photos!.Select(photo => photo.View).Order());
        Assert.Equal(FrontJpeg, request.Photos!.Single(photo => photo.View == "Front").Bytes.ToArray());
        Assert.Equal("image/png", request.Photos!.Single(photo => photo.View == "Back").ContentType);
        Assert.All(storage.Downloads, download =>
        {
            Assert.Equal("user-jwt", download.Token);
            Assert.StartsWith(database.UserId.ToString("D") + "/", download.Path, StringComparison.Ordinal);
        });
        Assert.False(result.Value!.IsSimulated);
        Assert.Equal(18, result.Value.Estimate!.BodyFatPercentLow);
        Assert.StartsWith("AI ESTIMATE", await database.SummaryAsync());

        var latest = await service.GetLatestAsync(database.UserId, "user-jwt", default);
        Assert.False(latest.Value!.IsSimulated);
    }

    [Fact]
    public async Task Simulated_fallback_needs_no_consent_and_never_reads_photos()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var storage = new PhotoStorage(database);
        var service = Service(database, storage, new SimulatedBodyAssessmentAiProvider());

        var result = await service.AnalyzeAsync(database.UserId, database.AssessmentId, default);

        Assert.Equal(BodyAssessmentOutcome.Success, result.Outcome);
        Assert.True(result.Value!.IsSimulated);
        Assert.Null(result.Value.Estimate);
        Assert.Empty(storage.Downloads);
        Assert.False(service.DescribeProvider().ExternalAiConsentRequired);
        Assert.Equal("Simulated", service.DescribeProvider().Mode);
    }

    [Fact]
    public async Task Another_user_cannot_analyze_and_nothing_is_read_or_sent()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var storage = new PhotoStorage(database);
        var ai = new RecordingAi(external: true);
        var service = Service(database, storage, ai);

        var result = await service.AnalyzeAsync(Guid.NewGuid(), database.AssessmentId, default, accessToken: "stranger-jwt", externalAiConsent: true, consentVersion: V2);

        Assert.Equal(BodyAssessmentOutcome.NotFound, result.Outcome);
        Assert.Empty(storage.Downloads);
        Assert.Empty(ai.Requests);
    }

    [Fact]
    public async Task Missing_unreadable_or_unsuitable_photos_save_nothing()
    {
        var empty = await Fr006Database.CreateAsync();
        var emptyAi = new RecordingAi(external: true);
        var noPhotos = await Service(empty, new PhotoStorage(empty), emptyAi)
            .AnalyzeAsync(empty.UserId, empty.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2);
        Assert.Equal(BodyAssessmentOutcome.NoPhotosForAnalyze, noPhotos.Outcome);
        Assert.Empty(emptyAi.Requests);

        var unavailable = await Fr006Database.CreateWithPhotosAsync();
        var failingAi = new RecordingAi(external: true);
        var storageDown = await Service(unavailable, new PhotoStorage(unavailable) { Fail = true }, failingAi)
            .AnalyzeAsync(unavailable.UserId, unavailable.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2);
        Assert.Equal(BodyAssessmentOutcome.StorageUnavailable, storageDown.Outcome);
        Assert.Empty(failingAi.Requests);

        var corrupt = await Fr006Database.CreateWithPhotosAsync();
        var corruptAi = new RecordingAi(external: true);
        var notImage = await Service(corrupt, new PhotoStorage(corrupt) { Override = Encoding.ASCII.GetBytes("not an image") }, corruptAi)
            .AnalyzeAsync(corrupt.UserId, corrupt.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2);
        Assert.Equal(BodyAssessmentOutcome.AnalysisNotUsable, notImage.Outcome);
        Assert.Empty(corruptAi.Requests);

        var refused = await Fr006Database.CreateWithPhotosAsync();
        var refusingAi = new RecordingAi(external: true) { Throw = new BodyAssessmentAnalysisNotUsableException("The AI provider declined to assess these photos. No estimate was saved.") };
        var declined = await Service(refused, new PhotoStorage(refused), refusingAi)
            .AnalyzeAsync(refused.UserId, refused.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2);
        Assert.Equal(BodyAssessmentOutcome.AnalysisNotUsable, declined.Outcome);
        Assert.Contains("declined", declined.Message);
        Assert.Null(await refused.SummaryAsync());

        var down = await Fr006Database.CreateWithPhotosAsync();
        var downAi = new RecordingAi(external: true) { Throw = new BodyAssessmentAnalysisUnavailableException("unavailable") };
        var providerDown = await Service(down, new PhotoStorage(down), downAi)
            .AnalyzeAsync(down.UserId, down.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2);
        Assert.Equal(BodyAssessmentOutcome.AnalysisUnavailable, providerDown.Outcome);
        Assert.Null(await down.SummaryAsync());
    }

    [Fact]
    public async Task Photos_replaced_during_analysis_do_not_get_the_old_estimate()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var ai = new RecordingAi(external: true) { OnAnalyze = () => database.ReplaceFrontPhotoAsync() };
        var result = await Service(database, new PhotoStorage(database), ai)
            .AnalyzeAsync(database.UserId, database.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2);

        Assert.Equal(BodyAssessmentOutcome.PhotosChangedDuringAnalysis, result.Outcome);
        Assert.Null(await database.SummaryAsync());
    }

    [Fact]
    public async Task Supabase_download_uses_the_users_jwt_on_their_own_path_only()
    {
        var requests = new List<HttpRequestMessage>();
        var storage = new SupabaseBodyPhotoStorage(
            new RecordingHandler(request =>
            {
                requests.Add(request);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(FrontJpeg) };
            }),
            new Uri("https://project.example.test"));
        var userId = Guid.NewGuid();
        var own = MediaPathGuard.BuildOwnedPath(userId, "front.jpg");

        var ok = await storage.DownloadAsync(userId, "user-jwt", own, default);
        Assert.Equal(BodyPhotoStorageStatus.Success, ok.Status);
        Assert.Equal(FrontJpeg, ok.Content);
        var sent = Assert.Single(requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal($"/storage/v1/object/authenticated/{MediaPathGuard.BucketName}/{own}", sent.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer user-jwt", sent.Headers.GetValues("Authorization").Single());

        var foreign = MediaPathGuard.BuildOwnedPath(Guid.NewGuid(), "front.jpg");
        Assert.Equal(BodyPhotoStorageStatus.Rejected, (await storage.DownloadAsync(userId, "user-jwt", foreign, default)).Status);
        Assert.Equal(BodyPhotoStorageStatus.Rejected, (await storage.DownloadAsync(userId, "", own, default)).Status);
        Assert.Single(requests);

        var notFound = new SupabaseBodyPhotoStorage(
            new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)),
            new Uri("https://project.example.test"));
        Assert.Equal(BodyPhotoStorageStatus.Unavailable, (await notFound.DownloadAsync(userId, "user-jwt", own, default)).Status);
    }

    // ---------- FR-007 / FR-008 compatibility ----------

    [Fact]
    public async Task Real_estimates_work_with_photo_retention_and_comparison()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var storage = new PhotoStorage(database);
        var service = Service(database, storage, new RecordingAi(external: true));

        var notReady = await service.SetPhotoRetentionAsync(database.UserId, "user-jwt", database.AssessmentId, retainPhotos: true, default);
        Assert.Equal(BodyAssessmentOutcome.RetentionDecisionNotReady, notReady.Outcome);

        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, database.AssessmentId, default, accessToken: "user-jwt", externalAiConsent: true, consentVersion: V2)).Outcome);

        var earlierId = await database.AddEarlierSimulatedAssessmentAsync();
        var list = await service.ListComparableAsync(database.UserId, default);
        Assert.Equal(2, list.Value!.ComparableCount);
        Assert.Contains(list.Value.Items, item => item.BodyAssessmentId == database.AssessmentId && !item.IsSimulated);
        Assert.Contains(list.Value.Items, item => item.BodyAssessmentId == earlierId && item.IsSimulated);

        var compare = await service.CompareAsync(database.UserId, earlierId, database.AssessmentId, default);
        Assert.Equal(BodyAssessmentOutcome.Success, compare.Outcome);
        Assert.StartsWith("AI ESTIMATE", compare.Value!.Newer.EstimateSummary);

        // FR-007: deleting the photos keeps the estimate.
        var deleted = await service.SetPhotoRetentionAsync(database.UserId, "user-jwt", database.AssessmentId, retainPhotos: false, default);
        Assert.Contains(deleted.Outcome, new[] { BodyAssessmentOutcome.Success, BodyAssessmentOutcome.StorageCleanupPending });
        Assert.StartsWith("AI ESTIMATE", await database.SummaryAsync());
        Assert.Empty(await database.MediaAsync());
    }

    // ---------- controller ----------

    [Fact]
    public async Task Controller_requires_consent_in_the_request_and_reports_the_provider_mode()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var ai = new RecordingAi(external: true);
        var controller = Controller(Service(database, new PhotoStorage(database), ai), database.UserId);

        var provider = Assert.IsType<OkObjectResult>(controller.Provider());
        var mode = Assert.IsType<BodyAssessmentProviderResponse>(provider.Value);
        Assert.Equal("External", mode.Mode);
        Assert.True(mode.ExternalAiConsentRequired);
        Assert.Equal("Test Vision", mode.ProviderDisplayName);
        Assert.Equal("the United States", mode.ProviderCountry);
        Assert.Equal("fr006-consent-v3", mode.ConsentVersion);

        foreach (var body in new BodyAssessmentAnalyzeRequest?[]
                 {
                     null,
                     new() { ExternalAiConsent = false },
                     new() { ExternalAiConsent = false, ConsentVersion = V2 },
                     new() { ExternalAiConsent = true },
                     new() { ExternalAiConsent = true, ConsentVersion = "fr006-consent-v2" }
                 })
        {
            var refused = Assert.IsType<ObjectResult>(await controller.Analyze(database.AssessmentId, body, default));
            Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        }

        Assert.Empty(ai.Requests);

        var ok = Assert.IsType<OkObjectResult>(
            await controller.Analyze(database.AssessmentId, new BodyAssessmentAnalyzeRequest { ExternalAiConsent = true, ConsentVersion = V2 }, default));
        Assert.False(Assert.IsType<BodyAssessmentAnalyzeResponse>(ok.Value).IsSimulated);
        Assert.Single(ai.Requests);
    }

    [Fact]
    public async Task Controller_maps_unusable_and_unavailable_results_without_saving()
    {
        var database = await Fr006Database.CreateWithPhotosAsync();
        var notUsable = Controller(
            Service(database, new PhotoStorage(database), new RecordingAi(external: true) { Throw = new BodyAssessmentAnalysisNotUsableException("bad photos") }),
            database.UserId);
        var unprocessable = Assert.IsType<ObjectResult>(
            await notUsable.Analyze(database.AssessmentId, new BodyAssessmentAnalyzeRequest { ExternalAiConsent = true, ConsentVersion = V2 }, default));
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, unprocessable.StatusCode);
        Assert.Equal("bad photos", Assert.IsType<ProblemDetails>(unprocessable.Value).Title);

        var unavailable = Controller(
            Service(database, new PhotoStorage(database), new RecordingAi(external: true) { Throw = new BodyAssessmentAnalysisUnavailableException("try later") }),
            database.UserId);
        var down = Assert.IsType<ObjectResult>(
            await unavailable.Analyze(database.AssessmentId, new BodyAssessmentAnalyzeRequest { ExternalAiConsent = true, ConsentVersion = V2 }, default));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, down.StatusCode);
        Assert.Null(await database.SummaryAsync());
    }

    // ---------- helpers ----------

    private static BodyAssessmentAiRequest AllThreeViews() =>
        Request(("Front", "image/jpeg", FrontJpeg), ("Side", "image/jpeg", SideJpeg), ("Back", "image/png", BackPng));

    private static BodyAssessmentAiRequest Request(params (string View, string Type, byte[] Bytes)[] photos) =>
        new(Guid.NewGuid(), Guid.NewGuid(), photos.Select(photo => photo.View).ToList(),
            photos.Select(photo => new BodyAssessmentPhoto(photo.View, photo.Type, photo.Bytes)).ToList());

    private static OpenAiCompatibleBodyAssessmentAiProvider Provider(
        HttpMessageHandler handler,
        ILogger<OpenAiCompatibleBodyAssessmentAiProvider>? logger = null,
        int timeoutSeconds = 30) =>
        new(new HandlerFactory(handler), "https://vision.example.test/v1/chat/completions", "test-only-key",
            "test-vision-model", timeoutSeconds, logger ?? NullLogger<OpenAiCompatibleBodyAssessmentAiProvider>.Instance);

    private static string Answer(
        string range = """{"low":18,"high":24}""",
        string? notes = "Moderate muscle definition.",
        string characteristics = """["Upright posture"]""",
        string limitations = "[]",
        string confidence = "medium",
        string? quality = null)
    {
        quality ??= """[{"view":"Front","usable":true},{"view":"Side","usable":true},{"view":"Back","usable":true}]""";
        var notesJson = notes is null ? "null" : JsonSerializer.Serialize(notes);
        return $$"""
            {"status":"ok","image_quality":{{quality}},"body_fat_percent_range":{{range}},
             "body_composition_notes":{{notesJson}},"visible_characteristics":{{characteristics}},
             "confidence":"{{confidence}}","limitations":{{limitations}}}
            """;
    }

    private static HttpResponseMessage Completion(string content) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } }),
                Encoding.UTF8,
                "application/json")
        };

    private static IServiceProvider Services(bool enabled, string? apiKey)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient();
        services.Configure<BodyAssessmentAnalysisOptions>(options => options.Enabled = enabled);
        services.Configure<FoodPhotoAnalysisOptions>(options =>
        {
            options.Endpoint = "https://vision.example.test/v1/chat/completions";
            options.ApiKey = apiKey;
            options.Model = "test-vision-model";
        });
        services.Configure<NutritionAssistantOptions>(_ => { });
        return services.BuildServiceProvider();
    }

    private static BodyAssessmentService Service(Fr006Database database, IBodyPhotoStorage storage, IBodyAssessmentAiProvider ai) =>
        new(database, storage, ai, TimeProvider.System, NullLogger<BodyAssessmentService>.Instance,
            Options.Create(new BodyAssessmentAnalysisOptions { ProviderDisplayName = "Test Vision" }));

    private static BodyAssessmentController Controller(BodyAssessmentService service, Guid userId)
    {
        var identity = new ClaimsIdentity([new Claim("sub", userId.ToString("D"))], SupabaseAccessTokenValidator.AuthenticationType);
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        context.Request.Headers.Authorization = "Bearer user-jwt";
        return new BodyAssessmentController(service, NullLogger<BodyAssessmentController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private sealed class RecordingAi(bool external) : IBodyAssessmentAiProvider
    {
        public List<BodyAssessmentAiRequest> Requests { get; } = [];
        public Exception? Throw { get; init; }
        public Func<Task>? OnAnalyze { get; init; }
        public bool SendsPhotosToExternalProvider => external;

        public async Task<BodyAssessmentAiResult> AnalyzeAsync(BodyAssessmentAiRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (OnAnalyze is not null)
            {
                await OnAnalyze();
            }

            if (Throw is not null)
            {
                throw Throw;
            }

            var estimate = BodyAssessmentEstimateParser.Parse(OkAnswer, request.UploadedViews);
            return new BodyAssessmentAiResult(BodyAssessmentEstimateParser.FormatSummary(estimate, request.UploadedViews), IsSimulated: false)
            {
                Estimate = estimate,
                ProviderName = "Recording"
            };
        }
    }

    private sealed class PhotoStorage(Fr006Database database) : IBodyPhotoStorage
    {
        public List<(string Token, string Path)> Downloads { get; } = [];
        public bool Fail { get; init; }
        public byte[]? Override { get; init; }

        public Task<BodyPhotoDownloadResult> DownloadAsync(Guid userId, string accessToken, string storagePath, CancellationToken cancellationToken)
        {
            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            Downloads.Add((accessToken, storagePath));
            if (Fail)
            {
                return Task.FromResult(new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "storage_download_failed"));
            }

            return Task.FromResult(new BodyPhotoDownloadResult(
                BodyPhotoStorageStatus.Success,
                Content: Override ?? database.BytesFor(storagePath)));
        }

        public Task<BodyPhotoStorageResult> UploadAsync(Guid userId, string accessToken, string safeFileName, string contentType, Stream content, CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, MediaPathGuard.BuildOwnedPath(userId, safeFileName)));

        public Task<BodyPhotoStorageResult> DeleteAsync(Guid userId, string accessToken, string storagePath, CancellationToken cancellationToken)
        {
            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            return Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, storagePath));
        }

        public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(Guid userId, string accessToken, string storagePath, int expiresInSeconds, CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoSignedUrlResult(BodyPhotoStorageStatus.Success, "https://example.test/signed", DateTimeOffset.UtcNow.AddMinutes(5)));
    }

    private sealed class Fr006Database : IUserDatabase
    {
        private readonly string _name = "fr006-" + Guid.NewGuid().ToString("N");
        private readonly Dictionary<string, byte[]> _bytes = new(StringComparer.Ordinal);

        public bool IsConfigured => true;
        public Guid UserId { get; } = Guid.NewGuid();
        public Guid AssessmentId { get; } = Guid.NewGuid();

        public static async Task<Fr006Database> CreateAsync()
        {
            var database = new Fr006Database();
            await using var db = database.Context();
            db.Users.Add(new User { UserID = database.UserId, FullName = "FR-006 Tester", Email = "fr006@example.test", Role = "User", CreatedAt = DateTime.UtcNow });
            db.BodyAssessments.Add(new BodyAssessment { BodyAssessmentID = database.AssessmentId, UserID = database.UserId, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return database;
        }

        public static async Task<Fr006Database> CreateWithPhotosAsync()
        {
            var database = await CreateAsync();
            await database.AddPhotoAsync("Front", FrontJpeg);
            await database.AddPhotoAsync("Side", SideJpeg);
            await database.AddPhotoAsync("Back", BackPng);
            return database;
        }

        public byte[] BytesFor(string path) => _bytes[path];

        public async Task AddPhotoAsync(string view, byte[] bytes)
        {
            var path = MediaPathGuard.BuildOwnedPath(UserId, $"{view.ToLowerInvariant()}-{Guid.NewGuid():N}.img");
            _bytes[path] = bytes;
            await using var db = Context();
            db.MediaFiles.Add(new MediaFile
            {
                MediaID = Guid.NewGuid(),
                UserID = UserId,
                BodyAssessmentID = AssessmentId,
                StoragePath = path,
                MediaType = "BodyPhoto",
                BodyView = view,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        public async Task ReplaceFrontPhotoAsync()
        {
            await using (var db = Context())
            {
                db.MediaFiles.RemoveRange(db.MediaFiles.Where(file => file.BodyView == "Front"));
                await db.SaveChangesAsync();
            }

            await AddPhotoAsync("Front", FrontJpeg);
        }

        public async Task<Guid> AddEarlierSimulatedAssessmentAsync()
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.BodyAssessments.Add(new BodyAssessment
            {
                BodyAssessmentID = id,
                UserID = UserId,
                CreatedAt = DateTime.UtcNow.AddDays(-30),
                EstimateSummary = "SIMULATED DEMONSTRATION — earlier."
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<string?> SummaryAsync()
        {
            await using var db = Context();
            return (await db.BodyAssessments.AsNoTracking().SingleAsync(item => item.BodyAssessmentID == AssessmentId)).EstimateSummary;
        }

        public async Task<List<MediaFile>> MediaAsync()
        {
            await using var db = Context();
            return await db.MediaFiles.AsNoTracking().Where(file => file.BodyAssessmentID == AssessmentId).ToListAsync();
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        private ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }

    private sealed class HandlerFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public System.Net.Http.Headers.AuthenticationHeaderValue? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization;
            if (request.Content is not null)
            {
                Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            }

            return respond(request);
        }
    }

    private sealed class DelayHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return Completion(OkAnswer);
        }
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
    }
}
