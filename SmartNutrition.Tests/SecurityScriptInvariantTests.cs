using Xunit;

namespace SmartNutrition.Tests;

public class SecurityScriptInvariantTests
{
    private const string MealSwapAclBlockMarker = "DO $meal_swap_acl$";
    private const string GrantApiExecute =
        "GRANT EXECUTE ON FUNCTION public.enforce_meal_swap() TO smartnutrition_api;";
    private const string GrantTrustedExecute =
        "GRANT EXECUTE ON FUNCTION public.enforce_meal_swap() TO smartnutrition_trusted;";
    private const string RequireApiRole =
        "smartnutrition_api must exist before granting execute on enforce_meal_swap";

    [Fact]
    public void Proposed_security_script_keeps_the_trusted_role_and_photo_boundaries()
    {
        var sql = File.ReadAllText(FindScript("ProposedSupabaseAuthRlsAndStorage.sql"));

        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        // No TRUNCATE command (which would empty tables). NFR-004 (2026-12-23): the only TRUNCATE text allowed is the
        // owner-approved removal of the privilege from the client roles, and both statements must be present.
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"(^|;)\s*TRUNCATE\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline), sql);
        Assert.Contains("REVOKE TRUNCATE ON ALL TABLES IN SCHEMA public FROM anon, authenticated;", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public REVOKE TRUNCATE ON TABLES FROM anon, authenticated;", sql, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(sql, @"^[^-\r\n]*TRUNCATE", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline).Count);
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
        // is_trusted_backend must only be true when the caller is the trusted backend
        // and there is no authenticated JWT context.
        // Older versions checked auth.uid() IS NULL; newer versions avoid requiring
        // USAGE on schema auth in the trusted login by using request.jwt.claim.sub.
        Assert.True(
            sql.Contains("AND auth.uid() IS NULL", StringComparison.Ordinal)
            || sql.Contains("request.jwt.claim.sub", StringComparison.Ordinal),
            "Expected is_trusted_backend to guard on a missing auth/JWT subject.");
        Assert.DoesNotContain(
            "database owner connection has auth.uid() NULL",
            sql,
            StringComparison.Ordinal);
        Assert.Contains("availability_clinic_manage", sql, StringComparison.Ordinal);
        // 65 application tables at pinned TargetMigration (includes MealCuisines / MealDietaryPreferences).
        Assert.Equal(65, Count(sql, "ENABLE ROW LEVEL SECURITY"));
        Assert.DoesNotContain("ENABLE FORCE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);
        AssertMealCatalogLinkTableRls(sql);

        var storage = sql[sql.IndexOf("nutrition_photos_select", StringComparison.Ordinal)..];
        var storagePolicies = storage[..storage.IndexOf("Triggers and extra constraints", StringComparison.Ordinal)];
        Assert.DoesNotContain("is_admin()", storagePolicies, StringComparison.Ordinal);

        // FR-016 / FR-017 / FR-020 / FR-021 durable free-swap backstop.
        Assert.Contains("CREATE OR REPLACE FUNCTION public.enforce_meal_swap()", sql, StringComparison.Ordinal);
        Assert.Contains("meal_changes_enforce_swap", sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'free_swap_limit'", sql, StringComparison.Ordinal);
        Assert.Contains("MultipleMealSwaps", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Meal_swap_quota_trigger_script_matches_the_proposed_enforcement()
    {
        var companion = File.ReadAllText(FindScript("ApplyMealSwapQuotaTrigger.sql"));
        var proposed = File.ReadAllText(FindScript("ProposedSupabaseAuthRlsAndStorage.sql"));

        Assert.Contains("Do not run against the shared", companion, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CREATE OR REPLACE FUNCTION public.enforce_meal_swap()", companion, StringComparison.Ordinal);
        Assert.Contains("meal_changes_enforce_swap", companion, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'free_swap_limit'", companion, StringComparison.Ordinal);
        Assert.Contains("MultipleMealSwaps", companion, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", companion, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", companion, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRUNCATE", companion, StringComparison.OrdinalIgnoreCase);

        // Timezone fallback must match MealPlanService.FindZone (UTC), not Asia/Beirut.
        Assert.Contains("zone := 'UTC';", companion, StringComparison.Ordinal);
        Assert.DoesNotContain("zone := 'Asia/Beirut';", companion, StringComparison.Ordinal);
        Assert.Contains("zone := 'UTC';", proposed, StringComparison.Ordinal);
        Assert.DoesNotContain("zone := 'Asia/Beirut';", proposed, StringComparison.Ordinal);

        AssertMealSwapExecuteAcl(companion);
        AssertMealSwapExecuteAcl(proposed);
        Assert.Contains("UserConnection login: smartnutrition_api", companion, StringComparison.Ordinal);

        // Companion must stay aligned with the proposed script's function body markers.
        Assert.Contains("CREATE OR REPLACE FUNCTION public.enforce_meal_swap()", proposed, StringComparison.Ordinal);
        Assert.Contains("meal_changes_enforce_swap", proposed, StringComparison.Ordinal);
    }

    [Fact]
    public void Enforce_meal_swap_execute_is_api_only_in_both_scripts()
    {
        var companion = File.ReadAllText(FindScript("ApplyMealSwapQuotaTrigger.sql"));
        var proposed = File.ReadAllText(FindScript("ProposedSupabaseAuthRlsAndStorage.sql"));

        AssertMealSwapExecuteAcl(companion);
        AssertMealSwapExecuteAcl(proposed);

        // Applying either script last must not re-grant the obsolete trusted role.
        Assert.Equal(1, Count(companion, GrantApiExecute));
        Assert.Equal(1, Count(proposed, GrantApiExecute));
        Assert.Equal(0, Count(companion, GrantTrustedExecute));
        Assert.Equal(0, Count(proposed, GrantTrustedExecute));
    }

    [Fact]
    public void Proposed_security_script_covers_meal_catalog_link_tables()
    {
        var sql = File.ReadAllText(FindScript("ProposedSupabaseAuthRlsAndStorage.sql"));
        AssertMealCatalogLinkTableRls(sql);
        Assert.Contains("20261114105432_AddMealCatalogSeed", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE ROLE smartnutrition_api", sql, StringComparison.Ordinal);
        Assert.Contains(
            "CREATE ROLE smartnutrition_trusted NOINHERIT LOGIN BYPASSRLS;",
            sql,
            StringComparison.Ordinal);
    }

    private static void AssertMealCatalogLinkTableRls(string sql)
    {
        Assert.Contains(
            "ALTER TABLE public.\"MealCuisines\" ENABLE ROW LEVEL SECURITY;",
            sql,
            StringComparison.Ordinal);
        Assert.Contains(
            "ALTER TABLE public.\"MealDietaryPreferences\" ENABLE ROW LEVEL SECURITY;",
            sql,
            StringComparison.Ordinal);

        Assert.Contains("CREATE POLICY meal_cuisines_read ON public.\"MealCuisines\"", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE POLICY meal_cuisines_admin ON public.\"MealCuisines\"", sql, StringComparison.Ordinal);
        Assert.Contains(
            "CREATE POLICY meal_dietary_preferences_read ON public.\"MealDietaryPreferences\"",
            sql,
            StringComparison.Ordinal);
        Assert.Contains(
            "CREATE POLICY meal_dietary_preferences_admin ON public.\"MealDietaryPreferences\"",
            sql,
            StringComparison.Ordinal);

        Assert.Equal(1, Count(sql, "CREATE POLICY meal_cuisines_read ON public.\"MealCuisines\""));
        Assert.Equal(1, Count(sql, "CREATE POLICY meal_cuisines_admin ON public.\"MealCuisines\""));
        Assert.Equal(
            1,
            Count(sql, "CREATE POLICY meal_dietary_preferences_read ON public.\"MealDietaryPreferences\""));
        Assert.Equal(
            1,
            Count(sql, "CREATE POLICY meal_dietary_preferences_admin ON public.\"MealDietaryPreferences\""));

        var cuisinesAdmin = SlicePolicy(sql, "meal_cuisines_admin", "meal_dietary_preferences_read");
        Assert.Contains("FOR ALL TO authenticated", cuisinesAdmin, StringComparison.Ordinal);
        Assert.Contains("USING (public.is_admin())", cuisinesAdmin, StringComparison.Ordinal);
        Assert.Contains("WITH CHECK (public.is_admin())", cuisinesAdmin, StringComparison.Ordinal);

        var preferencesAdmin = SlicePolicy(
            sql,
            "meal_dietary_preferences_admin",
            "restaurants_read");
        Assert.Contains("FOR ALL TO authenticated", preferencesAdmin, StringComparison.Ordinal);
        Assert.Contains("USING (public.is_admin())", preferencesAdmin, StringComparison.Ordinal);
        Assert.Contains("WITH CHECK (public.is_admin())", preferencesAdmin, StringComparison.Ordinal);

        var cuisinesRead = SlicePolicy(sql, "meal_cuisines_read", "meal_cuisines_admin");
        Assert.Contains("FOR SELECT TO authenticated USING (true)", cuisinesRead, StringComparison.Ordinal);

        var preferencesRead = SlicePolicy(
            sql,
            "meal_dietary_preferences_read",
            "meal_dietary_preferences_admin");
        Assert.Contains(
            "FOR SELECT TO authenticated USING (true)",
            preferencesRead,
            StringComparison.Ordinal);
    }

    private static string SlicePolicy(string sql, string policyName, string nextMarker)
    {
        var startToken = $"CREATE POLICY {policyName} ON public.";
        var start = sql.IndexOf(startToken, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing policy {policyName}.");
        var end = sql.IndexOf($"CREATE POLICY {nextMarker} ON public.", start, StringComparison.Ordinal);
        Assert.True(end > start, $"Missing end marker {nextMarker} after {policyName}.");
        return sql[start..end];
    }

    private static void AssertMealSwapExecuteAcl(string sql)
    {
        Assert.Contains(MealSwapAclBlockMarker, sql, StringComparison.Ordinal);
        Assert.Contains(
            "REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM PUBLIC;",
            sql,
            StringComparison.Ordinal);
        Assert.Contains(
            "REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM anon;",
            sql,
            StringComparison.Ordinal);
        Assert.Contains(
            "REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM authenticated;",
            sql,
            StringComparison.Ordinal);
        Assert.Contains(
            "REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM smartnutrition_trusted;",
            sql,
            StringComparison.Ordinal);
        Assert.Contains(RequireApiRole, sql, StringComparison.Ordinal);
        Assert.Contains(GrantApiExecute, sql, StringComparison.Ordinal);
        Assert.DoesNotContain(GrantTrustedExecute, sql, StringComparison.Ordinal);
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

    // FR-017 / FR-021 regression (2026-12-23). In PL/pgSQL, (quota_row)."Field" turns the loop
    // record into an anonymous composite and fails at run time with 42703 "could not identify
    // column ... in record data type" on the existing-quota-row branch (every second swap of a day).
    // These are static script checks; the in-memory test database does not run PostgreSQL triggers.
    private static readonly string[] MealSwapFunctionScripts =
    [
        "ApplyMealSwapQuotaTrigger.sql",
        "ProposedSupabaseAuthRlsAndStorage.sql",
        "FixMealSwapQuotaRecordFields.sql",
    ];

    private static string EnforceMealSwapFunction(string fileName)
    {
        var sql = File.ReadAllText(FindScript(fileName)).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = sql.IndexOf("CREATE OR REPLACE FUNCTION public.enforce_meal_swap()", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{fileName} has no enforce_meal_swap() definition.");
        var end = sql.IndexOf("\n$$;", start, StringComparison.Ordinal);
        Assert.True(end > start, $"{fileName}: enforce_meal_swap() body is not terminated.");
        return sql[start..(end + 4)];
    }

    private static string WithoutComments(string body) =>
        string.Join("\n", body.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("--", StringComparison.Ordinal)));

    [Theory]
    [InlineData("ApplyMealSwapQuotaTrigger.sql")]
    [InlineData("ProposedSupabaseAuthRlsAndStorage.sql")]
    [InlineData("FixMealSwapQuotaRecordFields.sql")]
    public void Enforce_meal_swap_reads_quota_record_fields_without_parentheses(string fileName)
    {
        var body = EnforceMealSwapFunction(fileName);

        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"\(\s*[a-z_][a-z0-9_]*\s*\)\s*\.\s*"""), body);
        Assert.Contains("IF (NEW.\"ChangedAt\" AT TIME ZONE quota_row.\"TimeZone\")::date", body, StringComparison.Ordinal);
        Assert.Contains("= quota_row.\"SwapDate\" THEN", body, StringComparison.Ordinal);
        Assert.Contains("swap_date := quota_row.\"SwapDate\";", body, StringComparison.Ordinal);
        Assert.Contains("free_used := quota_row.\"FreeSwapsUsed\";", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Enforce_meal_swap_definitions_stay_identical_and_keep_the_quota_rules()
    {
        var bodies = MealSwapFunctionScripts.Select(name => WithoutComments(EnforceMealSwapFunction(name))).ToList();
        Assert.All(bodies, body => Assert.Equal(bodies[0], body));

        var body = bodies[0];
        foreach (var rule in new[]
        {
            "SECURITY DEFINER",
            "SET search_path = pg_catalog, public, pg_temp",
            "RAISE EXCEPTION 'swap_user_must_own_plan';",
            "FOR quota_row IN",
            "SELECT quota.\"SwapDate\", quota.\"FreeSwapsUsed\", quota.\"TimeZone\"",
            "ON CONFLICT (\"UserID\", \"SwapDate\") DO NOTHING;",
            "SET \"FreeSwapsUsed\" = 1",
            "AND entitlement.\"FeatureCode\" = 'MultipleMealSwaps'",
            "SET \"ExtraSwapsUsed\" = \"ExtraSwapsUsed\" + 1",
            "RAISE EXCEPTION 'free_swap_limit';",
        })
        {
            Assert.Contains(rule, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Meal_swap_fix_script_only_replaces_the_function_inside_one_transaction()
    {
        var sql = File.ReadAllText(FindScript("FixMealSwapQuotaRecordFields.sql"));
        var code = WithoutComments(sql.Replace("\r\n", "\n", StringComparison.Ordinal));

        Assert.StartsWith("BEGIN;", code, StringComparison.Ordinal);
        Assert.EndsWith("COMMIT;", code, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(code, @"\bCREATE\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count);
        Assert.Contains("CREATE OR REPLACE FUNCTION public.enforce_meal_swap()", code, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "DROP ", "ALTER ", "GRANT ", "REVOKE ", "TRUNCATE ", "CREATE TRIGGER", "CREATE TABLE", "CREATE POLICY", "DELETE FROM" })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.OrdinalIgnoreCase);
        }

        // Writes appear only inside the function body (the trigger's own quota bookkeeping).
        var outsideFunction = code.Replace(WithoutComments(EnforceMealSwapFunction("FixMealSwapQuotaRecordFields.sql")), string.Empty, StringComparison.Ordinal);
        foreach (var write in new[] { "INSERT ", "UPDATE ", "DELETE " })
        {
            Assert.DoesNotContain(write, outsideFunction, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string FindScript(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "Scripts", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"{fileName} was not found.");
    }
}
