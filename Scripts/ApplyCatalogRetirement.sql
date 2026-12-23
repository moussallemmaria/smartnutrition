-- FR-077 System Administration, Part 9A: catalog retirement on Foods, Meals (recipes), Restaurants and RestaurantDishes.
-- Docs/implementation/system-administration-fr077.md (to be written after verification).
--
-- Deployment order (isolated project oyfkgluxjnflnppkijyb only, never the shared or production project):
--   1. Stop the API and the background workers. This script refuses while any session of smartnutrition_trusted
--      or smartnutrition_api is connected.
--   2. Run this script once as the database owner (postgres) with psql -v ON_ERROR_STOP=1. It is one transaction:
--      either everything below is applied, or nothing is.
--   3. Start the FR-077 API build. This API build must not run without this schema: its EF model maps the two new
--      columns of each catalog table, so every catalog query fails until they exist.
-- Re-running the script after a successful application changes nothing and passes its checks again; existing
-- retirements are kept (ADD COLUMN IF NOT EXISTS, constraints added only when missing).
--
-- Preconditions (checked first; on any failure nothing is changed):
--   - public.is_trusted_backend(), public.session_actor_user_id() and the seven tables below exist;
--   - FR-077 Part 5 account suspension (Users.AccountStatus, users_protect_account_status ENABLE ALWAYS) is
--     installed: the retirement check accepts only an active System Administrator;
--   - the FR-077 audit log (Scripts/ApplyAdminAuditLog.sql) is installed with both triggers ENABLE ALWAYS.
--   None of them is changed by this script.
--
-- What it does:
--   1. Each catalog table gains CatalogStatus (Active or Retired, NOT NULL, default Active: every existing record
--      becomes Active without any other value changing) and RetiredAt. CK_<table>_Retirement: Retired always
--      carries RetiredAt, Active never does. Index IX_<table>_CatalogStatus. Who retired a record is recorded by
--      the FR-077 audit log entry written in the same transaction (no new reference to Users, so account deletion
--      is unaffected).
--   2. protect_catalog_retirement (SECURITY DEFINER, fixed search_path), trigger <table>_protect_retirement,
--      ENABLE ALWAYS:
--        INSERT: every new catalog record starts Active, for every login;
--        UPDATE that changes CatalogStatus or RetiredAt: only the trusted backend, for a declared actor
--        (smartnutrition.actor_user_id, actor_role Admin) whose stored role is Admin and whose account is Active.
--        Retired -> Retired may not rewrite RetiredAt. Retiring sets RetiredAt := now() (client values are
--        ignored); returning a record to Active clears it.
--      Other columns are not restricted by this trigger (catalog editing is FR-077 Part 9B).
--   3. protect_catalog_delete, triggers <table>_no_delete (BEFORE DELETE, each row) and <table>_no_truncate
--      (BEFORE TRUNCATE), ENABLE ALWAYS: catalog records are retired, never deleted, by every login, including
--      the cascades of the existing foreign keys. Link rows (ingredients, allergens, preferences, cuisines,
--      favourites) are not catalog records and keep their current behaviour.
--   4. protect_catalog_offer, triggers on MealOptions, RestaurantSlotOptions and MealSlots, ENABLE ALWAYS: a new
--      recommendation or a newly selected meal or dish may not reference a retired meal, an active meal with a
--      retired ingredient food (FR-077 Part 9D decision), a retired dish or a dish whose restaurant is retired.
--      Existing plan, option and log rows are never checked or changed, so history is kept. The meal, its ingredient
--      foods, the dish and the restaurant rows are share-locked so a concurrent retirement cannot slip in.
--   4b. protect_catalog_food_reference (FR-077 Part 9B rule), triggers on FoodLogItems, GroceryListItems and
--      MealIngredients, ENABLE ALWAYS: a new or changed FoodID may not reference a retired food. Existing rows are
--      never checked or changed. (There is no food favourites table; meal favourites follow the meal rules.)
--   4c. protect_catalog_dish_restaurant (FR-077 Part 9E decision), trigger on RestaurantDishes, ENABLE ALWAYS: an
--      Active dish may not be created, reactivated or moved under a retired restaurant. The restaurant row is
--      share-locked before its status is read, so a concurrent restaurant retirement either commits first (and the
--      dish is refused) or waits for the dish change. Retiring a dish and editing an existing dish without changing
--      its status or restaurant are never checked, so existing dishes of a retired restaurant keep their status.
--   5. EXECUTE on the five functions is revoked from PUBLIC and every client and API role. Table privileges,
--      row-level security policies and foreign keys are not changed.
--   6. Verifies the result: every existing catalog, link, plan and log value unchanged, every existing record
--      Active, policies, privileges, foreign keys, existing triggers and protection functions unchanged.
-- It does not change any FR-068 to FR-077 Part 8 object or __EFMigrationsHistory. No row is created.
-- Rollback: Scripts/RollbackCatalogRetirement.sql.
--
-- Interaction with the application (FR-077 Part 9D): plan generation, swaps, adaptive plans and restriction updates
-- offer only active meals without retired ingredients and active dishes of active restaurants, and a new selection
-- of anything else is refused with 409, so these triggers refuse only a race (a record retired while a request
-- runs); the API answers that refusal with 409 (CatalogRetirementRefusalFilter) and nothing is saved.
--
-- Remaining limitation (as for the audit log): the table owner can still alter or drop the schema itself (for
-- example DISABLE TRIGGER or DROP COLUMN), and a superuser can bypass any trigger. The migration guard and this
-- script's verification detect a trigger that is missing or no longer ENABLE ALWAYS.

