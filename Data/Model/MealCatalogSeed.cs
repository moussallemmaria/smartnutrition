namespace SmartNutrition.Data;

// FR-010 starter catalog. IDs are fixed so the seed migration is repeatable; an
// admin can add rows later. Removing a seeded row needs a migration.
//
// Nutrition values are per 100 g, rounded from common reference values
// (USDA FoodData Central style figures). They are estimates for planning, not
// lab measurements. Meal macros are computed from the ingredients below so a
// meal and its ingredients can never disagree.
//
// Dietary-preference links are derived from ingredient flags:
//   Vegetarian    no meat, poultry, fish, or shellfish
//   Vegan         vegetarian, and no dairy, egg, or honey
//   Pescatarian   no meat or poultry
//   Halal         no pork or alcohol (the catalog contains neither). Meat and poultry
//                 are assumed to be halal-sourced; this is a catalog assumption.
//   Kosher        no shellfish, and no meat or poultry together with dairy. Meat and
//                 poultry are assumed to be kosher-sourced; this is a catalog assumption.
//   Gluten-free   no ingredient linked to the Gluten allergen
//   Dairy-free, Lactose-free   no ingredient linked to the Milk allergen
//   Low-carb      carbohydrate energy at most 26% of the meal's energy
//   Keto          carbohydrate energy at most 10% of the meal's energy
//   High-protein  protein energy at least 25% of the meal's energy
//   Low-sodium    no ingredient flagged as high-sodium (cheeses, olives, deli meat)
// Drinks under 50 kcal are treated as compatible with the macro-based preferences.
internal static class MealCatalogSeed
{
    [Flags]
    private enum FoodFlags
    {
        None = 0,
        Meat = 1,
        Poultry = 2,
        Fish = 4,
        Shellfish = 8,
        Dairy = 16,
        Egg = 32,
        Honey = 64,
        HighSodium = 128
    }

    // Allergen IDs from ProfileLookupSeed.
    private static readonly Guid Milk = Lookup("a1000001");
    private static readonly Guid Eggs = Lookup("a1000002");
    private static readonly Guid FishAllergen = Lookup("a1000003");
    private static readonly Guid Crustacean = Lookup("a1000004");
    private static readonly Guid TreeNuts = Lookup("a1000006");
    private static readonly Guid Peanuts = Lookup("a1000007");
    private static readonly Guid Gluten = Lookup("a1000008");
    private static readonly Guid Soy = Lookup("a1000009");
    private static readonly Guid Sesame = Lookup("a100000a");

    // Dietary preference IDs from ProfileLookupSeed.
    private static readonly Guid Vegetarian = Lookup("d1000001");
    private static readonly Guid Vegan = Lookup("d1000002");
    private static readonly Guid Pescatarian = Lookup("d1000003");
    private static readonly Guid Halal = Lookup("d1000004");
    private static readonly Guid Kosher = Lookup("d1000005");
    private static readonly Guid GlutenFree = Lookup("d1000006");
    private static readonly Guid DairyFree = Lookup("d1000007");
    private static readonly Guid LactoseFree = Lookup("d1000008");
    private static readonly Guid LowCarb = Lookup("d1000009");
    private static readonly Guid Keto = Lookup("d100000a");
    private static readonly Guid HighProtein = Lookup("d100000b");
    private static readonly Guid LowSodium = Lookup("d100000c");

    // Cuisine IDs from ProfileLookupSeed.
    private static readonly Guid Lebanese = Lookup("c1000001");
    private static readonly Guid MiddleEastern = Lookup("c1000002");
    private static readonly Guid Mediterranean = Lookup("c1000003");
    private static readonly Guid Armenian = Lookup("c1000004");
    private static readonly Guid Turkish = Lookup("c1000005");
    private static readonly Guid Greek = Lookup("c1000006");
    private static readonly Guid Italian = Lookup("c1000007");
    private static readonly Guid French = Lookup("c1000008");
    private static readonly Guid American = Lookup("c1000009");
    private static readonly Guid Mexican = Lookup("c100000a");
    private static readonly Guid Indian = Lookup("c100000b");
    private static readonly Guid Chinese = Lookup("c100000c");
    private static readonly Guid Japanese = Lookup("c100000d");
    private static readonly Guid Thai = Lookup("c100000e");

