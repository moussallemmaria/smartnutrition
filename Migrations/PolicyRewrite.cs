namespace SmartNutrition.Migrations;

// Drops row-level policies that mention a column, then puts the same definitions back.
// PostgreSQL rejects a nullability change while a policy still uses that column.
internal static class PolicyRewrite
{
    public static string Suspend(string table) =>
        $$"""
        CREATE TEMP TABLE IF NOT EXISTS saved_rls_policies (
            tablename text,
            definition text
        ) ON COMMIT DROP;

        INSERT INTO saved_rls_policies (tablename, definition)
        SELECT tablename,
            'CREATE POLICY ' || quote_ident(policyname)
            || ' ON public.' || quote_ident(tablename)
            || ' AS ' || permissive
            || ' FOR ' || cmd
            || ' TO ' || array_to_string(roles, ', ')
            || CASE WHEN qual IS NULL THEN '' ELSE ' USING (' || qual || ')' END
            || CASE WHEN with_check IS NULL THEN '' ELSE ' WITH CHECK (' || with_check || ')' END
        FROM pg_policies
        WHERE schemaname = 'public' AND tablename = '{{table}}';

        DO $drop$
        DECLARE
            policy_name text;
        BEGIN
            FOR policy_name IN
                SELECT policyname FROM pg_policies
                WHERE schemaname = 'public' AND tablename = '{{table}}'
            LOOP
                EXECUTE format('DROP POLICY %I ON public.%I', policy_name, '{{table}}');
            END LOOP;
        END
        $drop$;
        """;

    public static string Restore(string table) =>
        $$"""
        DO $restore$
        DECLARE
            statement text;
        BEGIN
            FOR statement IN
                SELECT definition FROM saved_rls_policies
                WHERE tablename = '{{table}}'
            LOOP
                EXECUTE statement;
            END LOOP;
            DELETE FROM saved_rls_policies WHERE tablename = '{{table}}';
        END
        $restore$;
        """;
}
