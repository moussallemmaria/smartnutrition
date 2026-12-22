using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <summary>
    /// FR-077 Part 1 (BR-114): permanent administrative audit log. Performs NO DDL: the schema is installed by
    /// Scripts/ApplyAdminAuditLog.sql (owner login, API stopped). Up() verifies that schema and fails closed when
    /// anything is missing; Down() refuses while the FR-077 audit objects exist. The pinned migration target
    /// (DatabaseMigrationRunner.TargetMigration) is not moved by this migration. Both audit triggers must be
    /// ENABLE ALWAYS (tgenabled 'A'), so they also fire under session_replication_role = replica. A privileged
    /// owner can still alter or drop the schema; that limitation is documented in the apply script.
    /// </summary>
    public partial class AddAdminAuditLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr077_audit_guard$
                DECLARE
                    problems text := '';
                    expected record;
                    client_role text;
                    privilege text;
                BEGIN
                    IF to_regclass('public."AdminAuditLog"') IS NULL THEN
                        RAISE EXCEPTION 'fr077: public."AdminAuditLog" is missing. Apply Scripts/ApplyAdminAuditLog.sql first; this migration performs no DDL.';
                    END IF;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('AuditEntryID', 'uuid', 'NO'), ('ActorUserID', 'uuid', 'NO'),
                            ('Action', 'character varying', 'NO'), ('ResourceType', 'character varying', 'NO'),
                            ('ResourceID', 'character varying', 'YES'), ('BeforeValues', 'jsonb', 'YES'),
                            ('AfterValues', 'jsonb', 'YES'), ('OccurredAt', 'timestamp with time zone', 'NO')
                        ) AS item(column_name, data_type, is_nullable)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM information_schema.columns AS c
                            WHERE c.table_schema = 'public' AND c.table_name = 'AdminAuditLog'
                              AND c.column_name = expected.column_name AND c.data_type = expected.data_type
                              AND c.is_nullable = expected.is_nullable
                        ) THEN
                            problems := problems || format('column %s; ', expected.column_name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('PK_AdminAuditLog'), ('CK_AdminAuditLog_Action'), ('CK_AdminAuditLog_ResourceType'),
                            ('CK_AdminAuditLog_Values'), ('FK_AdminAuditLog_Users_ActorUserID')) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_constraint
                            WHERE conname = expected.name AND conrelid = 'public."AdminAuditLog"'::regclass AND convalidated
                        ) THEN
                            problems := problems || format('constraint %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('IX_AdminAuditLog_OccurredAt'), ('IX_AdminAuditLog_ActorUserID_OccurredAt'),
                            ('IX_AdminAuditLog_ResourceType_ResourceID_OccurredAt')) AS item(name)
                    LOOP
                        IF to_regclass(format('public.%I', expected.name)) IS NULL THEN
                            problems := problems || format('index %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('admin_audit_log_protect'), ('admin_audit_log_no_truncate')) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_trigger
                            WHERE tgname = expected.name AND tgrelid = 'public."AdminAuditLog"'::regclass
                              AND tgfoid = 'public.protect_admin_audit_entry()'::regprocedure
                              AND tgenabled = 'A' AND NOT tgisinternal
                        ) THEN
                            problems := problems || format('trigger %s (must be ENABLE ALWAYS); ', expected.name);
                        END IF;
                    END LOOP;

                    IF NOT EXISTS (
                        SELECT 1 FROM pg_proc
                        WHERE pronamespace = 'public'::regnamespace AND proname = 'protect_admin_audit_entry'
                          AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
                    ) THEN
                        problems := problems || 'function protect_admin_audit_entry; ';
                    END IF;
                    IF to_regprocedure('public.admin_audit_has_sensitive_key(jsonb)') IS NULL THEN
                        problems := problems || 'function admin_audit_has_sensitive_key; ';
                    END IF;

                    IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."AdminAuditLog"'::regclass)
                       OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."AdminAuditLog"'::regclass) THEN
                        problems := problems || 'row-level security or policies; ';
                    END IF;

                    FOR client_role IN
                        SELECT rolname FROM pg_roles
                        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
                    LOOP
                        FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER'] LOOP
                            IF has_table_privilege(client_role, 'public."AdminAuditLog"', privilege)
                               <> (client_role = 'smartnutrition_trusted' AND privilege IN ('SELECT', 'INSERT')) THEN
                                problems := problems || format('%s %s on AdminAuditLog; ', client_role, privilege);
                            END IF;
                        END LOOP;
                        IF has_function_privilege(client_role, 'public.protect_admin_audit_entry()', 'EXECUTE')
                           OR has_function_privilege(client_role, 'public.admin_audit_has_sensitive_key(jsonb)', 'EXECUTE') THEN
                            problems := problems || format('%s can execute an FR-077 audit function; ', client_role);
                        END IF;
                    END LOOP;

                    IF problems <> '' THEN
                        RAISE EXCEPTION 'fr077: AdminAuditLog schema incomplete (%). Re-run Scripts/ApplyAdminAuditLog.sql; this migration performs no DDL.', problems;
                    END IF;
                END
                $fr077_audit_guard$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $rollback_guard$
                BEGIN
                    IF to_regclass('public."AdminAuditLog"') IS NOT NULL
                       OR to_regprocedure('public.protect_admin_audit_entry()') IS NOT NULL
                       OR to_regprocedure('public.admin_audit_has_sensitive_key(jsonb)') IS NOT NULL THEN
                        RAISE EXCEPTION 'fr077 rollback refused: the admin audit log is installed; run Scripts/RollbackAdminAuditLog.sql instead (it requires explicit confirmation before discarding audit history)';
                    END IF;
                END
                $rollback_guard$;
                """);
        }
    }
}