    private sealed record FoodDef(
        int Number,
        string Key,
        string Name,
        decimal Kcal,
        decimal Protein,
        decimal Carbs,
        decimal Fat,
        Guid[] Allergens,
        FoodFlags Flags = FoodFlags.None)
    {
        public Guid Id => Guid.Parse($"f2{Number:x6}-0000-4000-8000-000000000000");
    }

    private sealed record MealDef(
        int Number,
        string Name,
        string Type,
        Guid[] Cuisines,
        (string Food, decimal Grams)[] Ingredients,
        string? Serving = null)
    {
        public Guid Id => Guid.Parse($"e3{Number:x6}-0000-4000-8000-000000000000");
    }

    private static readonly FoodDef[] FoodDefs =
    [
        new(1, "pita", "Whole wheat pita bread", 262m, 9.8m, 55.0m, 2.6m, [Gluten]),
        new(2, "oats", "Rolled oats", 389m, 16.9m, 66.3m, 6.9m, [Gluten]),
        new(3, "bulgur", "Bulgur, cooked", 83m, 3.1m, 18.6m, 0.2m, [Gluten]),
        new(4, "brownRice", "Brown rice, cooked", 123m, 2.7m, 25.6m, 1.0m, []),
        new(5, "whiteRice", "White rice, cooked", 130m, 2.7m, 28.2m, 0.3m, []),
        new(6, "pasta", "Whole wheat pasta, cooked", 149m, 5.8m, 30.0m, 1.7m, [Gluten]),
        new(7, "quinoa", "Quinoa, cooked", 120m, 4.4m, 21.3m, 1.9m, []),
        new(8, "sweetPotato", "Sweet potato, baked", 90m, 2.0m, 20.7m, 0.2m, []),
        new(9, "potato", "Potato, boiled", 87m, 1.9m, 20.1m, 0.1m, []),
        new(10, "chickpeas", "Chickpeas, cooked", 164m, 8.9m, 27.4m, 2.6m, []),
        new(11, "lentils", "Lentils, cooked", 116m, 9.0m, 20.1m, 0.4m, []),
        new(12, "fava", "Fava beans, cooked", 110m, 7.6m, 19.7m, 0.4m, []),
        new(13, "hummus", "Hummus", 166m, 7.9m, 14.3m, 9.6m, [Sesame]),
        new(14, "tahini", "Tahini", 595m, 17.0m, 21.0m, 53.8m, [Sesame]),
        new(15, "chicken", "Chicken breast, grilled", 165m, 31.0m, 0m, 3.6m, [], FoodFlags.Poultry),
        new(16, "beef", "Lean beef, grilled", 217m, 26.0m, 0m, 12.0m, [], FoodFlags.Meat),
        new(17, "groundBeef", "Lean ground beef, cooked", 250m, 26.0m, 0m, 15.0m, [], FoodFlags.Meat),
        new(18, "salmon", "Salmon, baked", 206m, 22.0m, 0m, 12.4m, [FishAllergen], FoodFlags.Fish),
        new(19, "whiteFish", "Sea bass, baked", 124m, 23.6m, 0m, 2.6m, [FishAllergen], FoodFlags.Fish),
        new(20, "tuna", "Tuna, canned in water", 116m, 25.5m, 0m, 0.8m, [FishAllergen], FoodFlags.Fish),
        new(21, "shrimp", "Shrimp, cooked", 99m, 24.0m, 0.2m, 0.3m, [Crustacean], FoodFlags.Shellfish),
        new(22, "eggs", "Eggs, boiled", 155m, 12.6m, 1.1m, 10.6m, [Eggs], FoodFlags.Egg),
        new(23, "greekYogurt", "Greek yogurt, plain low-fat", 73m, 10.0m, 3.9m, 1.9m, [Milk], FoodFlags.Dairy),
        new(24, "labneh", "Labneh", 154m, 6.0m, 4.5m, 12.0m, [Milk], FoodFlags.Dairy),
        new(25, "feta", "Feta cheese", 264m, 14.2m, 4.1m, 21.3m, [Milk], FoodFlags.Dairy | FoodFlags.HighSodium),
        new(26, "halloumi", "Halloumi cheese", 321m, 22.0m, 2.2m, 25.0m, [Milk], FoodFlags.Dairy | FoodFlags.HighSodium),
        new(27, "milk", "Low-fat milk", 42m, 3.4m, 5.0m, 1.0m, [Milk], FoodFlags.Dairy),
        new(28, "tofu", "Firm tofu", 144m, 15.7m, 2.8m, 8.7m, [Soy]),
        new(29, "oliveOil", "Olive oil", 884m, 0m, 0m, 100m, []),
        new(30, "tomato", "Tomato", 18m, 0.9m, 3.9m, 0.2m, []),
        new(31, "cucumber", "Cucumber", 15m, 0.7m, 3.6m, 0.1m, []),
        new(32, "lettuce", "Lettuce, mixed greens", 15m, 1.4m, 2.9m, 0.2m, []),
        new(33, "parsley", "Parsley", 36m, 3.0m, 6.3m, 0.8m, []),
        new(34, "onion", "Onion", 40m, 1.1m, 9.3m, 0.1m, []),
        new(35, "pepper", "Bell pepper", 31m, 1.0m, 6.0m, 0.3m, []),
        new(36, "eggplant", "Eggplant, roasted", 35m, 0.8m, 8.7m, 0.2m, []),
        new(37, "zucchini", "Zucchini", 17m, 1.2m, 3.1m, 0.3m, []),
        new(38, "spinach", "Spinach", 23m, 2.9m, 3.6m, 0.4m, []),
        new(39, "broccoli", "Broccoli", 35m, 2.4m, 7.2m, 0.4m, []),
        new(40, "mushrooms", "Mushrooms", 22m, 3.1m, 3.3m, 0.3m, []),
        new(41, "lemon", "Lemon juice", 22m, 0.4m, 6.9m, 0.2m, []),
        new(42, "banana", "Banana", 89m, 1.1m, 22.8m, 0.3m, []),
        new(43, "apple", "Apple", 52m, 0.3m, 13.8m, 0.2m, []),
        new(44, "berries", "Mixed berries", 57m, 0.7m, 14.5m, 0.3m, []),
        new(45, "dates", "Dates", 282m, 2.5m, 75.0m, 0.4m, []),
        new(46, "almonds", "Almonds", 579m, 21.2m, 21.6m, 49.9m, [TreeNuts]),
        new(47, "walnuts", "Walnuts", 654m, 15.2m, 13.7m, 65.2m, [TreeNuts]),
        new(48, "peanutButter", "Peanut butter", 588m, 25.0m, 20.0m, 50.0m, [Peanuts]),
        new(49, "honey", "Honey", 304m, 0.3m, 82.4m, 0m, [], FoodFlags.Honey),
        new(50, "zaatar", "Za'atar spice mix", 276m, 9.0m, 40.0m, 8.0m, [Sesame]),
        new(51, "olives", "Black olives", 115m, 0.8m, 6.3m, 10.7m, [], FoodFlags.HighSodium),
        new(52, "avocado", "Avocado", 160m, 2.0m, 8.5m, 14.7m, []),
        new(53, "carrot", "Carrot", 41m, 0.9m, 9.6m, 0.2m, []),
        new(54, "mint", "Fresh mint", 70m, 3.8m, 14.9m, 0.9m, []),
        new(55, "orange", "Orange", 47m, 0.9m, 11.8m, 0.1m, []),
        new(56, "chia", "Chia seeds", 486m, 16.5m, 42.1m, 30.7m, []),
        new(57, "tortilla", "Corn tortilla", 218m, 5.7m, 44.6m, 2.9m, []),
        new(58, "blackBeans", "Black beans, cooked", 132m, 8.9m, 23.7m, 0.5m, []),
        new(59, "cottage", "Cottage cheese, low-fat", 98m, 11.1m, 3.4m, 4.3m, [Milk], FoodFlags.Dairy),
        new(60, "soyMilk", "Soy milk, unsweetened", 33m, 2.9m, 1.7m, 1.6m, [Soy]),
        new(61, "greenTea", "Green tea, brewed", 1m, 0.2m, 0m, 0m, []),
        new(62, "coffee", "Coffee, brewed", 1m, 0.1m, 0m, 0m, []),
        new(63, "coconutWater", "Coconut water", 19m, 0.7m, 3.7m, 0.2m, []),
        new(64, "turkey", "Turkey breast slices", 104m, 17.0m, 4.0m, 2.0m, [], FoodFlags.Poultry | FoodFlags.HighSodium),
        new(65, "bread", "Whole grain bread", 247m, 13.0m, 41.0m, 3.4m, [Gluten])
    ];

