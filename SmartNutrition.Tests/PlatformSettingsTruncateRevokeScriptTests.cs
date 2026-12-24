using System.Text.RegularExpressions;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 10 privilege patch (Scripts/ApplyPlatformSettingsTruncateRevoke.sql) and its rollback. Files only;
/// nothing is applied. Grants and TRUNCATE behaviour per role are verified in a disposable database before applying.
/// </summary>
public sealed class PlatformSettingsTruncateRevokeScriptTests
{
    private static string Read(string name) =>
        File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", name)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Code(string sql) => Regex.Replace(Regex.Replace(sql, "--[^\n]*", string.Empty), @"\s+", " ");

    private static readonly Regex Changes = new(@"\b(GRANT|REVOKE|ALTER|DROP (TABLE|POLICY|TRIGGER|FUNCTION|INDEX)|CREATE (POLICY|TRIGGER|FUNCTION|OR REPLACE)|INSERT INTO public|UPDATE public|DELETE FROM public|TRUNCATE (TABLE )?public)\b[^;]*;");

    [Fact]
    public void Apply_revokes_only_truncate_from_authenticated_on_platform_settings()
    {
        var sql = Code(Read("ApplyPlatformSettingsTruncateRevoke.sql"));

        Assert.Equal(["REVOKE TRUNCATE ON TABLE public.\"PlatformSettings\" FROM authenticated;"], Changes.Matches(sql).Select(match => match.Value));
        Assert.Single(Regex.Matches(sql, "BEGIN;"));
        Assert.Single(Regex.Matches(sql, "COMMIT;"));
        Assert.True(sql.IndexOf("preconditions not met", StringComparison.Ordinal) < sql.IndexOf("REVOKE TRUNCATE", StringComparison.Ordinal));
        foreach (var check in new[] { "'a privilege other than authenticated TRUNCATE changed; '", "'authenticated can still TRUNCATE (through another grant); '",
                     "'authenticated lost SELECT, INSERT, UPDATE or DELETE; '", "'privileges of another relation changed; '", "'PlatformSettings rows changed; '" })
        {
            Assert.Contains(check, sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Rollback_grants_truncate_back_from_the_owner_without_grant_option()
    {
        var sql = Code(Read("RollbackPlatformSettingsTruncateRevoke.sql"));

        Assert.Equal(["GRANT TRUNCATE ON TABLE public.\"PlatformSettings\" TO authenticated;"], Changes.Matches(sql).Select(match => match.Value));
        Assert.DoesNotContain("WITH GRANT OPTION", sql, StringComparison.Ordinal);
        Assert.Contains("a.grantor = c.relowner AND NOT a.is_grantable", sql, StringComparison.Ordinal);
        Assert.Contains("(run as the table owner)", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Ai_settings_write_protection_scripts_are_unchanged()
    {
        static string Hash(string name)
        {
            // Git stores LF; a Windows checkout has CRLF. Latin1 keeps every other byte as it is.
            var lf = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", name), System.Text.Encoding.Latin1).Replace("\r\n", "\n");
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.Latin1.GetBytes(lf))).ToLowerInvariant();
        }

        Assert.Equal("6eee8780e2ea7c087e768e1792b615744dbb0565dbb8bb0b2e8575940bfd7ea2", Hash("ApplyAiSettingsWriteProtection.sql"));
        Assert.Equal("8fdbcd47c792461cca6791451f3509db2981340f2885dde1ea93deabdbc62c9b", Hash("RollbackAiSettingsWriteProtection.sql"));
    }
}
