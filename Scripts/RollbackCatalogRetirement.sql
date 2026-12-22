-- FR-077 Part 9A rollback: removes what Scripts/ApplyCatalogRetirement.sql installed.
-- Run as the database owner with psql -v ON_ERROR_STOP=1 after stopping the API, and only together with a return
-- to an API build without FR-077 Part 9A (this build maps the retirement columns of the catalog tables).
--
-- Refuses unless confirmed when any catalog record is Retired, because removing the columns makes it Active again:
--   psql -v ON_ERROR_STOP=1 -c "SET smartnutrition.fr077_discard_catalog_retirements = 'yes'" -f ...  (same session)
-- Every other catalog value, every link, plan and log row, the audit log and every other object are kept. Removing
-- the triggers also removes the protection against hard deletion, against offering retired records and against new
-- references to retired foods (FR-077 Part 9B) and against active dishes under retired restaurants (FR-077 Part 9E).

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $rollback$
DECLARE
    api_sessions bigint;
    retired_count bigint := 0;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid() AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr077 catalog rollback: % sessions of the API logins are connected; stop the API first; nothing changed', api_sessions;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Foods' AND column_name = 'CatalogStatus') THEN
        EXECUTE 'SELECT (SELECT count(*) FROM public."Foods" WHERE "CatalogStatus" = ''Retired'')'
             || ' + (SELECT count(*) FROM public."Meals" WHERE "CatalogStatus" = ''Retired'')'
             || ' + (SELECT count(*) FROM public."Restaurants" WHERE "CatalogStatus" = ''Retired'')'
             || ' + (SELECT count(*) FROM public."RestaurantDishes" WHERE "CatalogStatus" = ''Retired'')'
        INTO retired_count;
    END IF;
    IF retired_count > 0
       AND current_setting('smartnutrition.fr077_discard_catalog_retirements', true) IS DISTINCT FROM 'yes' THEN
        RAISE EXCEPTION 'fr077 catalog rollback: % catalog records are Retired; set smartnutrition.fr077_discard_catalog_retirements = ''yes'' in this session to make them Active again by removing the columns; nothing changed', retired_count;
    END IF;
END
$rollback$;

LOCK TABLE public."Foods", public."Meals", public."Restaurants", public."RestaurantDishes" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."MealOptions", public."RestaurantSlotOptions", public."MealSlots" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."MealIngredients", public."FoodLogItems", public."GroceryListItems" IN ACCESS EXCLUSIVE MODE;

CREATE TEMP TABLE fr077_catalog_rollback_before ON COMMIT DROP AS
SELECT
    (SELECT md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."FoodID"), '')) || count(*) FROM public."Foods" AS t) AS foods,
    (SELECT md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."MealID"), '')) || count(*) FROM public."Meals" AS t) AS meals,
    (SELECT md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."RestaurantID"), '')) || count(*) FROM public."Restaurants" AS t) AS restaurants,
    (SELECT md5(coalesce(string_agg((to_jsonb(t) - 'CatalogStatus' - 'RetiredAt')::text, ',' ORDER BY t."DishID"), '')) || count(*) FROM public."RestaurantDishes" AS t) AS dishes,
    (SELECT count(*) FROM public."MealOptions") AS meal_options,
    (SELECT count(*) FROM public."RestaurantSlotOptions") AS dish_options,
    (SELECT count(*) FROM public."MealSlots") AS slots;

DROP TRIGGER IF EXISTS restaurant_dishes_restaurant_active ON public."RestaurantDishes";
DROP TRIGGER IF EXISTS meal_ingredients_food_active ON public."MealIngredients";
DROP TRIGGER IF EXISTS grocery_list_items_food_active ON public."GroceryListItems";
DROP TRIGGER IF EXISTS food_log_items_food_active ON public."FoodLogItems";
DROP TRIGGER IF EXISTS meal_slots_offer_active ON public."MealSlots";
DROP TRIGGER IF EXISTS restaurant_slot_options_offer_active ON public."RestaurantSlotOptions";
DROP TRIGGER IF EXISTS meal_options_offer_active ON public."MealOptions";
DROP TRIGGER IF EXISTS restaurant_dishes_no_truncate ON public."RestaurantDishes";
DROP TRIGGER IF EXISTS restaurant_dishes_no_delete ON public."RestaurantDishes";
DROP TRIGGER IF EXISTS restaurant_dishes_protect_retirement ON public."RestaurantDishes";
DROP TRIGGER IF EXISTS restaurants_no_truncate ON public."Restaurants";
DROP TRIGGER IF EXISTS restaurants_no_delete ON public."Restaurants";
DROP TRIGGER IF EXISTS restaurants_protect_retirement ON public."Restaurants";
DROP TRIGGER IF EXISTS meals_no_truncate ON public."Meals";
DROP TRIGGER IF EXISTS meals_no_delete ON public."Meals";
DROP TRIGGER IF EXISTS meals_protect_retirement ON public."Meals";
DROP TRIGGER IF EXISTS foods_no_truncate ON public."Foods";
DROP TRIGGER IF EXISTS foods_no_delete ON public."Foods";
DROP TRIGGER IF EXISTS foods_protect_retirement ON public."Foods";
DROP FUNCTION IF EXISTS public.protect_catalog_dish_restaurant();
DROP FUNCTION IF EXISTS public.protect_catalog_food_reference();
DROP FUNCTION IF EXISTS public.protect_catalog_offer();
DROP FUNCTION IF EXISTS public.protect_catalog_delete();
DROP FUNCTION IF EXISTS public.protect_catalog_retirement();