    private static readonly MealDef[] MealDefs =
    [
        // Breakfast
        new(1, "Labneh and cucumber pita", "Breakfast", [Lebanese],
            [("pita", 60), ("labneh", 50), ("cucumber", 60), ("tomato", 60), ("oliveOil", 5), ("mint", 3)]),
        new(2, "Foul medames", "Breakfast", [Lebanese, MiddleEastern],
            [("fava", 200), ("oliveOil", 10), ("lemon", 10), ("tomato", 50), ("parsley", 10), ("pita", 40)]),
        new(3, "Za'atar pita with fresh vegetables", "Breakfast", [Lebanese],
            [("pita", 70), ("zaatar", 15), ("oliveOil", 10), ("tomato", 50), ("cucumber", 50)]),
        new(4, "Oatmeal with berries and almonds", "Breakfast", [American],
            [("oats", 50), ("milk", 200), ("berries", 80), ("almonds", 15)]),
        new(5, "Greek yogurt parfait", "Breakfast", [Greek],
            [("greekYogurt", 200), ("berries", 80), ("honey", 10), ("walnuts", 15)]),
        new(6, "Shakshuka with whole grain bread", "Breakfast", [MiddleEastern, Mediterranean],
            [("eggs", 120), ("tomato", 150), ("pepper", 60), ("onion", 40), ("oliveOil", 7), ("bread", 40)]),
        new(7, "Vegetable omelette with toast", "Breakfast", [French],
            [("eggs", 150), ("spinach", 40), ("mushrooms", 50), ("onion", 30), ("oliveOil", 5), ("bread", 40)]),
        new(8, "Tofu scramble with toast", "Breakfast", [American],
            [("tofu", 150), ("spinach", 50), ("pepper", 50), ("onion", 30), ("oliveOil", 7), ("bread", 40)]),
        new(9, "Peanut butter banana toast", "Breakfast", [American],
            [("bread", 60), ("peanutButter", 20), ("banana", 100)]),
        new(10, "Overnight chia oats", "Breakfast", [American],
            [("oats", 40), ("soyMilk", 200), ("chia", 15), ("banana", 80), ("berries", 50)]),
        new(11, "Halloumi and tomato plate", "Breakfast", [Lebanese, Greek],
            [("halloumi", 60), ("tomato", 100), ("cucumber", 80), ("olives", 20), ("pita", 40), ("mint", 3)]),
        new(12, "Avocado and egg toast", "Breakfast", [American],
            [("bread", 60), ("avocado", 60), ("eggs", 60), ("tomato", 40)]),
        new(13, "Cottage cheese and apple bowl", "Breakfast", [American],
            [("cottage", 200), ("apple", 100), ("walnuts", 10), ("honey", 5)]),
        new(14, "Hummus and avocado toast", "Breakfast", [Mediterranean],
            [("bread", 60), ("hummus", 50), ("avocado", 40), ("tomato", 40)]),
        new(15, "Eggs with avocado, feta, and spinach", "Breakfast", [Mediterranean],
            [("eggs", 120), ("avocado", 60), ("feta", 30), ("spinach", 40), ("oliveOil", 5)]),

        // Lunch
        new(16, "Grilled chicken fattoush", "Lunch", [Lebanese],
            [("chicken", 150), ("lettuce", 80), ("tomato", 80), ("cucumber", 80), ("pita", 30), ("oliveOil", 10), ("lemon", 10), ("parsley", 10)]),
        new(17, "Chicken shawarma bowl", "Lunch", [Lebanese, MiddleEastern],
            [("chicken", 150), ("brownRice", 150), ("lettuce", 40), ("tomato", 60), ("tahini", 10), ("onion", 20)]),
        new(18, "Lentil soup with pita", "Lunch", [Lebanese],
            [("lentils", 250), ("onion", 40), ("carrot", 50), ("oliveOil", 7), ("lemon", 10), ("pita", 30)]),
        new(19, "Mujaddara with yogurt and cucumber", "Lunch", [Lebanese],
            [("lentils", 150), ("brownRice", 120), ("onion", 60), ("oliveOil", 10), ("cucumber", 60), ("greekYogurt", 60)]),
        new(20, "Tabbouleh with grilled sea bass", "Lunch", [Lebanese, Mediterranean],
            [("parsley", 60), ("bulgur", 60), ("tomato", 100), ("onion", 20), ("oliveOil", 10), ("lemon", 15), ("whiteFish", 150)]),
        new(21, "Salmon quinoa bowl", "Lunch", [Mediterranean],
            [("salmon", 130), ("quinoa", 150), ("spinach", 50), ("avocado", 40), ("cucumber", 50), ("lemon", 10)]),
        new(22, "Beef kafta with salad", "Lunch", [Lebanese],
            [("groundBeef", 130), ("onion", 20), ("parsley", 10), ("tomato", 100), ("cucumber", 80), ("pita", 40), ("tahini", 10)]),
        new(23, "Tuna and chickpea salad", "Lunch", [Mediterranean],
            [("tuna", 120), ("lettuce", 80), ("tomato", 80), ("cucumber", 60), ("oliveOil", 10), ("chickpeas", 60), ("lemon", 10)]),
        new(24, "Baked falafel-style chickpea bowl", "Lunch", [MiddleEastern],
            [("chickpeas", 150), ("quinoa", 100), ("tomato", 60), ("cucumber", 60), ("tahini", 15), ("parsley", 10)]),
        new(25, "Chicken pasta primavera", "Lunch", [Italian],
            [("pasta", 160), ("chicken", 100), ("zucchini", 60), ("pepper", 60), ("oliveOil", 8), ("tomato", 80)]),
        new(26, "Shrimp vegetable stir-fry with rice", "Lunch", [Chinese, Thai],
            [("shrimp", 150), ("whiteRice", 150), ("broccoli", 80), ("pepper", 60), ("oliveOil", 8)]),
        new(27, "Black bean burrito bowl", "Lunch", [Mexican],
            [("blackBeans", 150), ("brownRice", 120), ("tomato", 60), ("avocado", 50), ("lettuce", 40), ("tortilla", 30)]),
        new(28, "Tofu vegetable curry with rice", "Lunch", [Indian, Thai],
            [("tofu", 150), ("whiteRice", 150), ("spinach", 60), ("pepper", 60), ("onion", 40), ("oliveOil", 8)]),
        new(29, "Greek salad with chickpeas", "Lunch", [Greek],
            [("tomato", 120), ("cucumber", 100), ("feta", 40), ("olives", 20), ("chickpeas", 100), ("oliveOil", 10), ("onion", 20)]),
        new(30, "Turkey and avocado sandwich", "Lunch", [American],
            [("bread", 80), ("turkey", 80), ("lettuce", 30), ("tomato", 40), ("avocado", 30)]),
        new(31, "Grilled chicken and avocado salad", "Lunch", [Mediterranean],
            [("chicken", 150), ("lettuce", 100), ("avocado", 50), ("cucumber", 60), ("oliveOil", 10), ("lemon", 10)]),

        // Dinner
        new(32, "Baked salmon with sweet potato", "Dinner", [Mediterranean],
            [("salmon", 150), ("sweetPotato", 200), ("broccoli", 100), ("oliveOil", 5), ("lemon", 10)]),
        new(33, "Grilled chicken with bulgur pilaf", "Dinner", [Lebanese],
            [("chicken", 150), ("bulgur", 150), ("zucchini", 80), ("oliveOil", 7)]),
        new(34, "Spiced sea bass with potatoes", "Dinner", [Lebanese],
            [("whiteFish", 180), ("tomato", 80), ("pepper", 60), ("onion", 40), ("tahini", 10), ("potato", 150), ("oliveOil", 7)]),
        new(35, "Zucchini with beef and rice", "Dinner", [Lebanese, Armenian],
            [("groundBeef", 100), ("whiteRice", 100), ("zucchini", 200), ("tomato", 100)]),
        new(36, "Lentil and vegetable stew", "Dinner", [MiddleEastern],
            [("lentils", 200), ("carrot", 60), ("potato", 100), ("spinach", 60), ("onion", 40), ("oliveOil", 8)]),
        new(37, "Shish tawook with brown rice", "Dinner", [Lebanese, Turkish],
            [("chicken", 150), ("pepper", 80), ("onion", 40), ("greekYogurt", 30), ("lemon", 10), ("brownRice", 130), ("oliveOil", 5)]),
        new(38, "Eggplant and chickpea maghmour with rice", "Dinner", [Lebanese],
            [("eggplant", 200), ("chickpeas", 120), ("tomato", 120), ("onion", 40), ("oliveOil", 10), ("whiteRice", 100)]),
        new(39, "Beef and broccoli stir-fry", "Dinner", [Chinese],
            [("beef", 130), ("broccoli", 120), ("pepper", 60), ("whiteRice", 150), ("oliveOil", 7)]),
        new(40, "Shrimp and zucchini pasta", "Dinner", [Italian],
            [("shrimp", 120), ("pasta", 150), ("zucchini", 100), ("tomato", 80), ("oliveOil", 8)]),
        new(41, "Tofu and mushroom quinoa", "Dinner", [Japanese],
            [("tofu", 150), ("mushrooms", 100), ("quinoa", 150), ("spinach", 50), ("oliveOil", 7)]),
        new(42, "Baked white fish with quinoa", "Dinner", [Mediterranean],
            [("whiteFish", 170), ("quinoa", 150), ("spinach", 60), ("lemon", 10), ("oliveOil", 7)]),
        new(43, "Chicken fajita plate", "Dinner", [Mexican],
            [("chicken", 140), ("pepper", 100), ("onion", 50), ("tortilla", 60), ("avocado", 40), ("oliveOil", 5)]),
        new(44, "Kafta and potato bake", "Dinner", [Lebanese],
            [("groundBeef", 120), ("potato", 200), ("tomato", 120), ("onion", 30)]),
        new(45, "Chickpea and spinach curry with rice", "Dinner", [Indian],
            [("chickpeas", 150), ("spinach", 100), ("tomato", 100), ("onion", 40), ("oliveOil", 8), ("brownRice", 120)]),
        new(46, "Salmon with greens", "Dinner", [Mediterranean],
            [("salmon", 170), ("broccoli", 120), ("spinach", 60), ("oliveOil", 8), ("lemon", 10)]),
        new(47, "Beef and mushroom skillet", "Dinner", [French],
            [("beef", 150), ("mushrooms", 100), ("spinach", 60), ("oliveOil", 8)]),

        // Snacks
        new(48, "Apple with almonds", "Snack", [American],
            [("apple", 150), ("almonds", 20)]),
        new(49, "Greek yogurt with honey", "Snack", [Greek],
            [("greekYogurt", 170), ("honey", 10)]),
        new(50, "Hummus with vegetable sticks", "Snack", [Lebanese, MiddleEastern],
            [("hummus", 60), ("carrot", 80), ("cucumber", 80)]),
        new(51, "Dates and walnuts", "Snack", [MiddleEastern],
            [("dates", 30), ("walnuts", 15)]),
        new(52, "Banana with peanut butter", "Snack", [American],
            [("banana", 100), ("peanutButter", 15)]),
        new(53, "Boiled eggs and cucumber", "Snack", [Mediterranean],
            [("eggs", 100), ("cucumber", 80)]),
        new(54, "Labneh with fresh vegetables", "Snack", [Lebanese],
            [("labneh", 50), ("cucumber", 80), ("tomato", 60), ("mint", 2)]),
        new(55, "Cottage cheese with berries", "Snack", [American],
            [("cottage", 150), ("berries", 80)]),
        new(56, "Roasted chickpeas", "Snack", [MiddleEastern],
            [("chickpeas", 80), ("oliveOil", 5)]),
        new(57, "Orange with almonds", "Snack", [Mediterranean],
            [("orange", 150), ("almonds", 15)]),
        new(58, "Carrots with tahini dip", "Snack", [Lebanese],
            [("carrot", 120), ("tahini", 15), ("lemon", 5)]),
        new(59, "Fresh fruit salad", "Snack", [Mediterranean],
            [("apple", 80), ("banana", 60), ("orange", 80), ("mint", 2)]),

        // Drinks
        new(60, "Fresh mint lemonade, unsweetened", "Drink", [Lebanese],
            [("lemon", 30), ("mint", 5)], "1 glass (250 ml)"),
        new(61, "Green tea", "Drink", [Japanese],
            [("greenTea", 250)], "1 cup (250 ml)"),
        new(62, "Black coffee", "Drink", [Lebanese, American],
            [("coffee", 240)], "1 cup (240 ml)"),
        new(63, "Coconut water", "Drink", [Thai],
            [("coconutWater", 250)], "1 glass (250 ml)"),
        new(64, "Banana milk smoothie", "Drink", [American],
            [("milk", 200), ("banana", 100)], "1 glass (300 ml)"),
        new(65, "Berry soy smoothie", "Drink", [American],
            [("soyMilk", 250), ("berries", 100)], "1 glass (350 ml)"),
        new(66, "Ayran yogurt drink", "Drink", [Turkish, Lebanese],
            [("greekYogurt", 120)], "1 glass (250 ml, yogurt with water)"),
        new(67, "Fresh orange juice", "Drink", [Mediterranean],
            [("orange", 200)], "1 glass (200 ml)"),

        // More breakfasts that are vegan and gluten-free at the same time.
        new(68, "Chia pudding with berries", "Breakfast", [American],
            [("chia", 30), ("soyMilk", 200), ("berries", 100)]),
        new(69, "Quinoa breakfast bowl with apple", "Breakfast", [American],
            [("quinoa", 150), ("soyMilk", 100), ("apple", 100), ("chia", 10)])
    ];

