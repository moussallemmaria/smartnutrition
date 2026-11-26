namespace SmartNutrition.Planning;

/// <summary>
/// FR-032 curated preparation steps keyed by stable catalog MealID.
/// Kept outside EF HasData so production seed/migration snapshots stay unchanged.
/// Ingredient quantities live on MealIngredients; these steps describe cooking actions only.
/// </summary>
internal static class HomeCookingRecipeCatalog
{
    private static readonly Dictionary<Guid, string[]> ByMealId = Build();

    public static bool TryGetSteps(Guid mealId, out IReadOnlyList<string> steps)
    {
        if (ByMealId.TryGetValue(mealId, out var stored) && stored.Length > 0)
        {
            steps = stored;
            return true;
        }

        steps = [];
        return false;
    }

    public static bool HasSteps(Guid mealId) => ByMealId.ContainsKey(mealId);

    public static IReadOnlyCollection<Guid> MealIdsWithSteps => ByMealId.Keys;

    private static Guid Meal(int number) =>
        Guid.Parse($"e3{number:x6}-0000-4000-8000-000000000000");

    private static Dictionary<Guid, string[]> Build()
    {
        var map = new Dictionary<Guid, string[]>();

        void Add(int number, params string[] steps) => map[Meal(number)] = steps;

        // Breakfast
        Add(1,
            "Warm the whole wheat pita until soft.",
            "Spread the labneh evenly over the pita.",
            "Slice the cucumber and tomato, then arrange them over the labneh.",
            "Drizzle with olive oil, scatter the mint, and fold or cut to serve.");
        Add(2,
            "Warm the cooked fava beans in a small pan and mash lightly, leaving some texture.",
            "Stir in olive oil and lemon juice until creamy.",
            "Spoon into a bowl and top with diced tomato and chopped parsley.",
            "Serve with the warmed pita on the side.");
        Add(3,
            "Mix the za'atar with olive oil into a spreadable paste.",
            "Warm the pita, then spread the za'atar oil over it.",
            "Top with sliced tomato and cucumber, then cut into pieces and serve.");
        Add(4,
            "Simmer the rolled oats in the milk, stirring, until thick and creamy.",
            "Spoon into a bowl and top with the berries.",
            "Scatter the almonds over the top and serve warm.");
        Add(5,
            "Spoon the Greek yogurt into a bowl or glass.",
            "Layer the berries over the yogurt.",
            "Drizzle with honey, sprinkle the walnuts, and serve chilled.");
        Add(6,
            "Warm olive oil in a skillet and soften the onion and pepper.",
            "Add the tomato and cook until it breaks down into a thick sauce.",
            "Make wells in the sauce, crack in the eggs, and cook until the whites are set.",
            "Serve in the pan with the bread for dipping.");
        Add(7,
            "Beat the eggs. Warm olive oil in a nonstick pan and soften the onion, mushrooms, and spinach.",
            "Pour in the eggs and cook gently, folding until just set.",
            "Toast the bread and serve the omelette beside it.");
        Add(8,
            "Crumble the tofu. Warm olive oil in a pan and soften the onion and pepper.",
            "Add the tofu and spinach, cooking until the spinach wilts and the tofu is hot.",
            "Toast the bread and serve the scramble with it.");
        Add(9,
            "Toast the bread until golden.",
            "Spread the peanut butter over the toast.",
            "Slice the banana, arrange it on top, and serve.");
        Add(10,
            "Stir the oats, soy milk, and chia together until evenly mixed.",
            "Cover and refrigerate until thickened.",
            "Top with sliced banana and berries before serving.");
        Add(11,
            "Warm or lightly sear the halloumi until golden on both sides.",
            "Arrange tomato, cucumber, olives, and mint on a plate with the halloumi.",
            "Serve with the warmed pita.");
        Add(12,
            "Toast the bread. Mash the avocado and spread it over the toast.",
            "Cook the egg to your preferred doneness and place it on the avocado.",
            "Add sliced tomato on the side and serve.");
        Add(13,
            "Spoon the cottage cheese into a bowl.",
            "Dice the apple and fold it through the cottage cheese.",
            "Top with walnuts, drizzle with honey, and serve.");
        Add(14,
            "Toast the bread and spread the hummus over it.",
            "Mash or slice the avocado and layer it on the hummus.",
            "Finish with sliced tomato and serve.");
        Add(15,
            "Warm olive oil in a pan and wilt the spinach.",
            "Cook the eggs as preferred, then plate with the spinach.",
            "Add sliced avocado and crumbled feta on top, then serve.");

        // Lunch
        Add(16,
            "Grill or pan-sear the chicken until cooked through, then slice.",
            "Toss lettuce, tomato, cucumber, and parsley with olive oil and lemon juice.",
            "Toast and break the pita into pieces, then fold into the salad.",
            "Top with the sliced chicken and serve.");
        Add(17,
            "Cook or warm the chicken with onion until cooked through, then slice.",
            "Warm the cooked brown rice and place it in a bowl.",
            "Add lettuce and tomato, then top with the chicken.",
            "Drizzle with tahini and serve.");
        Add(18,
            "Warm olive oil and soften the onion and carrot.",
            "Add the cooked lentils with a splash of water and simmer until the flavors blend.",
            "Stir in lemon juice and adjust consistency.",
            "Serve the soup with warmed pita.");
        Add(19,
            "Warm olive oil and cook the onion until soft and deeply golden.",
            "Warm the cooked lentils and brown rice together, then fold in most of the onion.",
            "Serve with cucumber and a spoonful of Greek yogurt, topped with the remaining onion.");
        Add(20,
            "Mix parsley, cooked bulgur, tomato, and onion with olive oil and lemon juice to make tabbouleh.",
            "Grill or pan-sear the white fish until opaque and flaky.",
            "Plate the tabbouleh beside the fish and serve.");
        Add(21,
            "Cook or warm the salmon until just opaque, then flake or slice.",
            "Warm the cooked quinoa and place it in a bowl with spinach and cucumber.",
            "Add avocado and the salmon, then finish with lemon juice and serve.");
        Add(22,
            "Mix the lean ground beef with finely chopped onion and parsley, then shape into kafta.",
            "Grill or pan-cook the kafta until browned and cooked through.",
            "Serve with tomato, cucumber, tahini, and warmed pita.");
        Add(23,
            "Flake the tuna and toss it with chickpeas, lettuce, tomato, and cucumber.",
            "Dress with olive oil and lemon juice.",
            "Toss gently and serve.");
        Add(24,
            "Mash the cooked chickpeas lightly and season, then shape into small patties if desired, or keep crumbled.",
            "Warm or lightly brown the chickpeas, then build a bowl with cooked quinoa, tomato, and cucumber.",
            "Drizzle with tahini, scatter parsley, and serve.");
        Add(25,
            "Warm the cooked whole wheat pasta.",
            "Cook the chicken with olive oil, zucchini, pepper, and tomato until the chicken is done and the vegetables are tender.",
            "Toss with the pasta and serve.");
        Add(26,
            "Warm olive oil in a wok or skillet and stir-fry the shrimp until pink.",
            "Add broccoli and pepper and cook until crisp-tender.",
            "Serve over the warmed cooked white rice.");
        Add(27,
            "Warm the cooked black beans and brown rice.",
            "Assemble a bowl with the beans, rice, tomato, lettuce, and avocado.",
            "Serve with the tortilla on the side or warmed and torn over the bowl.");
        Add(28,
            "Warm olive oil and soften the onion and pepper.",
            "Add the tofu and spinach and cook until hot and the spinach wilts.",
            "Serve over warmed cooked white rice.");
        Add(29,
            "Combine tomato, cucumber, onion, chickpeas, olives, and feta in a bowl.",
            "Dress with olive oil and toss gently.",
            "Serve chilled or at room temperature.");
        Add(30,
            "Layer turkey, lettuce, tomato, and avocado between the bread slices.",
            "Press lightly, cut if desired, and serve.");
        Add(31,
            "Grill or pan-sear the chicken until cooked through, then slice.",
            "Toss lettuce, avocado, and cucumber with olive oil and lemon juice.",
            "Top the salad with the chicken and serve.");

        // Dinner
        Add(32,
            "Bake or pan-cook the salmon until just opaque.",
            "Warm the baked sweet potato and steam or sauté the broccoli with a little olive oil.",
            "Plate the salmon with the sweet potato and broccoli, finish with lemon juice, and serve.");
        Add(33,
            "Grill or pan-sear the chicken until cooked through.",
            "Warm the cooked bulgur and sauté the zucchini in olive oil until tender.",
            "Serve the chicken over the bulgur with the zucchini.");
        Add(34,
            "Warm olive oil and soften onion and pepper, then stir in tomato.",
            "Bake or pan-cook the white fish until opaque, and warm the boiled potato.",
            "Plate the fish with the vegetables and potato, then finish with a tahini drizzle.");
        Add(35,
            "Brown the lean ground beef with tomato until cooked through.",
            "Hollow or slice the zucchini and warm or lightly cook it until tender.",
            "Fill or top the zucchini with the beef mixture and serve beside the warmed cooked white rice.");
        Add(36,
            "Warm olive oil and soften the onion, carrot, and potato.",
            "Add the cooked lentils and spinach with a little water and simmer until the stew is thick and the spinach wilts.",
            "Serve hot.");
        Add(37,
            "Coat the chicken with Greek yogurt, lemon juice, and olive oil.",
            "Grill or pan-cook the chicken with pepper and onion until cooked through.",
            "Serve over warmed cooked brown rice.");
        Add(38,
            "Cook the eggplant in olive oil until soft and browned.",
            "Add onion, tomato, and cooked chickpeas and simmer until thick.",
            "Serve the maghmour over warmed cooked white rice.");
        Add(39,
            "Stir-fry the beef in olive oil until browned.",
            "Add broccoli and pepper and cook until crisp-tender.",
            "Serve over warmed cooked white rice.");
        Add(40,
            "Warm the cooked pasta.",
            "Sauté the shrimp in olive oil until pink, then add zucchini and tomato until tender.",
            "Toss with the pasta and serve.");
        Add(41,
            "Brown the tofu and mushrooms in olive oil.",
            "Add spinach and cook until wilted.",
            "Serve over warmed cooked quinoa.");
        Add(42,
            "Bake or pan-cook the white fish with olive oil and lemon until opaque.",
            "Warm the cooked quinoa and wilt the spinach.",
            "Plate the fish with quinoa and spinach, then serve.");
        Add(43,
            "Cook the chicken with pepper and onion in olive oil until the chicken is done and the vegetables soften.",
            "Warm the tortilla and slice the avocado.",
            "Serve the fajita mixture with tortilla and avocado.");
        Add(44,
            "Mix the lean ground beef with onion and shape into kafta portions.",
            "Layer potato and tomato in a baking dish with the kafta.",
            "Bake until the potato is tender and the kafta is cooked through, then serve.");
        Add(45,
            "Warm olive oil and soften the onion.",
            "Add tomato, cooked chickpeas, and spinach and simmer until thick and the spinach wilts.",
            "Serve over warmed cooked brown rice.");
        Add(46,
            "Cook the salmon until just opaque.",
            "Sauté or steam the broccoli and spinach with olive oil until tender.",
            "Finish with lemon juice and serve the greens beside the salmon.");
        Add(47,
            "Sear the beef in olive oil until browned.",
            "Add mushrooms and cook until soft, then fold in spinach until wilted.",
            "Serve hot from the skillet.");

        // Snacks
        Add(48,
            "Wash and slice the apple if desired.",
            "Serve the apple with the almonds on the side.");
        Add(49,
            "Spoon the Greek yogurt into a bowl.",
            "Drizzle with honey and serve.");
        Add(50,
            "Cut the carrot and cucumber into sticks.",
            "Serve with the hummus for dipping.");
        Add(51,
            "Arrange the dates and walnuts on a small plate.",
            "Serve as a ready-to-eat snack.");
        Add(52,
            "Slice the banana.",
            "Serve with the peanut butter for dipping or spreading.");
        Add(53,
            "Hard-boil the eggs, cool, and peel.",
            "Slice the cucumber and serve beside the eggs.");
        Add(54,
            "Spoon the labneh into a small dish.",
            "Arrange cucumber, tomato, and mint around it and serve.");
        Add(55,
            "Spoon the cottage cheese into a bowl.",
            "Top with the berries and serve.");
        Add(56,
            "Toss the cooked chickpeas with olive oil.",
            "Roast or pan-toast until crisp on the outside, then cool slightly and serve.");
        Add(57,
            "Peel or segment the orange.",
            "Serve with the almonds.");
        Add(58,
            "Cut the carrot into sticks.",
            "Stir the tahini with lemon juice until smooth, adjusting thickness with a little water if needed.",
            "Serve the carrots with the tahini dip.");
        Add(59,
            "Dice the apple, banana, and orange.",
            "Toss gently with the mint and serve.");

        // Drinks
        Add(60,
            "Squeeze the lemon juice into a glass of cold water.",
            "Add the mint, stir, and serve unsweetened.");
        Add(61,
            "Heat water and steep the green tea until aromatic.",
            "Remove the leaves or bag and serve hot.");
        Add(62,
            "Brew the black coffee with hot water.",
            "Serve hot without milk or sweetener.");
        Add(63,
            "Chill the coconut water if desired.",
            "Pour into a glass and serve.");
        Add(64,
            "Blend the milk and banana until smooth.",
            "Pour into a glass and serve cold.");
        Add(65,
            "Blend the soy milk and berries until smooth.",
            "Pour into a glass and serve cold.");
        Add(66,
            "Whisk the Greek yogurt with cold water until frothy and drinkable.",
            "Pour into a glass and serve chilled.");
        Add(67,
            "Juice the orange.",
            "Pour into a glass and serve fresh.");

        // Extra breakfasts
        Add(68,
            "Stir the chia seeds into the soy milk until evenly dispersed.",
            "Refrigerate until set into a pudding.",
            "Top with berries and serve cold.");
        Add(69,
            "Warm the cooked quinoa with the soy milk until creamy.",
            "Dice the apple and fold it through with the chia.",
            "Serve warm.");

        return map;
    }
}