BEGIN;

SET LOCAL lock_timeout = '10s';

-- 0a. The API and the workers must be stopped.
DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr077 catalog: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
END
$api_stopped$;

-- 0b. Preconditions.
DO $preconditions$
DECLARE
    problems text := '';
    required_table text;
BEGIN
    IF to_regprocedure('public.is_trusted_backend()') IS NULL THEN problems := problems || 'is_trusted_backend(); '; END IF;
    IF to_regprocedure('public.session_actor_user_id()') IS NULL THEN problems := problems || 'session_actor_user_id(); '; END IF;
    FOREACH required_table IN ARRAY ARRAY['Users', 'Foods', 'Meals', 'Restaurants', 'RestaurantDishes', 'MealOptions',
                                         'RestaurantSlotOptions', 'MealSlots', 'FoodAllergens', 'DishAllergens', 'MealIngredients',
                                         'FoodLogItems', 'GroceryListItems']
    LOOP
        IF to_regclass(format('public.%I', required_table)) IS NULL THEN problems := problems || required_table || '; '; END IF;
    END LOOP;
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'AccountStatus'
    ) OR NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'users_protect_account_status' AND tgrelid = to_regclass('public."Users"')
          AND tgenabled = 'A' AND NOT tgisinternal
    ) THEN
        problems := problems || 'FR-077 account suspension (Scripts/ApplyUserAccountSuspension.sql); ';
    END IF;
    IF to_regclass('public."AdminAuditLog"') IS NULL
       OR (SELECT count(*) FROM pg_trigger
           WHERE tgrelid = to_regclass('public."AdminAuditLog"') AND NOT tgisinternal AND tgenabled = 'A'
             AND tgname IN ('admin_audit_log_protect', 'admin_audit_log_no_truncate')) <> 2 THEN
        problems := problems || 'FR-077 audit log with ENABLE ALWAYS triggers (Scripts/ApplyAdminAuditLog.sql); ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 catalog: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

-- 0c. Fingerprints of everything that must not change, computed under the locks before any change. Catalog rows
-- are hashed without the two new columns, so the hash is comparable before and after they exist.
LOCK TABLE public."Foods", public."Meals", public."Restaurants", public."RestaurantDishes" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."MealOptions", public."RestaurantSlotOptions", public."MealSlots" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."FoodAllergens", public."DishAllergens" IN SHARE MODE;
LOCK TABLE public."MealIngredients", public."FoodLogItems", public."GroceryListItems" IN ACCESS EXCLUSIVE MODE;

CREATE TEMP TABLE fr077_catalog_fingerprint (name text NOT NULL, value text) ON COMMIT DROP;
CREATE TEMP TABLE fr077_catalog_state_before (state_hash text NOT NULL) ON COMMIT DROP;