    private static readonly Dictionary<string, FoodDef> FoodsByKey =
        FoodDefs.ToDictionary(food => food.Key, StringComparer.Ordinal);

    public static readonly Food[] Foods = FoodDefs
        .Select(food => new Food
        {
            FoodID = food.Id,
            Name = food.Name,
            CaloriesPer100g = food.Kcal,
            ProteinPer100g = food.Protein,
            CarbsPer100g = food.Carbs,
            FatPer100g = food.Fat
        })
        .ToArray();

    public static readonly FoodAllergen[] FoodAllergens = FoodDefs
        .SelectMany(food => food.Allergens.Select(allergen => new FoodAllergen
        {
            FoodID = food.Id,
            AllergenID = allergen
        }))
        .ToArray();

    public static readonly Meal[] Meals = MealDefs.Select(BuildMeal).ToArray();

    public static readonly MealIngredient[] MealIngredients = MealDefs
        .SelectMany(meal => meal.Ingredients.Select(item => new MealIngredient
        {
            MealID = meal.Id,
            FoodID = FoodsByKey[item.Food].Id,
            QuantityGrams = item.Grams
        }))
        .ToArray();

    public static readonly MealCuisine[] MealCuisines = MealDefs
        .SelectMany(meal => meal.Cuisines.Distinct().Select(cuisine => new MealCuisine
        {
            MealID = meal.Id,
            CuisineID = cuisine
        }))
        .ToArray();

