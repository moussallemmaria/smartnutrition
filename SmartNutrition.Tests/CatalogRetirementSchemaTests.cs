using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 9A schema artifacts: catalog retirement on Foods, Meals, Restaurants and RestaurantDishes in the EF
/// model, the verification-only migration, the companion apply script and the rollback script. Files only; nothing is
/// applied. Trigger behaviour is verified in rolled-back database sessions once the script is applied to the isolated
/// project.
/// </summary>
public sealed class CatalogRetirementSchemaTests
{
    private const string MigrationId = "20261220204530_AddCatalogRetirement";
    private const string Rule = "(\"CatalogStatus\" = 'Active' AND \"RetiredAt\" IS NULL) OR (\"CatalogStatus\" = 'Retired' AND \"RetiredAt\" IS NOT NULL)";

    public static TheoryData<Type, string> CatalogTables => new()
    {
        { typeof(Food), "Foods" },
        { typeof(Meal), "Meals" },
        { typeof(Restaurant), "Restaurants" },
        { typeof(RestaurantDish), "RestaurantDishes" },
    };

    private static readonly string[] TriggerPrefixes = ["foods", "meals", "restaurants", "restaurant_dishes"];

    [Fact]
    public void Migration_is_last_follows_account_suspension_and_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083 (proposed, not applied)
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal(MigrationId, migrations[^3]);
        Assert.Equal("20261220160348_AddUserAccountSuspension", migrations[^4]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
        Assert.False(context.Database.HasPendingModelChanges(), "the model snapshot must match the model");
    }

    [Theory]
    [MemberData(nameof(CatalogTables))]
    public void Model_maps_the_same_status_time_checks_and_index_on_each_catalog_table(Type type, string table)
    {
        using var context = OfflineContext();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(type)!;

        Assert.Equal(table, entity.GetTableName());
        Assert.True(typeof(ICatalogRetirable).IsAssignableFrom(type));
        var status = entity.FindProperty(nameof(ICatalogRetirable.CatalogStatus))!;
        Assert.False(status.IsNullable);
        Assert.Equal(20, status.GetMaxLength());
        Assert.Equal("Active", status.GetDefaultValue());
        Assert.True(entity.FindProperty(nameof(ICatalogRetirable.RetiredAt))!.IsNullable);

        var checks = entity.GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql);
        Assert.Equal("\"CatalogStatus\" IN ('Active', 'Retired')", checks[$"CK_{table}_CatalogStatus"]);
        Assert.Equal(Rule, checks[$"CK_{table}_Retirement"]);
        Assert.Contains($"IX_{table}_CatalogStatus", entity.GetIndexes().Select(i => i.GetDatabaseName()));