CREATE FUNCTION pg_temp.fr077_catalog_fingerprints()
RETURNS TABLE (name text, value text)
LANGUAGE sql
AS $fingerprints$
    SELECT 'Foods', md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."FoodID"), '')) || count(*) FROM public."Foods" AS t
    UNION ALL SELECT 'Meals', md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."MealID"), '')) || count(*) FROM public."Meals" AS t
    UNION ALL SELECT 'Restaurants', md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."RestaurantID"), '')) || count(*) FROM public."Restaurants" AS t
    UNION ALL SELECT 'RestaurantDishes', md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."DishID"), '')) || count(*) FROM public."RestaurantDishes" AS t
    UNION ALL SELECT 'MealOptions', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY to_jsonb(t)::text), '')) || count(*) FROM public."MealOptions" AS t
    UNION ALL SELECT 'RestaurantSlotOptions', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY to_jsonb(t)::text), '')) || count(*) FROM public."RestaurantSlotOptions" AS t
    UNION ALL SELECT 'MealSlots', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY t."SlotID"), '')) || count(*) FROM public."MealSlots" AS t
    UNION ALL SELECT 'FoodAllergens', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY to_jsonb(t)::text), '')) || count(*) FROM public."FoodAllergens" AS t
    UNION ALL SELECT 'DishAllergens', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY to_jsonb(t)::text), '')) || count(*) FROM public."DishAllergens" AS t
    UNION ALL SELECT 'MealIngredients', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY to_jsonb(t)::text), '')) || count(*) FROM public."MealIngredients" AS t
    UNION ALL SELECT 'FoodLogItems', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY to_jsonb(t)::text), '')) || count(*) FROM public."FoodLogItems" AS t
    UNION ALL SELECT 'GroceryListItems', md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY to_jsonb(t)::text), '')) || count(*) FROM public."GroceryListItems" AS t
    -- Every foreign key that references or belongs to a catalog table (historical references included).
    UNION ALL SELECT 'foreign keys', md5(coalesce(string_agg(format('%s:%s:%s', c.conrelid::regclass, c.conname, pg_get_constraintdef(c.oid)), ',' ORDER BY c.conrelid::regclass::text, c.conname), ''))
        FROM pg_constraint AS c
        WHERE c.contype = 'f'
          AND (c.confrelid IN ('public."Foods"'::regclass, 'public."Meals"'::regclass, 'public."Restaurants"'::regclass, 'public."RestaurantDishes"'::regclass)
               OR c.conrelid IN ('public."Foods"'::regclass, 'public."Meals"'::regclass, 'public."Restaurants"'::regclass, 'public."RestaurantDishes"'::regclass))
    UNION ALL SELECT 'policies', md5(coalesce(string_agg(format('%s:%s:%s:%s:%s:%s', p.polrelid::regclass, p.polname, p.polcmd, p.polroles::text, pg_get_expr(p.polqual, p.polrelid), pg_get_expr(p.polwithcheck, p.polrelid)), ',' ORDER BY p.polrelid::regclass::text, p.polname), ''))
        FROM pg_policy AS p
        WHERE p.polrelid IN ('public."Foods"'::regclass, 'public."Meals"'::regclass, 'public."Restaurants"'::regclass, 'public."RestaurantDishes"'::regclass,
                             'public."MealOptions"'::regclass, 'public."RestaurantSlotOptions"'::regclass, 'public."MealSlots"'::regclass,
                             'public."MealIngredients"'::regclass, 'public."FoodLogItems"'::regclass, 'public."GroceryListItems"'::regclass)
    UNION ALL SELECT 'privileges and rls', md5(coalesce(string_agg(format('%s:%s:%s:%s', c.oid::regclass, c.relacl, c.relrowsecurity, c.relforcerowsecurity), ',' ORDER BY c.oid::regclass::text), ''))
        FROM pg_class AS c
        WHERE c.oid IN ('public."Foods"'::regclass, 'public."Meals"'::regclass, 'public."Restaurants"'::regclass, 'public."RestaurantDishes"'::regclass,
                        'public."MealOptions"'::regclass, 'public."RestaurantSlotOptions"'::regclass, 'public."MealSlots"'::regclass,
                             'public."MealIngredients"'::regclass, 'public."FoodLogItems"'::regclass, 'public."GroceryListItems"'::regclass)
    -- Existing triggers on these tables (the ones this script installs are excluded).
    UNION ALL SELECT 'existing triggers', md5(coalesce(string_agg(format('%s:%s:%s', t.tgrelid::regclass, t.tgname, t.tgenabled), ',' ORDER BY t.tgrelid::regclass::text, t.tgname), ''))
        FROM pg_trigger AS t
        WHERE NOT t.tgisinternal
          AND t.tgrelid IN ('public."Foods"'::regclass, 'public."Meals"'::regclass, 'public."Restaurants"'::regclass, 'public."RestaurantDishes"'::regclass,
                            'public."MealOptions"'::regclass, 'public."RestaurantSlotOptions"'::regclass, 'public."MealSlots"'::regclass,
                             'public."MealIngredients"'::regclass, 'public."FoodLogItems"'::regclass, 'public."GroceryListItems"'::regclass)
          AND t.tgname NOT IN ('foods_protect_retirement', 'foods_no_delete', 'foods_no_truncate',
                               'meals_protect_retirement', 'meals_no_delete', 'meals_no_truncate',
                               'restaurants_protect_retirement', 'restaurants_no_delete', 'restaurants_no_truncate',
                               'restaurant_dishes_protect_retirement', 'restaurant_dishes_no_delete', 'restaurant_dishes_no_truncate',
                               'meal_options_offer_active', 'restaurant_slot_options_offer_active', 'meal_slots_offer_active',
                               'food_log_items_food_active', 'grocery_list_items_food_active', 'meal_ingredients_food_active',
                               'restaurant_dishes_restaurant_active')
    UNION ALL SELECT 'protection functions', md5(coalesce(string_agg(pg_get_functiondef(p.oid), ',' ORDER BY p.proname), ''))
        FROM pg_proc AS p
        WHERE p.pronamespace = 'public'::regnamespace
          AND p.proname IN ('is_trusted_backend', 'session_actor_user_id', 'is_admin', 'protect_user_account_status',
                            'protect_user_role', 'protect_admin_audit_entry', 'admin_audit_has_sensitive_key')
    UNION ALL SELECT 'audit log', md5(coalesce(string_agg(to_jsonb(entry)::text, ',' ORDER BY entry."AuditEntryID"), '')) || count(*)
        FROM public."AdminAuditLog" AS entry;
$fingerprints$;

INSERT INTO fr077_catalog_fingerprint SELECT * FROM pg_temp.fr077_catalog_fingerprints();

-- A re-run keeps existing retirements: fingerprint them when the columns already exist.
DO $state_before$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Foods' AND column_name = 'CatalogStatus') THEN
        EXECUTE 'INSERT INTO fr077_catalog_state_before SELECT md5('
             || '(SELECT coalesce(string_agg(format(''%s:%s:%s'', "FoodID", "CatalogStatus", "RetiredAt"), '','' ORDER BY "FoodID"), '''') FROM public."Foods")'
             || ' || (SELECT coalesce(string_agg(format(''%s:%s:%s'', "MealID", "CatalogStatus", "RetiredAt"), '','' ORDER BY "MealID"), '''') FROM public."Meals")'
             || ' || (SELECT coalesce(string_agg(format(''%s:%s:%s'', "RestaurantID", "CatalogStatus", "RetiredAt"), '','' ORDER BY "RestaurantID"), '''') FROM public."Restaurants")'
             || ' || (SELECT coalesce(string_agg(format(''%s:%s:%s'', "DishID", "CatalogStatus", "RetiredAt"), '','' ORDER BY "DishID"), '''') FROM public."RestaurantDishes"))';
    END IF;