    public static readonly MealDietaryPreference[] MealDietaryPreferences = MealDefs
        .SelectMany(meal => SuitablePreferences(meal).Select(preference => new MealDietaryPreference
        {
            MealID = meal.Id,
            DietaryPreferenceID = preference
        }))
        .ToArray();

    private static Meal BuildMeal(MealDef def)
    {
        var (kcal, protein, carbs, fat) = Totals(def);
        var grams = def.Ingredients.Sum(item => item.Grams);
        var serving = def.Serving ?? $"1 serving (about {grams:0} g)";
        return new Meal
        {
            MealID = def.Id,
            Name = def.Name,
            MealType = def.Type,
            Calories = Math.Round(kcal, 0),
            ProteinG = Math.Round(protein, 1),
            CarbsG = Math.Round(carbs, 1),
            FatG = Math.Round(fat, 1),
            ServingSize = serving
            // FR-032: preparation steps are built at read time in HomeCookingService
            // from MealIngredients when Instructions is empty. Avoids seed/migration drift.
        };
    }

    private static (decimal Kcal, decimal Protein, decimal Carbs, decimal Fat) Totals(MealDef def)
    {
        decimal kcal = 0, protein = 0, carbs = 0, fat = 0;
        foreach (var (key, grams) in def.Ingredients)
        {
            var food = FoodsByKey[key];
            var factor = grams / 100m;
            kcal += food.Kcal * factor;
            protein += food.Protein * factor;
            carbs += food.Carbs * factor;
            fat += food.Fat * factor;
        }

        return (kcal, protein, carbs, fat);
    }

