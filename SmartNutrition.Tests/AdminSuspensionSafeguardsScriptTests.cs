using System.Text.RegularExpressions;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 6A database patch (Scripts/ApplyAdminSuspensionSafeguards.sql) and its rollback. Files only; nothing
/// is applied. Behaviour (including two concurrent suspensions) is verified in a disposable database before applying.
/// </summary>
public sealed class AdminSuspensionSafeguardsScriptTests
{
    private static string Read(string name) =>
        File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", name)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Code(string sql) => Regex.Replace(sql, "--[^\n]*", string.Empty);

    private static string Squash(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Function(string sql)
    {
        var start = sql.IndexOf("CREATE OR REPLACE FUNCTION public.protect_user_account_status()", StringComparison.Ordinal);
        return sql[start..(sql.IndexOf("$$;", start, StringComparison.Ordinal) + 3)];
    }

    [Fact]
    public void Patch_replaces_only_the_protection_function()
    {
        var sql = Code(Read("ApplyAdminSuspensionSafeguards.sql"));

        Assert.Equal(1, Regex.Matches(sql, @"\bCREATE\b").Count - Regex.Matches(sql, @"CREATE TEMP TABLE").Count);
        Assert.DoesNotMatch(new Regex(@"\b(ALTER TABLE|DROP\s+(TABLE|FUNCTION|TRIGGER|INDEX|COLUMN|POLICY|CONSTRAINT)|TRIGGER\s+\w+\s+ON|GRANT|REVOKE|POLICY|INSERT INTO public|UPDATE public|DELETE FROM)\b"), sql);
        Assert.Equal(1, Regex.Matches(sql, "BEGIN;").Count);
        Assert.Equal(1, Regex.Matches(sql, "COMMIT;").Count);
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("CREATE OR REPLACE FUNCTION", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("preconditions not met", StringComparison.Ordinal) < sql.IndexOf("CREATE OR REPLACE FUNCTION", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("CREATE TEMP TABLE fr077_6a_before", StringComparison.Ordinal) < sql.IndexOf("CREATE OR REPLACE FUNCTION", StringComparison.Ordinal));
        foreach (var check in new[] { "'Users rows changed; '", "'audit entries changed; '", "'another protection function changed; '",
                     "'Users privileges changed; '", "'triggers changed; '", "'Users policies changed; '", "(must stay ENABLE ALWAYS)" })
        {
            Assert.Contains(check, sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void New_body_is_the_part5_body_plus_the_two_rules()
    {
        var part5 = Function(Read("ApplyUserAccountSuspension.sql"));
        var patched = Function(Read("ApplyAdminSuspensionSafeguards.sql"));
        var body = Squash(Code(patched));

        // Every Part 5 refusal is kept.
        foreach (var code in new[] { "account_must_start_active", "account_status_requires_trusted_backend",
                     "account_status_requires_system_administrator", "account_status_change_must_preserve_role", "account_suspension_is_fixed" })
        {
            Assert.Contains($"RAISE EXCEPTION '{code}'", body, StringComparison.Ordinal);
        }

        // The actor must be an active Admin; self-suspension and the last active Admin are refused, in that order.
        Assert.Contains("account.\"UserID\" = actor AND account.\"Role\" = 'Admin' AND account.\"AccountStatus\" = 'Active'", body, StringComparison.Ordinal);
        string[] order =
        [
            "RAISE EXCEPTION 'account_suspension_is_fixed'",
            "IF NEW.\"UserID\" = actor THEN RAISE EXCEPTION 'account_cannot_suspend_self'",
            "IF OLD.\"Role\" = 'Admin' THEN PERFORM pg_advisory_xact_lock(770601);",
            "AND admin_account.\"UserID\" <> NEW.\"UserID\" FOR UPDATE ) AS locked_admins;",
            "IF other_active_admins = 0 THEN RAISE EXCEPTION 'account_last_active_admin'",
            "NEW.\"SuspendedAt\" := now(); NEW.\"SuspendedByUserID\" := actor;",
            "NEW.\"SuspendedAt\" := NULL; NEW.\"SuspendedByUserID\" := NULL;",
        ];
        var positions = order.Select(item => body.IndexOf(item, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order(), positions);
        // Same header (security definer, fixed search_path) as Part 5.
        Assert.Equal(part5[..part5.IndexOf("DECLARE", StringComparison.Ordinal)], patched[..patched.IndexOf("DECLARE", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Rollback_restores_the_exact_part5_body()
    {
        var rollback = Read("RollbackAdminSuspensionSafeguards.sql");

        Assert.Equal(Function(Read("ApplyUserAccountSuspension.sql")), Function(rollback));
        Assert.Contains("position('account_cannot_suspend_self' IN body) > 0", rollback, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(ALTER TABLE|DROP\s+(TABLE|FUNCTION|TRIGGER|INDEX|COLUMN|POLICY|CONSTRAINT)|GRANT|REVOKE|INSERT INTO public|UPDATE public|DELETE FROM)\b"), Code(rollback));
        Assert.Contains("api_sessions > 0", rollback, StringComparison.Ordinal);
    }

    [Fact]
    public void Part5_scripts_are_unchanged()
    {
        static string Hash(string name)
        {
            // Git stores LF; a Windows checkout has CRLF. Latin1 keeps every other byte as it is.
            var lf = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Scripts", name), System.Text.Encoding.Latin1).Replace("\r\n", "\n");
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.Latin1.GetBytes(lf))).ToLowerInvariant();
        }

        Assert.Equal("dcd131204bc5296aae36bd1b9a8b015087a288b68a6a4bc6981d23fc4ee32ba1", Hash("ApplyUserAccountSuspension.sql"));
        Assert.Equal("a1e860f00c21d86e247cf68cdee528fc1878c46aa1b9a79a32fadcd30330917f", Hash("RollbackUserAccountSuspension.sql"));
        Assert.Equal("7d8b9f0842bddde030161c0261b8c86846efdce27757a9c8a81b55a4578c9b7a", Hash("ApplyAdminAuditLog.sql"));
    }
}