END
$state_before$;

-- 1. Columns, constraints and indexes.
ALTER TABLE public."Foods" ADD COLUMN IF NOT EXISTS "CatalogStatus" character varying(20) NOT NULL DEFAULT 'Active';
ALTER TABLE public."Foods" ADD COLUMN IF NOT EXISTS "RetiredAt" timestamp with time zone NULL;
ALTER TABLE public."Meals" ADD COLUMN IF NOT EXISTS "CatalogStatus" character varying(20) NOT NULL DEFAULT 'Active';
ALTER TABLE public."Meals" ADD COLUMN IF NOT EXISTS "RetiredAt" timestamp with time zone NULL;
ALTER TABLE public."Restaurants" ADD COLUMN IF NOT EXISTS "CatalogStatus" character varying(20) NOT NULL DEFAULT 'Active';
ALTER TABLE public."Restaurants" ADD COLUMN IF NOT EXISTS "RetiredAt" timestamp with time zone NULL;
ALTER TABLE public."RestaurantDishes" ADD COLUMN IF NOT EXISTS "CatalogStatus" character varying(20) NOT NULL DEFAULT 'Active';
ALTER TABLE public."RestaurantDishes" ADD COLUMN IF NOT EXISTS "RetiredAt" timestamp with time zone NULL;

DO $constraints$
DECLARE
    catalog_table text;
BEGIN
    FOREACH catalog_table IN ARRAY ARRAY['Foods', 'Meals', 'Restaurants', 'RestaurantDishes']
    LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = format('public.%I', catalog_table)::regclass
                       AND conname = format('CK_%s_CatalogStatus', catalog_table)) THEN
            EXECUTE format('ALTER TABLE public.%I ADD CONSTRAINT %I CHECK ("CatalogStatus" IN (''Active'', ''Retired''))',
                           catalog_table, format('CK_%s_CatalogStatus', catalog_table));
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = format('public.%I', catalog_table)::regclass
                       AND conname = format('CK_%s_Retirement', catalog_table)) THEN
            EXECUTE format('ALTER TABLE public.%I ADD CONSTRAINT %I CHECK (("CatalogStatus" = ''Active'' AND "RetiredAt" IS NULL) OR ("CatalogStatus" = ''Retired'' AND "RetiredAt" IS NOT NULL))',
                           catalog_table, format('CK_%s_Retirement', catalog_table));
        END IF;
    END LOOP;
END
$constraints$;

CREATE INDEX IF NOT EXISTS "IX_Foods_CatalogStatus" ON public."Foods" ("CatalogStatus");
CREATE INDEX IF NOT EXISTS "IX_Meals_CatalogStatus" ON public."Meals" ("CatalogStatus");
CREATE INDEX IF NOT EXISTS "IX_Restaurants_CatalogStatus" ON public."Restaurants" ("CatalogStatus");
CREATE INDEX IF NOT EXISTS "IX_RestaurantDishes_CatalogStatus" ON public."RestaurantDishes" ("CatalogStatus");

-- 2. Retirement status protection.
CREATE OR REPLACE FUNCTION public.protect_catalog_retirement()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    actor uuid;
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF NEW."CatalogStatus" IS DISTINCT FROM 'Active' OR NEW."RetiredAt" IS NOT NULL THEN
            RAISE EXCEPTION 'catalog_record_must_start_active';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW."CatalogStatus" IS NOT DISTINCT FROM OLD."CatalogStatus"
       AND NEW."RetiredAt" IS NOT DISTINCT FROM OLD."RetiredAt" THEN
        RETURN NEW;
    END IF;

    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'catalog_retirement_requires_trusted_backend';
    END IF;

    actor := public.session_actor_user_id();
    IF actor IS NULL
       OR current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'
       OR NOT EXISTS (SELECT 1 FROM public."Users" AS account
                      WHERE account."UserID" = actor AND account."Role" = 'Admin' AND account."AccountStatus" = 'Active') THEN
        RAISE EXCEPTION 'catalog_retirement_requires_system_administrator';
    END IF;

    IF NEW."CatalogStatus" = 'Retired' THEN
        IF OLD."CatalogStatus" = 'Retired' THEN
            RAISE EXCEPTION 'catalog_retirement_is_fixed';
        END IF;
        NEW."RetiredAt" := now();
    ELSIF NEW."CatalogStatus" = 'Active' THEN
        NEW."RetiredAt" := NULL;
    END IF;
    -- Any other status is refused by CK_<table>_CatalogStatus.

    RETURN NEW;
END;
$$;

-- 3. No hard deletion, by any login, including foreign-key cascades.
CREATE OR REPLACE FUNCTION public.protect_catalog_delete()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION 'catalog_records_are_never_deleted'
        USING DETAIL = format('%s records are retired, not deleted.', TG_TABLE_NAME);
END;
$$;

-- 4. New recommendations and selections offer active records only.
CREATE OR REPLACE FUNCTION public.protect_catalog_offer()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    meal_id uuid;
    dish_id uuid;
    meal_status text;
    dish_status text;
    restaurant_status text;
