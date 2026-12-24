using System.Text.RegularExpressions;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 10 database patch (Scripts/ApplyAiSettingsWriteProtection.sql) and its rollback: AI settings keys are
/// written only by the audited backend. Files only; nothing is applied. Row-level security behaviour for every role and
/// operation, the audited service path and the rollback are verified in a disposable database before applying.
/// </summary>
public sealed class AiSettingsWriteProtectionScriptTests
{
    private const string AiKey = "starts_with(lower(\"SettingKey\"), 'ai.assistant.') OR starts_with(lower(\"SettingKey\"), 'ai.food_photo.')";

    private static string Read(string name) =>
        File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", name)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Code(string sql) => Regex.Replace(sql, "--[^\n]*", string.Empty);

    private static string Squash(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    [Fact]
    public void Apply_adds_three_restrictive_write_policies_and_touches_nothing_else()
    {
        var sql = Squash(Code(Read("ApplyAiSettingsWriteProtection.sql")));

        Assert.Equal(3, Regex.Matches(sql, @"\bCREATE POLICY\b").Count);
        Assert.Contains($"CREATE POLICY settings_ai_keys_no_client_insert ON public.\"PlatformSettings\" AS RESTRICTIVE FOR INSERT TO PUBLIC WITH CHECK (NOT ({AiKey}));", sql, StringComparison.Ordinal);
        Assert.Contains($"CREATE POLICY settings_ai_keys_no_client_update ON public.\"PlatformSettings\" AS RESTRICTIVE FOR UPDATE TO PUBLIC USING (NOT ({AiKey})) WITH CHECK (NOT ({AiKey}));", sql, StringComparison.Ordinal);
        Assert.Contains($"CREATE POLICY settings_ai_keys_no_client_delete ON public.\"PlatformSettings\" AS RESTRICTIVE FOR DELETE TO PUBLIC USING (NOT ({AiKey}));", sql, StringComparison.Ordinal);
        // Nothing permissive is added, settings_admin is never dropped or altered, and no privilege or row changes.
        Assert.DoesNotContain("AS PERMISSIVE", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(DROP\s+(TABLE|FUNCTION|TRIGGER|INDEX|COLUMN|POLICY|CONSTRAINT)|ALTER POLICY|GRANT|FORCE ROW LEVEL SECURITY|DISABLE ROW LEVEL SECURITY|INSERT INTO public|UPDATE public|DELETE FROM public|TRUNCATE\s+(TABLE\s+)?public)\b"), sql);
        Assert.Equal(["REVOKE ALL ON FUNCTION public.protect_ai_platform_settings_truncate() FROM PUBLIC;", "REVOKE ALL ON FUNCTION public.protect_ai_platform_settings_truncate() FROM %I"],
            Regex.Matches(sql, @"REVOKE [^;']*(;|%I)").Select(match => match.Value));
        Assert.Single(Regex.Matches(sql, @"\bALTER TABLE\b"));
        Assert.Contains("ALTER TABLE public.\"PlatformSettings\" ENABLE ALWAYS TRIGGER platform_settings_ai_no_truncate;", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_checks_first_and_verifies_after_in_one_transaction()
    {
        var sql = Code(Read("ApplyAiSettingsWriteProtection.sql"));
        var firstChange = sql.IndexOf("CREATE POLICY", StringComparison.Ordinal);

        Assert.Single(Regex.Matches(sql, "BEGIN;"));
        Assert.Single(Regex.Matches(sql, "COMMIT;"));
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < firstChange);
        Assert.True(sql.IndexOf("preconditions not met", StringComparison.Ordinal) < firstChange);
        Assert.True(sql.IndexOf("CREATE TEMP TABLE fr077_10_before", StringComparison.Ordinal) < firstChange);
        // Any policy other than settings_admin and the three above stops the script: its interaction is unreviewed.
        Assert.Contains("unreviewed policies on PlatformSettings", sql, StringComparison.Ordinal);
        Assert.Contains("smartnutrition_trusted must have BYPASSRLS", sql, StringComparison.Ordinal);
        foreach (var check in new[] { "'PlatformSettings rows changed; '", "'audit entries changed; '", "'PlatformSettings privileges changed; '",
                     "'another function changed; '", "'audit log triggers changed; '", "row-level security (must stay enabled, not forced)",
                     "policy set (settings_admin unchanged plus the three restrictive policies)" })
        {
            Assert.Contains(check, sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Truncate_guard_uses_the_same_key_rule_and_is_not_client_executable()
    {
        var sql = Squash(Code(Read("ApplyAiSettingsWriteProtection.sql")));
        var start = sql.IndexOf("CREATE OR REPLACE FUNCTION public.protect_ai_platform_settings_truncate()", StringComparison.Ordinal);
        var function = sql[start..sql.IndexOf("$$;", start, StringComparison.Ordinal)];

        Assert.Contains("SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp", function, StringComparison.Ordinal);
        Assert.Contains("starts_with(lower(setting.\"SettingKey\"), 'ai.assistant.') OR starts_with(lower(setting.\"SettingKey\"), 'ai.food_photo.')", function, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'ai_settings_require_audited_backend'", function, StringComparison.Ordinal);
        Assert.Contains("BEFORE TRUNCATE ON public.\"PlatformSettings\" FOR EACH STATEMENT EXECUTE FUNCTION public.protect_ai_platform_settings_truncate();", sql, StringComparison.Ordinal);
        Assert.Contains("'anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Rollback_removes_exactly_the_protection_and_keeps_settings_admin()
    {
        var sql = Squash(Code(Read("RollbackAiSettingsWriteProtection.sql")));

        Assert.Equal(
            [
                "DROP TRIGGER IF EXISTS platform_settings_ai_no_truncate ON public.\"PlatformSettings\";",
                "DROP FUNCTION IF EXISTS public.protect_ai_platform_settings_truncate();",
                "DROP POLICY IF EXISTS settings_ai_keys_no_client_insert ON public.\"PlatformSettings\";",
                "DROP POLICY IF EXISTS settings_ai_keys_no_client_update ON public.\"PlatformSettings\";",
                "DROP POLICY IF EXISTS settings_ai_keys_no_client_delete ON public.\"PlatformSettings\";",
            ],
            Regex.Matches(sql, @"DROP (TRIGGER|FUNCTION|POLICY) [^;]*;").Select(match => match.Value));
        Assert.DoesNotMatch(new Regex(@"\b(CREATE|ALTER POLICY|ALTER TABLE|GRANT|REVOKE|INSERT INTO public|UPDATE public|DELETE FROM public|TRUNCATE\s+(TABLE\s+)?public)\b"),
            sql.Replace("CREATE TEMP TABLE fr077_10_rollback_before", string.Empty, StringComparison.Ordinal));
        Assert.Contains("IS DISTINCT FROM 'settings_admin'", sql, StringComparison.Ordinal);
        Assert.Contains("api_sessions > 0", sql, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(sql, "BEGIN;"));
        Assert.Single(Regex.Matches(sql, "COMMIT;"));
    }

    [Theory]
    [InlineData("ai.assistant.enabled", true)]
    [InlineData("ai.assistant.model", true)]
    [InlineData("ai.food_photo.timeout_seconds", true)]
    [InlineData("AI.Food_Photo.model", true)]
    [InlineData("ai.assistant_note.synthetic", false)]
    [InlineData("ai.food_photo_note.synthetic", false)]
    [InlineData("ai.assistant", false)]
    [InlineData("platform.fee.percent", false)]
    public void Key_rule_covers_every_key_the_service_writes(string key, bool protectedKey)
    {
        // Mirrors the SQL rule (starts_with on the lower-case key) for the keys AdminAiSettingsService writes.
        var lower = key.ToLowerInvariant();
        Assert.Equal(protectedKey, lower.StartsWith("ai.assistant.", StringComparison.Ordinal) || lower.StartsWith("ai.food_photo.", StringComparison.Ordinal));
        foreach (var feature in SmartNutrition.Admin.AiFeatures.All)
        {
            foreach (var name in new[] { "enabled", "model", "timeout_seconds" })
            {
                var written = $"{SmartNutrition.Admin.AiFeatures.KeyPrefix(feature)}.{name}";
                Assert.True(written.StartsWith("ai.assistant.", StringComparison.Ordinal) || written.StartsWith("ai.food_photo.", StringComparison.Ordinal), written);
            }
        }
    }

    [Fact]
    public void Earlier_scripts_are_unchanged()
    {
        static string Hash(string name)
        {
            // Git stores LF; a Windows checkout has CRLF. Latin1 keeps every other byte as it is.
            var lf = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", name), System.Text.Encoding.Latin1).Replace("\r\n", "\n");
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.Latin1.GetBytes(lf))).ToLowerInvariant();
        }

        Assert.Equal("7d8b9f0842bddde030161c0261b8c86846efdce27757a9c8a81b55a4578c9b7a", Hash("ApplyAdminAuditLog.sql"));
        Assert.Equal("dcd131204bc5296aae36bd1b9a8b015087a288b68a6a4bc6981d23fc4ee32ba1", Hash("ApplyUserAccountSuspension.sql"));
    }
}
