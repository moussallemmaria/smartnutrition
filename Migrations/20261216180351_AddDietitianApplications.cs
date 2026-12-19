using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <summary>
    /// FR-076 Independent Dietitian Accounts. Performs NO DDL: the schema is installed by
    /// Scripts/ApplyDietitianApplications.sql (owner login, API stopped). Up() verifies that schema and fails closed
    /// when anything is missing; Down() refuses while the FR-076 objects exist. The pinned migration target
    /// (DatabaseMigrationRunner.TargetMigration) is not moved by this migration.
    /// </summary>
    public partial class AddDietitianApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr076_guard$
                DECLARE
                    problems text := '';
                    expected record;
                    client_role text;
                    privilege text;
                BEGIN
                    IF to_regclass('public."DietitianApplications"') IS NULL THEN
                        RAISE EXCEPTION 'fr076: public."DietitianApplications" is missing. Apply Scripts/ApplyDietitianApplications.sql first; this migration performs no DDL.';
                    END IF;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('ApplicationID', 'uuid', 'NO'), ('ApplicantUserID', 'uuid', 'NO'),
                            ('FullName', 'character varying', 'NO'), ('Email', 'character varying', 'NO'),
                            ('Specialization', 'character varying', 'NO'), ('Languages', 'character varying', 'NO'),
                            ('OffersOnline', 'boolean', 'NO'), ('OffersInPerson', 'boolean', 'NO'),
                            ('ProfessionalDescription', 'character varying', 'YES'), ('Status', 'character varying', 'NO'),
                            ('SubmittedAt', 'timestamp with time zone', 'NO'), ('ReviewedByUserID', 'uuid', 'YES'),
                            ('ReviewedAt', 'timestamp with time zone', 'YES'), ('RejectionReason', 'character varying', 'YES')
                        ) AS item(column_name, data_type, is_nullable)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM information_schema.columns AS c
                            WHERE c.table_schema = 'public' AND c.table_name = 'DietitianApplications'
                              AND c.column_name = expected.column_name AND c.data_type = expected.data_type
                              AND c.is_nullable = expected.is_nullable
                        ) THEN
                            problems := problems || format('column %s; ', expected.column_name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('PK_DietitianApplications'), ('CK_DietitianApplications_Status'),
                            ('CK_DietitianApplications_Modes'), ('CK_DietitianApplications_Review'), ('CK_DietitianApplications_Text'),
                            ('FK_DietitianApplications_auth_users'), ('FK_DietitianApplications_Users_ReviewedByUserID')) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_constraint
                            WHERE conname = expected.name AND conrelid = 'public."DietitianApplications"'::regclass AND convalidated
                        ) THEN
                            problems := problems || format('constraint %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('UX_DietitianApplications_OnePendingPerApplicant'),
                            ('UX_DietitianApplications_OneApprovedPerApplicant'), ('IX_DietitianApplications_Status_SubmittedAt'),
                            ('IX_DietitianApplications_ReviewedByUserID')) AS item(name)
                    LOOP
                        IF to_regclass(format('public.%I', expected.name)) IS NULL THEN
                            problems := problems || format('index %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('dietitian_applications_protect', 'public."DietitianApplications"', 'public.protect_dietitian_application()'),
                            ('dietitian_applications_no_truncate', 'public."DietitianApplications"', 'public.protect_dietitian_application()'),
                            ('users_protect_dietitian_applicant', 'public."Users"', 'public.protect_dietitian_applicant_user()'),
                            ('users_protect_role', 'public."Users"', 'public.protect_user_role()'),
                            ('dietitians_protect_verification', 'public."Dietitians"', 'public.protect_dietitian_verification()'),
                            ('dietitians_protect_clinic', 'public."Dietitians"', 'public.protect_dietitian_clinic()')
                        ) AS item(name, relation, function_signature)
                    LOOP
                        IF to_regprocedure(expected.function_signature) IS NULL OR NOT EXISTS (
                            SELECT 1 FROM pg_trigger
                            WHERE tgname = expected.name AND tgrelid = to_regclass(expected.relation)
                              AND tgfoid = to_regprocedure(expected.function_signature) AND tgenabled = 'O' AND NOT tgisinternal
                        ) THEN
                            problems := problems || format('trigger %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('protect_dietitian_application'), ('protect_dietitian_applicant_user')) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_proc
                            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
                              AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
                        ) THEN
                            problems := problems || format('function %s; ', expected.name);
                        END IF;
                    END LOOP;

                    IF problems = '' THEN
                        IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."DietitianApplications"'::regclass)
                           OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."DietitianApplications"'::regclass) THEN
                            problems := problems || 'row-level security or policies; ';
                        END IF;
                        FOR client_role IN
                            SELECT rolname FROM pg_roles
                            WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
                        LOOP
                            FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER'] LOOP
                                IF has_table_privilege(client_role, 'public."DietitianApplications"', privilege)
                                   <> (client_role = 'smartnutrition_trusted' AND privilege IN ('SELECT', 'INSERT', 'UPDATE')) THEN
                                    problems := problems || format('%s %s on DietitianApplications; ', client_role, privilege);
                                END IF;
                            END LOOP;
                            IF has_function_privilege(client_role, 'public.protect_dietitian_application()', 'EXECUTE')
                               OR has_function_privilege(client_role, 'public.protect_dietitian_applicant_user()', 'EXECUTE') THEN
                                problems := problems || format('%s can execute an FR-076 function; ', client_role);
                            END IF;
                        END LOOP;
                    END IF;

                    IF problems <> '' THEN
                        RAISE EXCEPTION 'fr076: the FR-076 schema is missing or incomplete (%). Apply Scripts/ApplyDietitianApplications.sql first; this migration performs no DDL.', problems;
                    END IF;
                END
                $fr076_guard$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $rollback_guard$
                BEGIN
                    IF to_regclass('public."DietitianApplications"') IS NOT NULL
                       OR to_regprocedure('public.protect_dietitian_application()') IS NOT NULL
                       OR to_regprocedure('public.protect_dietitian_applicant_user()') IS NOT NULL THEN
                        RAISE EXCEPTION 'fr076 rollback refused: FR-076 objects are installed; run Scripts/RollbackDietitianApplications.sql instead (it requires explicit confirmation before discarding the application history)';
                    END IF;
                END
                $rollback_guard$;
                """);
        }
    }
}