BEGIN
    IF TG_TABLE_NAME = 'MealOptions' THEN
        IF TG_OP = 'INSERT' OR NEW."MealID" IS DISTINCT FROM OLD."MealID" THEN
            meal_id := NEW."MealID";
        END IF;
    ELSIF TG_TABLE_NAME = 'RestaurantSlotOptions' THEN
        IF TG_OP = 'INSERT' OR NEW."DishID" IS DISTINCT FROM OLD."DishID" THEN
            dish_id := NEW."DishID";
        END IF;
    ELSIF TG_TABLE_NAME = 'MealSlots' THEN
        IF NEW."SelectedMealID" IS NOT NULL AND (TG_OP = 'INSERT' OR NEW."SelectedMealID" IS DISTINCT FROM OLD."SelectedMealID") THEN
            meal_id := NEW."SelectedMealID";
        END IF;
        IF NEW."SelectedDishID" IS NOT NULL AND (TG_OP = 'INSERT' OR NEW."SelectedDishID" IS DISTINCT FROM OLD."SelectedDishID") THEN
            dish_id := NEW."SelectedDishID";
        END IF;
    END IF;

    IF meal_id IS NOT NULL THEN
        SELECT meal."CatalogStatus" INTO meal_status
        FROM public."Meals" AS meal WHERE meal."MealID" = meal_id
        FOR SHARE;
        IF meal_status IS DISTINCT FROM 'Active' AND meal_status IS NOT NULL THEN
            RAISE EXCEPTION 'catalog_meal_is_retired';
        END IF;

        -- FR-077 Part 9D: an active meal with a retired ingredient food is not offered or newly selected either.
        -- The ingredient foods are share-locked first so none can be retired before this transaction ends.
        PERFORM 1
        FROM public."MealIngredients" AS ingredient
        JOIN public."Foods" AS food ON food."FoodID" = ingredient."FoodID"
        WHERE ingredient."MealID" = meal_id
        FOR SHARE OF food;
        IF EXISTS (
            SELECT 1
            FROM public."MealIngredients" AS ingredient
            JOIN public."Foods" AS food ON food."FoodID" = ingredient."FoodID"
            WHERE ingredient."MealID" = meal_id AND food."CatalogStatus" IS DISTINCT FROM 'Active'
        ) THEN
            RAISE EXCEPTION 'catalog_meal_has_retired_ingredient';
        END IF;
    END IF;

    IF dish_id IS NOT NULL THEN
        SELECT dish."CatalogStatus", restaurant."CatalogStatus" INTO dish_status, restaurant_status
        FROM public."RestaurantDishes" AS dish
        JOIN public."Restaurants" AS restaurant ON restaurant."RestaurantID" = dish."RestaurantID"
        WHERE dish."DishID" = dish_id
        FOR SHARE OF dish, restaurant;
        IF dish_status IS DISTINCT FROM 'Active' AND dish_status IS NOT NULL THEN
            RAISE EXCEPTION 'catalog_dish_is_retired';
        END IF;
        IF restaurant_status IS DISTINCT FROM 'Active' AND restaurant_status IS NOT NULL THEN
            RAISE EXCEPTION 'catalog_restaurant_is_retired';
        END IF;
    END IF;
    -- A missing meal or dish is refused by the existing foreign keys.

    RETURN NEW;
END;
$$;

-- 4b. New food references (food logs, grocery items, meal ingredients) name active foods only.
CREATE OR REPLACE FUNCTION public.protect_catalog_food_reference()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    food_status text;
BEGIN
    IF NEW."FoodID" IS NULL OR (TG_OP = 'UPDATE' AND NEW."FoodID" IS NOT DISTINCT FROM OLD."FoodID") THEN
        RETURN NEW;
    END IF;

    SELECT food."CatalogStatus" INTO food_status
    FROM public."Foods" AS food WHERE food."FoodID" = NEW."FoodID"
    FOR SHARE;
    IF food_status IS DISTINCT FROM 'Active' AND food_status IS NOT NULL THEN
        RAISE EXCEPTION 'catalog_food_is_retired';
    END IF;
    -- A missing food is refused by the existing foreign keys.

    RETURN NEW;
END;
$$;

