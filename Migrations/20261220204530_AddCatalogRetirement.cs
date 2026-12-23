using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// FR-077 Part 9A: catalog retirement on Foods, Meals, Restaurants and RestaurantDishes. Performs NO DDL: the
    /// schema is installed by Scripts/ApplyCatalogRetirement.sql (owner login, API stopped). Up() verifies that schema
    /// and fails closed when anything is missing; Down() refuses while the retirement objects exist. The pinned
    /// migration target (DatabaseMigrationRunner.TargetMigration) is not moved by this migration. Every protecting
    /// trigger must be ENABLE ALWAYS (tgenabled 'A'), and every protection function SECURITY DEFINER with the fixed search
    /// path and not executable by PUBLIC or any client role. FR-077 Part 9E adds protect_catalog_dish_restaurant and its
    /// trigger restaurant_dishes_restaurant_active (no Active dish under a retired restaurant).
    /// </summary>
    public partial class AddCatalogRetirement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr077_catalog_guard$
                DECLARE
                    problems text := '';
                    catalog_table text;
                    expected record;
                    client_role text;
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public' AND table_name = 'Foods' AND column_name = 'CatalogStatus'
                    ) THEN
                        RAISE EXCEPTION 'fr077: public."Foods"."CatalogStatus" is missing. Apply Scripts/ApplyCatalogRetirement.sql first; this migration performs no DDL.';
                    END IF;

                    FOREACH catalog_table IN ARRAY ARRAY['Foods', 'Meals', 'Restaurants', 'RestaurantDishes']
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM information_schema.columns AS c
                            WHERE c.table_schema = 'public' AND c.table_name = catalog_table AND c.column_name = 'CatalogStatus'
                              AND c.data_type = 'character varying' AND c.is_nullable = 'NO' AND c.character_maximum_length = 20
                        ) THEN
                            problems := problems || format('column %s.CatalogStatus; ', catalog_table);
                        END IF;
                        IF NOT EXISTS (
                            SELECT 1 FROM information_schema.columns AS c
                            WHERE c.table_schema = 'public' AND c.table_name = catalog_table AND c.column_name = 'RetiredAt'
                              AND c.data_type = 'timestamp with time zone' AND c.is_nullable = 'YES'
                        ) THEN
                            problems := problems || format('column %s.RetiredAt; ', catalog_table);
                        END IF;
                        IF (SELECT count(*) FROM pg_constraint
                            WHERE conrelid = format('public.%I', catalog_table)::regclass AND convalidated
                              AND conname IN (format('CK_%s_CatalogStatus', catalog_table), format('CK_%s_Retirement', catalog_table))) <> 2 THEN
                            problems := problems || format('constraints on %s; ', catalog_table);
                        END IF;
                        IF to_regclass(format('public.%I', format('IX_%s_CatalogStatus', catalog_table))) IS NULL THEN
                            problems := problems || format('index IX_%s_CatalogStatus; ', catalog_table);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('protect_catalog_retirement'), ('protect_catalog_delete'), ('protect_catalog_offer'),
                            ('protect_catalog_food_reference'), ('protect_catalog_dish_restaurant')
                        ) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_proc
                            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
                              AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
                        ) THEN
                            problems := problems || format('function %s; ', expected.name);
                        END IF;
                        IF to_regprocedure(format('public.%I()', expected.name)) IS NOT NULL
                           AND has_function_privilege('public', format('public.%I()', expected.name), 'EXECUTE') THEN
                            problems := problems || format('PUBLIC can execute %s; ', expected.name);
                        END IF;
                        FOR client_role IN
                            SELECT rolname FROM pg_roles
                            WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
                        LOOP
                            IF to_regprocedure(format('public.%I()', expected.name)) IS NOT NULL
                               AND has_function_privilege(client_role, format('public.%I()', expected.name), 'EXECUTE') THEN
                                problems := problems || format('%s can execute %s; ', client_role, expected.name);
                            END IF;
                        END LOOP;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('foods_protect_retirement', 'public."Foods"', 'protect_catalog_retirement'),
                            ('foods_no_delete', 'public."Foods"', 'protect_catalog_delete'),
                            ('foods_no_truncate', 'public."Foods"', 'protect_catalog_delete'),
                            ('meals_protect_retirement', 'public."Meals"', 'protect_catalog_retirement'),
                            ('meals_no_delete', 'public."Meals"', 'protect_catalog_delete'),
                            ('meals_no_truncate', 'public."Meals"', 'protect_catalog_delete'),
                            ('restaurants_protect_retirement', 'public."Restaurants"', 'protect_catalog_retirement'),
                            ('restaurants_no_delete', 'public."Restaurants"', 'protect_catalog_delete'),
                            ('restaurants_no_truncate', 'public."Restaurants"', 'protect_catalog_delete'),
                            ('restaurant_dishes_protect_retirement', 'public."RestaurantDishes"', 'protect_catalog_retirement'),
                            ('restaurant_dishes_no_delete', 'public."RestaurantDishes"', 'protect_catalog_delete'),
                            ('restaurant_dishes_no_truncate', 'public."RestaurantDishes"', 'protect_catalog_delete'),
                            ('meal_options_offer_active', 'public."MealOptions"', 'protect_catalog_offer'),
                            ('restaurant_slot_options_offer_active', 'public."RestaurantSlotOptions"', 'protect_catalog_offer'),
                            ('meal_slots_offer_active', 'public."MealSlots"', 'protect_catalog_offer'),
                            ('food_log_items_food_active', 'public."FoodLogItems"', 'protect_catalog_food_reference'),
                            ('grocery_list_items_food_active', 'public."GroceryListItems"', 'protect_catalog_food_reference'),
                            ('meal_ingredients_food_active', 'public."MealIngredients"', 'protect_catalog_food_reference'),
                            ('restaurant_dishes_restaurant_active', 'public."RestaurantDishes"', 'protect_catalog_dish_restaurant')
                        ) AS item(name, relation, function_name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_trigger
                            WHERE tgname = expected.name AND tgrelid = to_regclass(expected.relation)
                              AND tgfoid = to_regprocedure(format('public.%I()', expected.function_name))
                              AND tgenabled = 'A' AND NOT tgisinternal
                        ) THEN
                            problems := problems || format('trigger %s (must be ENABLE ALWAYS); ', expected.name);
                        END IF;
                    END LOOP;

                    IF problems <> '' THEN
                        RAISE EXCEPTION 'fr077: catalog retirement schema is incomplete (%). Apply Scripts/ApplyCatalogRetirement.sql; this migration performs no DDL.', problems;
                    END IF;
                END
                $fr077_catalog_guard$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr077_catalog_down$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public' AND table_name = 'Foods' AND column_name = 'CatalogStatus'
                    ) THEN
                        RAISE EXCEPTION 'fr077 rollback refused: use Scripts/RollbackCatalogRetirement.sql (owner login, API stopped); this migration performs no DDL.';
                    END IF;
                END
                $fr077_catalog_down$;
                """);
        }
    }
}
