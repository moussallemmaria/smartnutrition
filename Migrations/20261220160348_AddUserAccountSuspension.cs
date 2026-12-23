using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// FR-077 Part 5: account suspension fields on Users. Performs NO DDL: the schema is installed by
    /// Scripts/ApplyUserAccountSuspension.sql (owner login, API stopped). Up() verifies that schema and fails closed
    /// when anything is missing; Down() refuses while the suspension objects exist. The pinned migration target
    /// (DatabaseMigrationRunner.TargetMigration) is not moved by this migration. The protecting trigger must be
    /// ENABLE ALWAYS (tgenabled 'A'), like the FR-077 audit triggers.
    /// </summary>
    public partial class AddUserAccountSuspension : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr077_suspension_guard$
                DECLARE
                    problems text := '';
                    expected record;
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'AccountStatus'
                    ) THEN
                        RAISE EXCEPTION 'fr077: public."Users"."AccountStatus" is missing. Apply Scripts/ApplyUserAccountSuspension.sql first; this migration performs no DDL.';
                    END IF;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('AccountStatus', 'character varying', 'NO', 20),
                            ('SuspendedAt', 'timestamp with time zone', 'YES', NULL),
                            ('SuspendedByUserID', 'uuid', 'YES', NULL)
                        ) AS item(column_name, data_type, is_nullable, max_length)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM information_schema.columns AS c
                            WHERE c.table_schema = 'public' AND c.table_name = 'Users'
                              AND c.column_name = expected.column_name AND c.data_type = expected.data_type
                              AND c.is_nullable = expected.is_nullable
                              AND c.character_maximum_length IS NOT DISTINCT FROM expected.max_length
                        ) THEN
                            problems := problems || format('column %s; ', expected.column_name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('CK_Users_AccountStatus'), ('CK_Users_Suspension'),
                            ('FK_Users_Users_SuspendedByUserID')) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_constraint
                            WHERE conname = expected.name AND conrelid = 'public."Users"'::regclass AND convalidated
                        ) THEN
                            problems := problems || format('constraint %s; ', expected.name);
                        END IF;
                    END LOOP;

                    IF to_regclass('public."IX_Users_AccountStatus"') IS NULL THEN problems := problems || 'index IX_Users_AccountStatus; '; END IF;
                    IF to_regclass('public."IX_Users_SuspendedByUserID"') IS NULL THEN problems := problems || 'index IX_Users_SuspendedByUserID; '; END IF;

                    IF NOT EXISTS (
                        SELECT 1 FROM pg_proc
                        WHERE pronamespace = 'public'::regnamespace AND proname = 'protect_user_account_status'
                          AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
                    ) THEN
                        problems := problems || 'function protect_user_account_status; ';
                    END IF;

                    IF NOT EXISTS (
                        SELECT 1 FROM pg_trigger
                        WHERE tgname = 'users_protect_account_status' AND tgrelid = 'public."Users"'::regclass
                          AND tgfoid = 'public.protect_user_account_status()'::regprocedure
                          AND tgenabled = 'A' AND NOT tgisinternal
                    ) THEN
                        problems := problems || 'trigger users_protect_account_status (must be ENABLE ALWAYS); ';
                    END IF;

                    IF NOT EXISTS (
                        SELECT 1 FROM pg_trigger
                        WHERE tgname = 'users_protect_role' AND tgrelid = 'public."Users"'::regclass
                          AND tgfoid = 'public.protect_user_role()'::regprocedure AND tgenabled = 'O' AND NOT tgisinternal
                    ) THEN
                        problems := problems || 'trigger users_protect_role; ';
                    END IF;

                    IF has_function_privilege('authenticated', 'public.protect_user_account_status()', 'EXECUTE')
                       OR has_function_privilege('anon', 'public.protect_user_account_status()', 'EXECUTE')
                       OR has_function_privilege('smartnutrition_trusted', 'public.protect_user_account_status()', 'EXECUTE') THEN
                        problems := problems || 'protect_user_account_status is executable by a client login; ';
                    END IF;

                    IF problems <> '' THEN
                        RAISE EXCEPTION 'fr077: account suspension schema is incomplete (%). Apply Scripts/ApplyUserAccountSuspension.sql; this migration performs no DDL.', problems;
                    END IF;
                END
                $fr077_suspension_guard$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr077_suspension_down$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'AccountStatus'
                    ) THEN
                        RAISE EXCEPTION 'fr077 rollback refused: use Scripts/RollbackUserAccountSuspension.sql (owner login, API stopped); this migration performs no DDL.';
                    END IF;
                END
                $fr077_suspension_down$;
                """);
        }
    }
}