-- 4c. An Active dish is created, reactivated or moved only under an active restaurant (FR-077 Part 9E).
CREATE OR REPLACE FUNCTION public.protect_catalog_dish_restaurant()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    restaurant_status text;
BEGIN
    -- Retiring a dish, or a retired dish staying retired, is never refused.
    IF NEW."CatalogStatus" IS DISTINCT FROM 'Active' THEN
        RETURN NEW;
    END IF;
    -- An existing active dish that keeps its restaurant (for example an edit of its menu values) is not checked.
    IF TG_OP = 'UPDATE'
       AND OLD."CatalogStatus" IS NOT DISTINCT FROM 'Active'
       AND NEW."RestaurantID" IS NOT DISTINCT FROM OLD."RestaurantID" THEN
        RETURN NEW;
    END IF;

    -- FOR SHARE conflicts with the row lock of a restaurant retirement (the foreign key's FOR KEY SHARE does not).
    SELECT restaurant."CatalogStatus" INTO restaurant_status
    FROM public."Restaurants" AS restaurant WHERE restaurant."RestaurantID" = NEW."RestaurantID"
    FOR SHARE;
    IF restaurant_status IS DISTINCT FROM 'Active' AND restaurant_status IS NOT NULL THEN
        RAISE EXCEPTION 'catalog_restaurant_is_retired';
    END IF;
    -- A missing restaurant is refused by the existing foreign key.

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS foods_protect_retirement ON public."Foods";
CREATE TRIGGER foods_protect_retirement BEFORE INSERT OR UPDATE ON public."Foods" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_retirement();
DROP TRIGGER IF EXISTS foods_no_delete ON public."Foods";
CREATE TRIGGER foods_no_delete BEFORE DELETE ON public."Foods" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_delete();
DROP TRIGGER IF EXISTS foods_no_truncate ON public."Foods";
CREATE TRIGGER foods_no_truncate BEFORE TRUNCATE ON public."Foods" FOR EACH STATEMENT EXECUTE FUNCTION public.protect_catalog_delete();

DROP TRIGGER IF EXISTS meals_protect_retirement ON public."Meals";
CREATE TRIGGER meals_protect_retirement BEFORE INSERT OR UPDATE ON public."Meals" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_retirement();
DROP TRIGGER IF EXISTS meals_no_delete ON public."Meals";
CREATE TRIGGER meals_no_delete BEFORE DELETE ON public."Meals" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_delete();
DROP TRIGGER IF EXISTS meals_no_truncate ON public."Meals";
CREATE TRIGGER meals_no_truncate BEFORE TRUNCATE ON public."Meals" FOR EACH STATEMENT EXECUTE FUNCTION public.protect_catalog_delete();

DROP TRIGGER IF EXISTS restaurants_protect_retirement ON public."Restaurants";
CREATE TRIGGER restaurants_protect_retirement BEFORE INSERT OR UPDATE ON public."Restaurants" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_retirement();
DROP TRIGGER IF EXISTS restaurants_no_delete ON public."Restaurants";
CREATE TRIGGER restaurants_no_delete BEFORE DELETE ON public."Restaurants" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_delete();
DROP TRIGGER IF EXISTS restaurants_no_truncate ON public."Restaurants";
CREATE TRIGGER restaurants_no_truncate BEFORE TRUNCATE ON public."Restaurants" FOR EACH STATEMENT EXECUTE FUNCTION public.protect_catalog_delete();

DROP TRIGGER IF EXISTS restaurant_dishes_protect_retirement ON public."RestaurantDishes";
CREATE TRIGGER restaurant_dishes_protect_retirement BEFORE INSERT OR UPDATE ON public."RestaurantDishes" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_retirement();
DROP TRIGGER IF EXISTS restaurant_dishes_no_delete ON public."RestaurantDishes";
CREATE TRIGGER restaurant_dishes_no_delete BEFORE DELETE ON public."RestaurantDishes" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_delete();
DROP TRIGGER IF EXISTS restaurant_dishes_no_truncate ON public."RestaurantDishes";
CREATE TRIGGER restaurant_dishes_no_truncate BEFORE TRUNCATE ON public."RestaurantDishes" FOR EACH STATEMENT EXECUTE FUNCTION public.protect_catalog_delete();

DROP TRIGGER IF EXISTS meal_options_offer_active ON public."MealOptions";
CREATE TRIGGER meal_options_offer_active BEFORE INSERT OR UPDATE OF "MealID" ON public."MealOptions" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_offer();
DROP TRIGGER IF EXISTS restaurant_slot_options_offer_active ON public."RestaurantSlotOptions";
CREATE TRIGGER restaurant_slot_options_offer_active BEFORE INSERT OR UPDATE OF "DishID" ON public."RestaurantSlotOptions" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_offer();
DROP TRIGGER IF EXISTS meal_slots_offer_active ON public."MealSlots";
CREATE TRIGGER meal_slots_offer_active BEFORE INSERT OR UPDATE OF "SelectedMealID", "SelectedDishID" ON public."MealSlots" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_offer();

DROP TRIGGER IF EXISTS food_log_items_food_active ON public."FoodLogItems";
CREATE TRIGGER food_log_items_food_active BEFORE INSERT OR UPDATE OF "FoodID" ON public."FoodLogItems" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_food_reference();
DROP TRIGGER IF EXISTS grocery_list_items_food_active ON public."GroceryListItems";
CREATE TRIGGER grocery_list_items_food_active BEFORE INSERT OR UPDATE OF "FoodID" ON public."GroceryListItems" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_food_reference();
DROP TRIGGER IF EXISTS meal_ingredients_food_active ON public."MealIngredients";
CREATE TRIGGER meal_ingredients_food_active BEFORE INSERT OR UPDATE OF "FoodID" ON public."MealIngredients" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_food_reference();

DROP TRIGGER IF EXISTS restaurant_dishes_restaurant_active ON public."RestaurantDishes";
CREATE TRIGGER restaurant_dishes_restaurant_active BEFORE INSERT OR UPDATE OF "CatalogStatus", "RestaurantID" ON public."RestaurantDishes" FOR EACH ROW EXECUTE FUNCTION public.protect_catalog_dish_restaurant();

-- Fire even under session_replication_role = replica (an ordinary trigger is skipped in that mode).
ALTER TABLE public."Foods" ENABLE ALWAYS TRIGGER foods_protect_retirement;
ALTER TABLE public."Foods" ENABLE ALWAYS TRIGGER foods_no_delete;
ALTER TABLE public."Foods" ENABLE ALWAYS TRIGGER foods_no_truncate;
ALTER TABLE public."Meals" ENABLE ALWAYS TRIGGER meals_protect_retirement;
ALTER TABLE public."Meals" ENABLE ALWAYS TRIGGER meals_no_delete;
ALTER TABLE public."Meals" ENABLE ALWAYS TRIGGER meals_no_truncate;
ALTER TABLE public."Restaurants" ENABLE ALWAYS TRIGGER restaurants_protect_retirement;
ALTER TABLE public."Restaurants" ENABLE ALWAYS TRIGGER restaurants_no_delete;
ALTER TABLE public."Restaurants" ENABLE ALWAYS TRIGGER restaurants_no_truncate;
ALTER TABLE public."RestaurantDishes" ENABLE ALWAYS TRIGGER restaurant_dishes_protect_retirement;
ALTER TABLE public."RestaurantDishes" ENABLE ALWAYS TRIGGER restaurant_dishes_no_delete;
ALTER TABLE public."RestaurantDishes" ENABLE ALWAYS TRIGGER restaurant_dishes_no_truncate;
ALTER TABLE public."MealOptions" ENABLE ALWAYS TRIGGER meal_options_offer_active;
ALTER TABLE public."RestaurantSlotOptions" ENABLE ALWAYS TRIGGER restaurant_slot_options_offer_active;
ALTER TABLE public."MealSlots" ENABLE ALWAYS TRIGGER meal_slots_offer_active;
ALTER TABLE public."FoodLogItems" ENABLE ALWAYS TRIGGER food_log_items_food_active;
ALTER TABLE public."GroceryListItems" ENABLE ALWAYS TRIGGER grocery_list_items_food_active;
ALTER TABLE public."MealIngredients" ENABLE ALWAYS TRIGGER meal_ingredients_food_active;
ALTER TABLE public."RestaurantDishes" ENABLE ALWAYS TRIGGER restaurant_dishes_restaurant_active;

-- 5. Privileges: the functions only; table privileges, policies and foreign keys are unchanged.
REVOKE ALL ON FUNCTION public.protect_catalog_retirement() FROM PUBLIC;
REVOKE ALL ON FUNCTION public.protect_catalog_delete() FROM PUBLIC;
REVOKE ALL ON FUNCTION public.protect_catalog_offer() FROM PUBLIC;
REVOKE ALL ON FUNCTION public.protect_catalog_food_reference() FROM PUBLIC;
REVOKE ALL ON FUNCTION public.protect_catalog_dish_restaurant() FROM PUBLIC;
DO $revoke_clients$
DECLARE
    client_role text;
BEGIN
    FOR client_role IN
        SELECT rolname FROM pg_roles
        WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
    LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_catalog_retirement() FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_catalog_delete() FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_catalog_offer() FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_catalog_food_reference() FROM %I', client_role);
        EXECUTE format('REVOKE ALL ON FUNCTION public.protect_catalog_dish_restaurant() FROM %I', client_role);
    END LOOP;
END
$revoke_clients$;

-- 6. Verification.
DO $verify$
DECLARE
    problems text := '';
    state_before text;
    catalog_table text;
    expected record;
    client_role text;
    changed text;
BEGIN
    SELECT state_hash INTO state_before FROM fr077_catalog_state_before;

    FOREACH catalog_table IN ARRAY ARRAY['Foods', 'Meals', 'Restaurants', 'RestaurantDishes']
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM information_schema.columns AS c
            WHERE c.table_schema = 'public' AND c.table_name = catalog_table AND c.column_name = 'CatalogStatus'
              AND c.data_type = 'character varying' AND c.is_nullable = 'NO' AND c.character_maximum_length = 20
              AND c.column_default = '''Active''::character varying'
        ) THEN
            problems := problems || format('column %s.CatalogStatus; ', catalog_table);
        END IF;
        IF NOT EXISTS (
            SELECT 1 FROM information_schema.columns AS c
            WHERE c.table_schema = 'public' AND c.table_name = catalog_table AND c.column_name = 'RetiredAt'
              AND c.data_type = 'timestamp with time zone' AND c.is_nullable = 'YES' AND c.column_default IS NULL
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
        IF EXISTS (
            SELECT 1 FROM pg_attribute
            WHERE attrelid = format('public.%I', catalog_table)::regclass AND attnum > 0 AND NOT attisdropped AND attacl IS NOT NULL
        ) THEN
            problems := problems || format('%s has column-level privileges; ', catalog_table);
        END IF;
    END LOOP;

    FOR expected IN
        SELECT * FROM (VALUES ('protect_catalog_retirement'), ('protect_catalog_delete'), ('protect_catalog_offer'),
                              ('protect_catalog_food_reference'), ('protect_catalog_dish_restaurant')) AS item(name)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_proc
            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
              AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
        ) THEN
            problems := problems || format('function %s; ', expected.name);
        END IF;
        -- The offer function must be this version (it also refuses meals with retired ingredients).
        IF expected.name = 'protect_catalog_offer' AND NOT EXISTS (
            SELECT 1 FROM pg_proc
            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
              AND prosrc LIKE '%catalog_meal_has_retired_ingredient%'
        ) THEN
            problems := problems || 'function protect_catalog_offer is not the FR-077 Part 9D version; ';
        END IF;
        -- The dish-restaurant function must share-lock the restaurant before refusing a retired one.
        IF expected.name = 'protect_catalog_dish_restaurant' AND NOT EXISTS (
            SELECT 1 FROM pg_proc
            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
              AND prosrc LIKE '%FOR SHARE%' AND prosrc LIKE '%catalog_restaurant_is_retired%'
        ) THEN
            problems := problems || 'function protect_catalog_dish_restaurant is not the FR-077 Part 9E version; ';
        END IF;
        FOR client_role IN
            SELECT rolname FROM pg_roles
            WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
        LOOP
            IF has_function_privilege(client_role, format('public.%I()', expected.name), 'EXECUTE') THEN
                problems := problems || format('%s can execute %s; ', client_role, expected.name);
            END IF;
        END LOOP;
    END LOOP;

    FOR expected IN
        SELECT * FROM (VALUES
            ('foods_protect_retirement', 'public."Foods"', 'public.protect_catalog_retirement()'),
            ('foods_no_delete', 'public."Foods"', 'public.protect_catalog_delete()'),
            ('foods_no_truncate', 'public."Foods"', 'public.protect_catalog_delete()'),
            ('meals_protect_retirement', 'public."Meals"', 'public.protect_catalog_retirement()'),
            ('meals_no_delete', 'public."Meals"', 'public.protect_catalog_delete()'),
            ('meals_no_truncate', 'public."Meals"', 'public.protect_catalog_delete()'),
            ('restaurants_protect_retirement', 'public."Restaurants"', 'public.protect_catalog_retirement()'),
            ('restaurants_no_delete', 'public."Restaurants"', 'public.protect_catalog_delete()'),
            ('restaurants_no_truncate', 'public."Restaurants"', 'public.protect_catalog_delete()'),
            ('restaurant_dishes_protect_retirement', 'public."RestaurantDishes"', 'public.protect_catalog_retirement()'),
            ('restaurant_dishes_no_delete', 'public."RestaurantDishes"', 'public.protect_catalog_delete()'),
            ('restaurant_dishes_no_truncate', 'public."RestaurantDishes"', 'public.protect_catalog_delete()'),
            ('meal_options_offer_active', 'public."MealOptions"', 'public.protect_catalog_offer()'),
            ('restaurant_slot_options_offer_active', 'public."RestaurantSlotOptions"', 'public.protect_catalog_offer()'),
            ('meal_slots_offer_active', 'public."MealSlots"', 'public.protect_catalog_offer()'),
            ('food_log_items_food_active', 'public."FoodLogItems"', 'public.protect_catalog_food_reference()'),
            ('grocery_list_items_food_active', 'public."GroceryListItems"', 'public.protect_catalog_food_reference()'),
            ('meal_ingredients_food_active', 'public."MealIngredients"', 'public.protect_catalog_food_reference()'),
            ('restaurant_dishes_restaurant_active', 'public."RestaurantDishes"', 'public.protect_catalog_dish_restaurant()'),
            ('users_protect_account_status', 'public."Users"', 'public.protect_user_account_status()'),
            ('admin_audit_log_protect', 'public."AdminAuditLog"', 'public.protect_admin_audit_entry()'),
            ('admin_audit_log_no_truncate', 'public."AdminAuditLog"', 'public.protect_admin_audit_entry()')
        ) AS item(name, relation, function_signature)
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM pg_trigger
            WHERE tgname = expected.name AND tgrelid = to_regclass(expected.relation)
              AND tgfoid = to_regprocedure(expected.function_signature) AND tgenabled = 'A' AND NOT tgisinternal
        ) THEN
            problems := problems || format('trigger %s (expected ENABLE ALWAYS); ', expected.name);
        END IF;
    END LOOP;

    SELECT string_agg(before.name, ', ' ORDER BY before.name) INTO changed
    FROM fr077_catalog_fingerprint AS before
    JOIN pg_temp.fr077_catalog_fingerprints() AS now_value ON now_value.name = before.name
    WHERE now_value.value IS DISTINCT FROM before.value;
    IF changed IS NOT NULL THEN
        problems := problems || format('changed: %s; ', changed);
    END IF;

    IF state_before IS NULL THEN
        -- First installation: every existing record is Active with no retirement time.
        IF EXISTS (SELECT 1 FROM public."Foods" WHERE "CatalogStatus" <> 'Active' OR "RetiredAt" IS NOT NULL)
           OR EXISTS (SELECT 1 FROM public."Meals" WHERE "CatalogStatus" <> 'Active' OR "RetiredAt" IS NOT NULL)
           OR EXISTS (SELECT 1 FROM public."Restaurants" WHERE "CatalogStatus" <> 'Active' OR "RetiredAt" IS NOT NULL)
           OR EXISTS (SELECT 1 FROM public."RestaurantDishes" WHERE "CatalogStatus" <> 'Active' OR "RetiredAt" IS NOT NULL) THEN
            problems := problems || 'an existing catalog record is not Active; ';
        END IF;
    ELSIF md5(
            (SELECT coalesce(string_agg(format('%s:%s:%s', "FoodID", "CatalogStatus", "RetiredAt"), ',' ORDER BY "FoodID"), '') FROM public."Foods")
         || (SELECT coalesce(string_agg(format('%s:%s:%s', "MealID", "CatalogStatus", "RetiredAt"), ',' ORDER BY "MealID"), '') FROM public."Meals")
         || (SELECT coalesce(string_agg(format('%s:%s:%s', "RestaurantID", "CatalogStatus", "RetiredAt"), ',' ORDER BY "RestaurantID"), '') FROM public."Restaurants")
         || (SELECT coalesce(string_agg(format('%s:%s:%s', "DishID", "CatalogStatus", "RetiredAt"), ',' ORDER BY "DishID"), '') FROM public."RestaurantDishes")) <> state_before THEN
        problems := problems || 'existing retirements changed; ';
    END IF;

    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 catalog: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: catalog retirement and its protections are installed and verified';
END
$verify$;

COMMIT;