        // Who retired a record is kept by the audit log: no new reference to Users, so account deletion is unchanged.
        Assert.DoesNotContain(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(User));
        Assert.Null(entity.FindProperty("RetiredByUserID"));
    }

    [Fact]
    public void Existing_relationships_to_the_catalog_are_unchanged()
    {
        using var context = OfflineContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var catalog = new[] { typeof(Food), typeof(Meal), typeof(Restaurant), typeof(RestaurantDish) };
        var references = model.GetEntityTypes()
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => catalog.Contains(fk.PrincipalEntityType.ClrType))
            .Select(fk => $"{fk.DeclaringEntityType.ClrType.Name}.{fk.Properties.Single().Name}")
            .Order()
            .ToList();

        // Historical plans, options, logs, allergens and ingredients keep referencing retired records.
        foreach (var expected in new[]
        {
            "DishAllergen.DishID", "FoodAllergen.FoodID", "MealIngredient.FoodID", "MealIngredient.MealID",
            "MealOption.MealID", "MealSlot.SelectedDishID", "MealSlot.SelectedMealID", "RestaurantDish.RestaurantID",
            "RestaurantSlotOption.DishID", "UserFavoriteMeal.MealID",
        })
        {
            Assert.Contains(expected, references);
        }

        Assert.DoesNotContain(DeletionSql.BlockingReferenceCounts, sql => sql.Contains("Retired", StringComparison.Ordinal));
    }

    [Fact]
    public void New_catalog_records_start_active_with_no_retirement_time()
    {
        ICatalogRetirable[] records = [new Food(), new Meal(), new Restaurant(), new RestaurantDish()];
        Assert.All(records, record =>
        {
            Assert.Equal(DomainRules.CatalogStatuses.Active, record.CatalogStatus);
            Assert.Null(record.RetiredAt);
        });
        Assert.Equal(["Active", "Retired"], DomainRules.CatalogStatuses.All);
    }

    [Fact]
    public void Model_and_script_agree_on_the_consistency_rule()
    {
        var sql = Squash(Code(ApplyScript()));

        Assert.Contains("CHECK ((\"CatalogStatus\" = ''Active'' AND \"RetiredAt\" IS NULL) OR (\"CatalogStatus\" = ''Retired'' AND \"RetiredAt\" IS NOT NULL))", sql, StringComparison.Ordinal);
        Assert.Contains("CHECK (\"CatalogStatus\" IN (''Active'', ''Retired''))", sql, StringComparison.Ordinal);
        // The script builds the constraint inside format(), so its quotes are doubled; the rule itself is identical.
        Assert.Contains("CHECK (" + Rule.Replace("'", "''", StringComparison.Ordinal) + ")", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_performs_no_ddl_requires_enable_always_and_down_refuses()
    {
        var text = File.ReadAllText(FindFile("Migrations", MigrationId + ".cs"));

        Assert.DoesNotContain("AddColumn", text, StringComparison.Ordinal);
        Assert.DoesNotContain("UpdateData(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateIndex(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AddCheckConstraint(", text, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(CREATE|ALTER|DROP)\s+(TABLE|INDEX|TRIGGER|FUNCTION|COLUMN)\b"), text);
        Assert.Contains("this migration performs no DDL", text, StringComparison.Ordinal);
        Assert.Contains("fr077 rollback refused", text, StringComparison.Ordinal);
        Assert.Contains("AND tgenabled = 'A' AND NOT tgisinternal", text, StringComparison.Ordinal);
        foreach (var prefix in TriggerPrefixes)
        {
            Assert.Contains($"('{prefix}_protect_retirement',", text, StringComparison.Ordinal);
            Assert.Contains($"('{prefix}_no_delete',", text, StringComparison.Ordinal);
            Assert.Contains($"('{prefix}_no_truncate',", text, StringComparison.Ordinal);
        }

        Assert.Contains("('meal_options_offer_active',", text, StringComparison.Ordinal);
        Assert.Contains("('restaurant_slot_options_offer_active',", text, StringComparison.Ordinal);
        Assert.Contains("('meal_slots_offer_active',", text, StringComparison.Ordinal);
        Assert.Contains("('protect_catalog_food_reference')", text, StringComparison.Ordinal);
        foreach (var trigger in FoodReferenceTriggers)
        {
            Assert.Contains($"('{trigger.Name}', 'public.\"{trigger.Table}\"', 'protect_catalog_food_reference')", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Migration_requires_the_dish_restaurant_function_and_its_enable_always_trigger()
    {
        // FR-077 Part 9E: Up() fails closed unless protect_catalog_dish_restaurant and restaurant_dishes_restaurant_active
        // are installed exactly as Scripts/ApplyCatalogRetirement.sql installs them.
        var text = Squash(File.ReadAllText(FindFile("Migrations", MigrationId + ".cs")));
        var up = Between(text, "protected override void Up(", "protected override void Down(");

        // The function is in the required list, which demands SECURITY DEFINER and the fixed search path ...
        Assert.Contains("('protect_catalog_food_reference'), ('protect_catalog_dish_restaurant') ) AS item(name)", up, StringComparison.Ordinal);
        Assert.Contains("AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']", up, StringComparison.Ordinal);
        // ... and refuses EXECUTE by PUBLIC and by every client role.
        Assert.Contains("has_function_privilege('public', format('public.%I()', expected.name), 'EXECUTE')", up, StringComparison.Ordinal);
        Assert.Contains("problems := problems || format('PUBLIC can execute %s; ', expected.name);", up, StringComparison.Ordinal);
        Assert.Contains("WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')", up, StringComparison.Ordinal);
        Assert.Contains("has_function_privilege(client_role, format('public.%I()', expected.name), 'EXECUTE')", up, StringComparison.Ordinal);

        // The trigger is required on RestaurantDishes, bound to that function, ENABLE ALWAYS.
        Assert.Contains("('restaurant_dishes_restaurant_active', 'public.\"RestaurantDishes\"', 'protect_catalog_dish_restaurant')", up, StringComparison.Ordinal);
        Assert.Contains("tgfoid = to_regprocedure(format('public.%I()', expected.function_name)) AND tgenabled = 'A' AND NOT tgisinternal", up, StringComparison.Ordinal);

        // Every function the apply script installs is required, so none can be silently missing.
        foreach (var name in new[] { "protect_catalog_retirement", "protect_catalog_delete", "protect_catalog_offer", "protect_catalog_food_reference", "protect_catalog_dish_restaurant" })
        {
            Assert.Contains($"('{name}')", up, StringComparison.Ordinal);
            Assert.Contains($"CREATE OR REPLACE FUNCTION public.{name}()", ApplyScript(), StringComparison.Ordinal);
        }

        // Verification only: no DDL and no data changes.
        Assert.DoesNotMatch(new Regex(@"\b(CREATE|ALTER|DROP|GRANT|REVOKE)\s+(TABLE|INDEX|TRIGGER|FUNCTION|COLUMN|ALL|EXECUTE)\b"), up);
        Assert.DoesNotMatch(new Regex(@"\b(INSERT\s+INTO|UPDATE\s+public|DELETE\s+FROM|TRUNCATE)\b"), up);
    }

    private static readonly (string Name, string Table)[] FoodReferenceTriggers =
    [
        ("food_log_items_food_active", "FoodLogItems"),
        ("grocery_list_items_food_active", "GroceryListItems"),
        ("meal_ingredients_food_active", "MealIngredients"),
    ];

    [Fact]
    public void Apply_script_blocks_new_references_to_retired_foods_without_touching_history()
    {
        var sql = Squash(Code(ApplyScript()));
        foreach (var (name, table) in FoodReferenceTriggers)
        {
            Assert.Contains($"CREATE TRIGGER {name} BEFORE INSERT OR UPDATE OF \"FoodID\" ON public.\"{table}\" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_food_reference();", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE public.\"{table}\" ENABLE ALWAYS TRIGGER {name};", sql, StringComparison.Ordinal);
            Assert.Contains($"('{name}', 'public.\"{table}\"', 'public.protect_catalog_food_reference()')", sql, StringComparison.Ordinal);
        }

        var function = Squash(Between(Code(ApplyScript()), "FUNCTION public.protect_catalog_food_reference()", "$$;"));
        Assert.Contains("RAISE EXCEPTION 'catalog_food_is_retired'", function, StringComparison.Ordinal);
        Assert.Contains("FOR SHARE;", function, StringComparison.Ordinal);
        // Unchanged references (existing logs, grocery items and ingredients) are never re-checked.
        Assert.Contains("NEW.\"FoodID\" IS NULL OR (TG_OP = 'UPDATE' AND NEW.\"FoodID\" IS NOT DISTINCT FROM OLD.\"FoodID\")", function, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(UPDATE|DELETE)\s+public\."), function);
        Assert.Contains("UNION ALL SELECT 'FoodLogItems'", sql, StringComparison.Ordinal);
        Assert.Contains("UNION ALL SELECT 'GroceryListItems'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_script_refuses_active_dishes_under_retired_restaurants_with_a_restaurant_share_lock()
    {
        // FR-077 Part 9E: an Active dish is created, reactivated or moved only under an active restaurant.
        var sql = Squash(Code(ApplyScript()));
        Assert.Contains("CREATE TRIGGER restaurant_dishes_restaurant_active BEFORE INSERT OR UPDATE OF \"CatalogStatus\", \"RestaurantID\" ON public.\"RestaurantDishes\" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_dish_restaurant();", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE public.\"RestaurantDishes\" ENABLE ALWAYS TRIGGER restaurant_dishes_restaurant_active;", sql, StringComparison.Ordinal);
        Assert.Contains("('restaurant_dishes_restaurant_active', 'public.\"RestaurantDishes\"', 'public.protect_catalog_dish_restaurant()')", sql, StringComparison.Ordinal);
        Assert.Contains("('protect_catalog_food_reference'), ('protect_catalog_dish_restaurant')) AS item(name)", sql, StringComparison.Ordinal);
        Assert.Contains("function protect_catalog_dish_restaurant is not the FR-077 Part 9E version", sql, StringComparison.Ordinal);
        // A re-run does not count the new trigger as a changed existing trigger.
        Assert.Contains("'meal_ingredients_food_active', 'restaurant_dishes_restaurant_active')", sql, StringComparison.Ordinal);

        var function = Squash(Between(Code(ApplyScript()), "FUNCTION public.protect_catalog_dish_restaurant()", "$$;"));
        Assert.Contains("SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp", function, StringComparison.Ordinal);
        // Retiring a dish, or editing an active dish that keeps its restaurant, is never checked or refused.
        Assert.Contains("IF NEW.\"CatalogStatus\" IS DISTINCT FROM 'Active' THEN RETURN NEW; END IF;", function, StringComparison.Ordinal);
        Assert.Contains("IF TG_OP = 'UPDATE' AND OLD.\"CatalogStatus\" IS NOT DISTINCT FROM 'Active' AND NEW.\"RestaurantID\" IS NOT DISTINCT FROM OLD.\"RestaurantID\" THEN RETURN NEW; END IF;", function, StringComparison.Ordinal);
        // The restaurant row is share-locked (conflicting with a retirement's row lock) before its status decides.
        Assert.Contains("FROM public.\"Restaurants\" AS restaurant WHERE restaurant.\"RestaurantID\" = NEW.\"RestaurantID\" FOR SHARE;", function, StringComparison.Ordinal);
        Assert.True(function.IndexOf("FOR SHARE;", StringComparison.Ordinal) < function.IndexOf("RAISE EXCEPTION 'catalog_restaurant_is_retired'", StringComparison.Ordinal));
        Assert.Contains("catalog_restaurant_is_retired", CatalogAvailability.Refusals.All);
        // The trigger never changes a dish's status or any other row.
        Assert.DoesNotMatch(new Regex(@"\b(UPDATE|DELETE|INSERT)\s+(INTO\s+)?public\."), function);
        Assert.DoesNotContain("NEW.\"CatalogStatus\" :=", function, StringComparison.Ordinal);

        var rollback = Code(File.ReadAllText(FindFile("Scripts", "RollbackCatalogRetirement.sql")));
        Assert.Contains("DROP TRIGGER IF EXISTS restaurant_dishes_restaurant_active ON public.\"RestaurantDishes\";", rollback, StringComparison.Ordinal);
        Assert.Contains("DROP FUNCTION IF EXISTS public.protect_catalog_dish_restaurant();", rollback, StringComparison.Ordinal);
        Assert.Contains("to_regprocedure('public.protect_catalog_dish_restaurant()') IS NOT NULL", rollback, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_script_is_one_guarded_transaction_and_keeps_existing_data()
    {
        var sql = Code(ApplyScript());

        Assert.Equal(1, Count(sql, "BEGIN;"));
        Assert.Equal(1, Count(sql, "COMMIT;"));
        Assert.True(sql.IndexOf("BEGIN;", StringComparison.Ordinal) < sql.IndexOf("DO $api_stopped$", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("ALTER TABLE", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("preconditions not met", StringComparison.Ordinal) < sql.IndexOf("ALTER TABLE", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("INSERT INTO fr077_catalog_fingerprint", StringComparison.Ordinal) < sql.IndexOf("ADD COLUMN", StringComparison.Ordinal));
        Assert.True(sql.LastIndexOf("$verify$;", StringComparison.Ordinal) < sql.LastIndexOf("COMMIT;", StringComparison.Ordinal));

        Assert.Equal(8, Count(sql, "ADD COLUMN IF NOT EXISTS"));
        Assert.Equal(4, Count(sql, "ADD COLUMN IF NOT EXISTS \"CatalogStatus\" character varying(20) NOT NULL DEFAULT 'Active';"));
        Assert.Equal(4, Count(sql, "ADD COLUMN IF NOT EXISTS \"RetiredAt\" timestamp with time zone NULL;"));

        // No catalog, plan or log row is written, and nothing is dropped.
        Assert.DoesNotMatch(new Regex(@"\b(UPDATE\s+public|DELETE\s+FROM|INSERT\s+INTO\s+public|TRUNCATE\s+(TABLE\s+)?public|DROP\s+(TABLE|COLUMN|POLICY|CONSTRAINT|INDEX))\b"), sql);
        Assert.Contains("an existing catalog record is not Active", sql, StringComparison.Ordinal);
        Assert.Contains("existing retirements changed", sql, StringComparison.Ordinal);
        Assert.Contains("FR-077 account suspension (Scripts/ApplyUserAccountSuspension.sql)", sql, StringComparison.Ordinal);
        Assert.Contains("FR-077 audit log with ENABLE ALWAYS triggers", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Fingerprints_cover_history_links_foreign_keys_policies_privileges_and_existing_protections()
    {
        var sql = Code(ApplyScript());

        foreach (var name in new[]
        {
            "'Foods'", "'Meals'", "'Restaurants'", "'RestaurantDishes'", "'MealOptions'", "'RestaurantSlotOptions'",
            "'MealSlots'", "'FoodAllergens'", "'DishAllergens'", "'MealIngredients'", "'foreign keys'", "'policies'",
            "'privileges and rls'", "'existing triggers'", "'protection functions'", "'audit log'",
        })
        {
            Assert.Contains("SELECT " + name + ",", sql, StringComparison.Ordinal);
        }

        Assert.Contains("(to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')", sql, StringComparison.Ordinal);
        Assert.Contains("JOIN pg_temp.fr077_catalog_fingerprints() AS now_value", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Retirement_trigger_is_enable_always_and_only_an_active_admin_on_the_trusted_backend_changes_status()
    {
        var sql = Squash(Code(ApplyScript()));

        foreach (var (prefix, table) in TriggerPrefixes.Zip(new[] { "Foods", "Meals", "Restaurants", "RestaurantDishes" }))
        {
            Assert.Contains($"CREATE TRIGGER {prefix}_protect_retirement BEFORE INSERT OR UPDATE ON public.\"{table}\" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_retirement();", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE public.\"{table}\" ENABLE ALWAYS TRIGGER {prefix}_protect_retirement;", sql, StringComparison.Ordinal);
        }

        var function = Squash(Between(Code(ApplyScript()), "FUNCTION public.protect_catalog_retirement()", "$$;"));
        var positions = new[]
        {
            "IF TG_OP = 'INSERT'", "RAISE EXCEPTION 'catalog_record_must_start_active'",
            "IF NOT public.is_trusted_backend()", "RAISE EXCEPTION 'catalog_retirement_requires_trusted_backend'",
            "actor := public.session_actor_user_id()", "RAISE EXCEPTION 'catalog_retirement_requires_system_administrator'",
            "RAISE EXCEPTION 'catalog_retirement_is_fixed'", "NEW.\"RetiredAt\" := now();", "NEW.\"RetiredAt\" := NULL;",
        }.Select(marker => function.IndexOf(marker, StringComparison.Ordinal)).ToList();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order(), positions);
        Assert.Contains("current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'", function, StringComparison.Ordinal);
        Assert.Contains("account.\"UserID\" = actor AND account.\"Role\" = 'Admin' AND account.\"AccountStatus\" = 'Active'", function, StringComparison.Ordinal);
        Assert.Contains("SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp", function, StringComparison.Ordinal);
    }

    [Fact]
    public void Hard_deletion_and_truncation_are_refused_on_every_catalog_table_for_every_login()
    {
        var sql = Squash(Code(ApplyScript()));

        foreach (var (prefix, table) in TriggerPrefixes.Zip(new[] { "Foods", "Meals", "Restaurants", "RestaurantDishes" }))
        {
            Assert.Contains($"CREATE TRIGGER {prefix}_no_delete BEFORE DELETE ON public.\"{table}\" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_delete();", sql, StringComparison.Ordinal);
            Assert.Contains($"CREATE TRIGGER {prefix}_no_truncate BEFORE TRUNCATE ON public.\"{table}\" FOR EACH STATEMENT EXECUTE FUNCTION public.protect_catalog_delete();", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE public.\"{table}\" ENABLE ALWAYS TRIGGER {prefix}_no_delete;", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE public.\"{table}\" ENABLE ALWAYS TRIGGER {prefix}_no_truncate;", sql, StringComparison.Ordinal);
        }

        var function = Squash(Between(Code(ApplyScript()), "FUNCTION public.protect_catalog_delete()", "$$;"));
        Assert.Contains("BEGIN RAISE EXCEPTION 'catalog_records_are_never_deleted'", function, StringComparison.Ordinal);
        Assert.DoesNotContain("RETURN NEW", function, StringComparison.Ordinal);
        Assert.DoesNotContain("RETURN OLD", function, StringComparison.Ordinal);
        Assert.DoesNotContain("is_trusted_backend", function, StringComparison.Ordinal);
    }

    [Fact]
    public void New_recommendations_never_offer_retired_meals_dishes_or_dishes_of_retired_restaurants()
    {
        var sql = Squash(Code(ApplyScript()));

        Assert.Contains("CREATE TRIGGER meal_options_offer_active BEFORE INSERT OR UPDATE OF \"MealID\" ON public.\"MealOptions\"", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER restaurant_slot_options_offer_active BEFORE INSERT OR UPDATE OF \"DishID\" ON public.\"RestaurantSlotOptions\"", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER meal_slots_offer_active BEFORE INSERT OR UPDATE OF \"SelectedMealID\", \"SelectedDishID\" ON public.\"MealSlots\"", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE public.\"MealOptions\" ENABLE ALWAYS TRIGGER meal_options_offer_active;", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE public.\"RestaurantSlotOptions\" ENABLE ALWAYS TRIGGER restaurant_slot_options_offer_active;", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE public.\"MealSlots\" ENABLE ALWAYS TRIGGER meal_slots_offer_active;", sql, StringComparison.Ordinal);

        var function = Squash(Between(Code(ApplyScript()), "FUNCTION public.protect_catalog_offer()", "$$;"));
        Assert.Contains("RAISE EXCEPTION 'catalog_meal_is_retired'", function, StringComparison.Ordinal);
        // FR-077 Part 9D: an active meal with a retired ingredient is not newly offered or selected; its ingredient
        // foods are share-locked before the check, and only a new or changed reference is checked.
        Assert.Contains("RAISE EXCEPTION 'catalog_meal_has_retired_ingredient'", function, StringComparison.Ordinal);
        Assert.Contains("WHERE ingredient.\"MealID\" = meal_id FOR SHARE OF food;", function, StringComparison.Ordinal);
        Assert.Contains("WHERE ingredient.\"MealID\" = meal_id AND food.\"CatalogStatus\" IS DISTINCT FROM 'Active'", function, StringComparison.Ordinal);
        Assert.True(function.IndexOf("FOR SHARE OF food;", StringComparison.Ordinal) < function.IndexOf("catalog_meal_has_retired_ingredient", StringComparison.Ordinal));
        Assert.True(function.IndexOf("IF meal_id IS NOT NULL THEN", StringComparison.Ordinal) < function.IndexOf("catalog_meal_has_retired_ingredient", StringComparison.Ordinal));
        Assert.Contains("prosrc LIKE '%catalog_meal_has_retired_ingredient%'", Code(ApplyScript()), StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'catalog_dish_is_retired'", function, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'catalog_restaurant_is_retired'", function, StringComparison.Ordinal);
        Assert.Contains("JOIN public.\"Restaurants\" AS restaurant ON restaurant.\"RestaurantID\" = dish.\"RestaurantID\"", function, StringComparison.Ordinal);
        Assert.Contains("FOR SHARE OF dish, restaurant;", function, StringComparison.Ordinal);
        // Only a new or changed reference is checked, so existing plan history is never refused.
        Assert.Contains("TG_OP = 'INSERT' OR NEW.\"MealID\" IS DISTINCT FROM OLD.\"MealID\"", function, StringComparison.Ordinal);
        Assert.Contains("NEW.\"SelectedDishID\" IS DISTINCT FROM OLD.\"SelectedDishID\"", function, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_script_revokes_function_access_and_never_grants_or_changes_policies()
    {
        var sql = Code(ApplyScript());

        foreach (var name in new[] { "protect_catalog_retirement", "protect_catalog_delete", "protect_catalog_offer", "protect_catalog_food_reference", "protect_catalog_dish_restaurant" })
        {
            Assert.Contains($"REVOKE ALL ON FUNCTION public.{name}() FROM PUBLIC;", sql, StringComparison.Ordinal);
            Assert.Contains($"EXECUTE format('REVOKE ALL ON FUNCTION public.{name}() FROM %I', client_role);", sql, StringComparison.Ordinal);
        }

        Assert.Equal(5, Count(Squash(sql), "SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp"));
        Assert.DoesNotMatch(new Regex(@"\bGRANT\b"), sql);
        Assert.DoesNotMatch(new Regex(@"\b(CREATE|ALTER|DROP)\s+POLICY\b"), sql);
        Assert.DoesNotContain("DISABLE TRIGGER", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FUNCTION public.is_trusted_backend", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FUNCTION public.protect_user_account_status", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FUNCTION public.protect_admin_audit_entry", sql, StringComparison.Ordinal);
        Assert.Contains("Remaining limitation", ApplyScript(), StringComparison.Ordinal);
        Assert.Contains("Interaction with the application (FR-077 Part 9D)", ApplyScript(), StringComparison.Ordinal);
    }

    [Fact]
    public void Rollback_requires_confirmation_when_records_are_retired_and_keeps_other_values()
    {
        var sql = Code(File.ReadAllText(FindFile("Scripts", "RollbackCatalogRetirement.sql")));

        Assert.Equal(1, Count(sql, "BEGIN;"));
        Assert.Equal(1, Count(sql, "COMMIT;"));
        Assert.Contains("current_setting('smartnutrition.fr077_discard_catalog_retirements', true) IS DISTINCT FROM 'yes'", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("DROP ", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("fr077_discard_catalog_retirements", StringComparison.Ordinal) < sql.IndexOf("DROP TRIGGER", StringComparison.Ordinal));
        Assert.Contains("'fr077 catalog rollback: catalog rows changed'", sql, StringComparison.Ordinal);
        Assert.Contains("'fr077 catalog rollback: plan rows changed'", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(DELETE\s+FROM|INSERT\s+INTO\s+public|UPDATE\s+public|GRANT|POLICY)\b"), sql);
        Assert.Equal(19, Count(sql, "DROP TRIGGER IF EXISTS"));
        Assert.Equal(5, Count(sql, "DROP FUNCTION IF EXISTS"));
        Assert.Equal(8, Count(sql, "DROP COLUMN IF EXISTS"));
        Assert.DoesNotContain("AdminAuditLog", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("protect_user_account_status", sql, StringComparison.Ordinal);
    }

    private static string ApplyScript() => File.ReadAllText(FindFile("Scripts", "ApplyCatalogRetirement.sql"));

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start);
        var to = text.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to > from, end);
        return text[from..to];
    }

    private static string Squash(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Code(string sql) => Regex.Replace(sql.Replace("\r\n", "\n", StringComparison.Ordinal), "--[^\n]*", string.Empty);

    private static int Count(string text, string value) => Regex.Matches(text, Regex.Escape(value)).Count;

    private static string FindFile(string folder, string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, folder, fileName);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(fileName);
    }

    private static ApplicationDbContext OfflineContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(
                "Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline",
                npgsql => npgsql.SetPostgresVersion(14, 0))
            .Options);
}