    private static IEnumerable<Guid> SuitablePreferences(MealDef def)
    {
        var foods = def.Ingredients.Select(item => FoodsByKey[item.Food]).ToList();
        var flags = foods.Aggregate(FoodFlags.None, (all, food) => all | food.Flags);
        var allergens = foods.SelectMany(food => food.Allergens).ToHashSet();
        var (kcal, protein, carbs, _) = Totals(def);
        var negligible = kcal < 50m;
        decimal Share(decimal grams) => kcal <= 0 ? 0 : grams * 4m / kcal;

        bool Has(FoodFlags flag) => (flags & flag) != 0;
        var animalFlesh = Has(FoodFlags.Meat) || Has(FoodFlags.Poultry) || Has(FoodFlags.Fish) || Has(FoodFlags.Shellfish);

        if (!animalFlesh) yield return Vegetarian;
        if (!animalFlesh && !Has(FoodFlags.Dairy) && !Has(FoodFlags.Egg) && !Has(FoodFlags.Honey)) yield return Vegan;
        if (!Has(FoodFlags.Meat) && !Has(FoodFlags.Poultry)) yield return Pescatarian;
        yield return Halal;
        if (!Has(FoodFlags.Shellfish) && !((Has(FoodFlags.Meat) || Has(FoodFlags.Poultry)) && Has(FoodFlags.Dairy))) yield return Kosher;
        if (!allergens.Contains(Gluten)) yield return GlutenFree;
        if (!allergens.Contains(Milk))
        {
            yield return DairyFree;
            yield return LactoseFree;
        }

        if (negligible || Share(carbs) <= 0.26m) yield return LowCarb;
        if (negligible || Share(carbs) <= 0.10m) yield return Keto;
        if (negligible || Share(protein) >= 0.25m) yield return HighProtein;
        if (!Has(FoodFlags.HighSodium)) yield return LowSodium;
    }

    private static Guid Lookup(string prefix) => Guid.Parse($"{prefix}-0000-4000-8000-000000000000");
}
