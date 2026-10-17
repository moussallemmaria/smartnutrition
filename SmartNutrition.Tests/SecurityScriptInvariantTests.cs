using Xunit;

namespace SmartNutrition.Tests;

public class SecurityScriptInvariantTests
{
    [Fact]
    public void Proposed_security_script_keeps_the_trusted_role_and_photo_boundaries()
    {
        var sql = File.ReadAllText(FindScript());

        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRUNCATE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PASSWORD '", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "CREATE ROLE smartnutrition_trusted NOINHERIT LOGIN BYPASSRLS;",
            sql,
            StringComparison.Ordinal);
        Assert.True(
            sql.IndexOf("CREATE ROLE smartnutrition_trusted", StringComparison.Ordinal)
            < sql.IndexOf("\nBEGIN;", StringComparison.Ordinal));
        Assert.Contains(
            "session_user = 'smartnutrition_trusted'",
            sql,
            StringComparison.Ordinal);
        Assert.Contains("AND auth.uid() IS NULL", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "database owner connection has auth.uid() NULL",
            sql,
            StringComparison.Ordinal);
        Assert.Contains("availability_clinic_manage", sql, StringComparison.Ordinal);
        Assert.Equal(62, Count(sql, "ENABLE ROW LEVEL SECURITY"));
        Assert.DoesNotContain("ENABLE FORCE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);

        var storage = sql[sql.IndexOf("nutrition_photos_select", StringComparison.Ordinal)..];
        var storagePolicies = storage[..storage.IndexOf("Triggers and extra constraints", StringComparison.Ordinal)];
        Assert.DoesNotContain("is_admin()", storagePolicies, StringComparison.Ordinal);
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        var start = 0;
        while ((start = text.IndexOf(value, start, StringComparison.Ordinal)) >= 0)
        {
            count++;
            start += value.Length;
        }

        return count;
    }

    private static string FindScript()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "Scripts",
                "ProposedSupabaseAuthRlsAndStorage.sql");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("ProposedSupabaseAuthRlsAndStorage.sql was not found.");
    }
}