ALTER TABLE public."Foods" DROP CONSTRAINT IF EXISTS "CK_Foods_Retirement";
ALTER TABLE public."Foods" DROP CONSTRAINT IF EXISTS "CK_Foods_CatalogStatus";
ALTER TABLE public."Meals" DROP CONSTRAINT IF EXISTS "CK_Meals_Retirement";
ALTER TABLE public."Meals" DROP CONSTRAINT IF EXISTS "CK_Meals_CatalogStatus";
ALTER TABLE public."Restaurants" DROP CONSTRAINT IF EXISTS "CK_Restaurants_Retirement";
ALTER TABLE public."Restaurants" DROP CONSTRAINT IF EXISTS "CK_Restaurants_CatalogStatus";
ALTER TABLE public."RestaurantDishes" DROP CONSTRAINT IF EXISTS "CK_RestaurantDishes_Retirement";
ALTER TABLE public."RestaurantDishes" DROP CONSTRAINT IF EXISTS "CK_RestaurantDishes_CatalogStatus";
DROP INDEX IF EXISTS public."IX_Foods_CatalogStatus";
DROP INDEX IF EXISTS public."IX_Meals_CatalogStatus";
DROP INDEX IF EXISTS public."IX_Restaurants_CatalogStatus";
DROP INDEX IF EXISTS public."IX_RestaurantDishes_CatalogStatus";
ALTER TABLE public."Foods" DROP COLUMN IF EXISTS "RetiredAt";
ALTER TABLE public."Foods" DROP COLUMN IF EXISTS "CatalogStatus";
ALTER TABLE public."Meals" DROP COLUMN IF EXISTS "RetiredAt";
ALTER TABLE public."Meals" DROP COLUMN IF EXISTS "CatalogStatus";
ALTER TABLE public."Restaurants" DROP COLUMN IF EXISTS "RetiredAt";
ALTER TABLE public."Restaurants" DROP COLUMN IF EXISTS "CatalogStatus";
ALTER TABLE public."RestaurantDishes" DROP COLUMN IF EXISTS "RetiredAt";
ALTER TABLE public."RestaurantDishes" DROP COLUMN IF EXISTS "CatalogStatus";

DO $verify$
DECLARE
    before record;
BEGIN
    SELECT * INTO before FROM fr077_catalog_rollback_before;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public'
               AND table_name IN ('Foods', 'Meals', 'Restaurants', 'RestaurantDishes')
               AND column_name IN ('CatalogStatus', 'RetiredAt'))
       OR to_regprocedure('public.protect_catalog_retirement()') IS NOT NULL
       OR to_regprocedure('public.protect_catalog_delete()') IS NOT NULL
       OR to_regprocedure('public.protect_catalog_offer()') IS NOT NULL
       OR to_regprocedure('public.protect_catalog_food_reference()') IS NOT NULL
       OR to_regprocedure('public.protect_catalog_dish_restaurant()') IS NOT NULL THEN
        RAISE EXCEPTION 'fr077 catalog rollback: objects remain';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY t."FoodID"), '')) || count(*) FROM public."Foods" AS t) <> before.foods
       OR (SELECT md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY t."MealID"), '')) || count(*) FROM public."Meals" AS t) <> before.meals
       OR (SELECT md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY t."RestaurantID"), '')) || count(*) FROM public."Restaurants" AS t) <> before.restaurants
       OR (SELECT md5(coalesce(string_agg(to_jsonb(t)::text, ',' ORDER BY t."DishID"), '')) || count(*) FROM public."RestaurantDishes" AS t) <> before.dishes THEN
        RAISE EXCEPTION 'fr077 catalog rollback: catalog rows changed';
    END IF;
    IF (SELECT count(*) FROM public."MealOptions") <> before.meal_options
       OR (SELECT count(*) FROM public."RestaurantSlotOptions") <> before.dish_options
       OR (SELECT count(*) FROM public."MealSlots") <> before.slots THEN
        RAISE EXCEPTION 'fr077 catalog rollback: plan rows changed';
    END IF;
    RAISE NOTICE 'fr077: catalog retirement removed';
END
$verify$;

COMMIT;
