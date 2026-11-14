using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddMealCatalogSeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MealCuisines",
                schema: "public",
                columns: table => new
                {
                    MealID = table.Column<Guid>(type: "uuid", nullable: false),
                    CuisineID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealCuisines", x => new { x.MealID, x.CuisineID });
                    table.ForeignKey(
                        name: "FK_MealCuisines_Cuisines_CuisineID",
                        column: x => x.CuisineID,
                        principalSchema: "public",
                        principalTable: "Cuisines",
                        principalColumn: "CuisineID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealCuisines_Meals_MealID",
                        column: x => x.MealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MealDietaryPreferences",
                schema: "public",
                columns: table => new
                {
                    MealID = table.Column<Guid>(type: "uuid", nullable: false),
                    DietaryPreferenceID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealDietaryPreferences", x => new { x.MealID, x.DietaryPreferenceID });
                    table.ForeignKey(
                        name: "FK_MealDietaryPreferences_DietaryPreferences_DietaryPreference~",
                        column: x => x.DietaryPreferenceID,
                        principalSchema: "public",
                        principalTable: "DietaryPreferences",
                        principalColumn: "DietaryPreferenceID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealDietaryPreferences_Meals_MealID",
                        column: x => x.MealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "Foods",
                columns: new[] { "FoodID", "CaloriesPer100g", "CarbsPer100g", "FatPer100g", "Name", "ProteinPer100g" },
                values: new object[,]
                {
                    { new Guid("f2000001-0000-4000-8000-000000000000"), 262m, 55.0m, 2.6m, "Whole wheat pita bread", 9.8m },
                    { new Guid("f2000002-0000-4000-8000-000000000000"), 389m, 66.3m, 6.9m, "Rolled oats", 16.9m },
                    { new Guid("f2000003-0000-4000-8000-000000000000"), 83m, 18.6m, 0.2m, "Bulgur, cooked", 3.1m },
                    { new Guid("f2000004-0000-4000-8000-000000000000"), 123m, 25.6m, 1.0m, "Brown rice, cooked", 2.7m },
                    { new Guid("f2000005-0000-4000-8000-000000000000"), 130m, 28.2m, 0.3m, "White rice, cooked", 2.7m },
                    { new Guid("f2000006-0000-4000-8000-000000000000"), 149m, 30.0m, 1.7m, "Whole wheat pasta, cooked", 5.8m },
                    { new Guid("f2000007-0000-4000-8000-000000000000"), 120m, 21.3m, 1.9m, "Quinoa, cooked", 4.4m },
                    { new Guid("f2000008-0000-4000-8000-000000000000"), 90m, 20.7m, 0.2m, "Sweet potato, baked", 2.0m },
                    { new Guid("f2000009-0000-4000-8000-000000000000"), 87m, 20.1m, 0.1m, "Potato, boiled", 1.9m },
                    { new Guid("f200000a-0000-4000-8000-000000000000"), 164m, 27.4m, 2.6m, "Chickpeas, cooked", 8.9m },
                    { new Guid("f200000b-0000-4000-8000-000000000000"), 116m, 20.1m, 0.4m, "Lentils, cooked", 9.0m },
                    { new Guid("f200000c-0000-4000-8000-000000000000"), 110m, 19.7m, 0.4m, "Fava beans, cooked", 7.6m },
                    { new Guid("f200000d-0000-4000-8000-000000000000"), 166m, 14.3m, 9.6m, "Hummus", 7.9m },
                    { new Guid("f200000e-0000-4000-8000-000000000000"), 595m, 21.0m, 53.8m, "Tahini", 17.0m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), 165m, 0m, 3.6m, "Chicken breast, grilled", 31.0m },
                    { new Guid("f2000010-0000-4000-8000-000000000000"), 217m, 0m, 12.0m, "Lean beef, grilled", 26.0m },
                    { new Guid("f2000011-0000-4000-8000-000000000000"), 250m, 0m, 15.0m, "Lean ground beef, cooked", 26.0m },
                    { new Guid("f2000012-0000-4000-8000-000000000000"), 206m, 0m, 12.4m, "Salmon, baked", 22.0m },
                    { new Guid("f2000013-0000-4000-8000-000000000000"), 124m, 0m, 2.6m, "Sea bass, baked", 23.6m },
                    { new Guid("f2000014-0000-4000-8000-000000000000"), 116m, 0m, 0.8m, "Tuna, canned in water", 25.5m },
                    { new Guid("f2000015-0000-4000-8000-000000000000"), 99m, 0.2m, 0.3m, "Shrimp, cooked", 24.0m },
                    { new Guid("f2000016-0000-4000-8000-000000000000"), 155m, 1.1m, 10.6m, "Eggs, boiled", 12.6m },
                    { new Guid("f2000017-0000-4000-8000-000000000000"), 73m, 3.9m, 1.9m, "Greek yogurt, plain low-fat", 10.0m },
                    { new Guid("f2000018-0000-4000-8000-000000000000"), 154m, 4.5m, 12.0m, "Labneh", 6.0m },
                    { new Guid("f2000019-0000-4000-8000-000000000000"), 264m, 4.1m, 21.3m, "Feta cheese", 14.2m },
                    { new Guid("f200001a-0000-4000-8000-000000000000"), 321m, 2.2m, 25.0m, "Halloumi cheese", 22.0m },
                    { new Guid("f200001b-0000-4000-8000-000000000000"), 42m, 5.0m, 1.0m, "Low-fat milk", 3.4m },
                    { new Guid("f200001c-0000-4000-8000-000000000000"), 144m, 2.8m, 8.7m, "Firm tofu", 15.7m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), 884m, 0m, 100m, "Olive oil", 0m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), 18m, 3.9m, 0.2m, "Tomato", 0.9m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), 15m, 3.6m, 0.1m, "Cucumber", 0.7m },
                    { new Guid("f2000020-0000-4000-8000-000000000000"), 15m, 2.9m, 0.2m, "Lettuce, mixed greens", 1.4m },
                    { new Guid("f2000021-0000-4000-8000-000000000000"), 36m, 6.3m, 0.8m, "Parsley", 3.0m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), 40m, 9.3m, 0.1m, "Onion", 1.1m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), 31m, 6.0m, 0.3m, "Bell pepper", 1.0m },
                    { new Guid("f2000024-0000-4000-8000-000000000000"), 35m, 8.7m, 0.2m, "Eggplant, roasted", 0.8m },
                    { new Guid("f2000025-0000-4000-8000-000000000000"), 17m, 3.1m, 0.3m, "Zucchini", 1.2m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), 23m, 3.6m, 0.4m, "Spinach", 2.9m },
                    { new Guid("f2000027-0000-4000-8000-000000000000"), 35m, 7.2m, 0.4m, "Broccoli", 2.4m },
                    { new Guid("f2000028-0000-4000-8000-000000000000"), 22m, 3.3m, 0.3m, "Mushrooms", 3.1m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), 22m, 6.9m, 0.2m, "Lemon juice", 0.4m },
                    { new Guid("f200002a-0000-4000-8000-000000000000"), 89m, 22.8m, 0.3m, "Banana", 1.1m },
                    { new Guid("f200002b-0000-4000-8000-000000000000"), 52m, 13.8m, 0.2m, "Apple", 0.3m },
                    { new Guid("f200002c-0000-4000-8000-000000000000"), 57m, 14.5m, 0.3m, "Mixed berries", 0.7m },
                    { new Guid("f200002d-0000-4000-8000-000000000000"), 282m, 75.0m, 0.4m, "Dates", 2.5m },
                    { new Guid("f200002e-0000-4000-8000-000000000000"), 579m, 21.6m, 49.9m, "Almonds", 21.2m },
                    { new Guid("f200002f-0000-4000-8000-000000000000"), 654m, 13.7m, 65.2m, "Walnuts", 15.2m },
                    { new Guid("f2000030-0000-4000-8000-000000000000"), 588m, 20.0m, 50.0m, "Peanut butter", 25.0m },
                    { new Guid("f2000031-0000-4000-8000-000000000000"), 304m, 82.4m, 0m, "Honey", 0.3m },
                    { new Guid("f2000032-0000-4000-8000-000000000000"), 276m, 40.0m, 8.0m, "Za'atar spice mix", 9.0m },
                    { new Guid("f2000033-0000-4000-8000-000000000000"), 115m, 6.3m, 10.7m, "Black olives", 0.8m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), 160m, 8.5m, 14.7m, "Avocado", 2.0m },
                    { new Guid("f2000035-0000-4000-8000-000000000000"), 41m, 9.6m, 0.2m, "Carrot", 0.9m },
                    { new Guid("f2000036-0000-4000-8000-000000000000"), 70m, 14.9m, 0.9m, "Fresh mint", 3.8m },
                    { new Guid("f2000037-0000-4000-8000-000000000000"), 47m, 11.8m, 0.1m, "Orange", 0.9m },
                    { new Guid("f2000038-0000-4000-8000-000000000000"), 486m, 42.1m, 30.7m, "Chia seeds", 16.5m },
                    { new Guid("f2000039-0000-4000-8000-000000000000"), 218m, 44.6m, 2.9m, "Corn tortilla", 5.7m },
                    { new Guid("f200003a-0000-4000-8000-000000000000"), 132m, 23.7m, 0.5m, "Black beans, cooked", 8.9m },
                    { new Guid("f200003b-0000-4000-8000-000000000000"), 98m, 3.4m, 4.3m, "Cottage cheese, low-fat", 11.1m },
                    { new Guid("f200003c-0000-4000-8000-000000000000"), 33m, 1.7m, 1.6m, "Soy milk, unsweetened", 2.9m },
                    { new Guid("f200003d-0000-4000-8000-000000000000"), 1m, 0m, 0m, "Green tea, brewed", 0.2m },
                    { new Guid("f200003e-0000-4000-8000-000000000000"), 1m, 0m, 0m, "Coffee, brewed", 0.1m },
                    { new Guid("f200003f-0000-4000-8000-000000000000"), 19m, 3.7m, 0.2m, "Coconut water", 0.7m },
                    { new Guid("f2000040-0000-4000-8000-000000000000"), 104m, 4.0m, 2.0m, "Turkey breast slices", 17.0m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), 247m, 41.0m, 3.4m, "Whole grain bread", 13.0m }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "Meals",
                columns: new[] { "MealID", "Calories", "CarbsG", "FatG", "Instructions", "MealType", "Name", "ProteinG", "ServingSize" },
                values: new object[,]
                {
                    { new Guid("e3000001-0000-4000-8000-000000000000"), 300m, 40.2m, 12.8m, null, "Breakfast", "Labneh and cucumber pita", 10.0m, "1 serving (about 238 g)" },
                    { new Guid("e3000002-0000-4000-8000-000000000000"), 428m, 64.7m, 12.0m, null, "Breakfast", "Foul medames", 19.9m, "1 serving (about 320 g)" },
                    { new Guid("e3000003-0000-4000-8000-000000000000"), 330m, 48.2m, 13.2m, null, "Breakfast", "Za'atar pita with fresh vegetables", 9.0m, "1 serving (about 195 g)" },
                    { new Guid("e3000004-0000-4000-8000-000000000000"), 411m, 58.0m, 13.2m, null, "Breakfast", "Oatmeal with berries and almonds", 19.0m, "1 serving (about 345 g)" },
                    { new Guid("e3000005-0000-4000-8000-000000000000"), 320m, 29.7m, 13.8m, null, "Breakfast", "Greek yogurt parfait", 22.9m, "1 serving (about 305 g)" },
                    { new Guid("e3000006-0000-4000-8000-000000000000"), 408m, 30.9m, 21.6m, null, "Breakfast", "Shakshuka with whole grain bread", 22.7m, "1 serving (about 417 g)" },
                    { new Guid("e3000007-0000-4000-8000-000000000000"), 408m, 23.9m, 22.6m, null, "Breakfast", "Vegetable omelette with toast", 27.1m, "1 serving (about 315 g)" },
                    { new Guid("e3000008-0000-4000-8000-000000000000"), 416m, 28.2m, 21.8m, null, "Breakfast", "Tofu scramble with toast", 31.0m, "1 serving (about 327 g)" },
                    { new Guid("e3000009-0000-4000-8000-000000000000"), 355m, 51.4m, 12.3m, null, "Breakfast", "Peanut butter banana toast", 13.9m, "1 serving (about 180 g)" },
                    { new Guid("e300000a-0000-4000-8000-000000000000"), 394m, 61.7m, 11.0m, null, "Breakfast", "Overnight chia oats", 16.3m, "1 serving (about 385 g)" },
                    { new Guid("e300000b-0000-4000-8000-000000000000"), 352m, 31.8m, 18.5m, null, "Breakfast", "Halloumi and tomato plate", 18.9m, "1 serving (about 303 g)" },
                    { new Guid("e300000c-0000-4000-8000-000000000000"), 344m, 31.9m, 17.3m, null, "Breakfast", "Avocado and egg toast", 16.9m, "1 serving (about 220 g)" },
                    { new Guid("e300000d-0000-4000-8000-000000000000"), 329m, 26.1m, 15.3m, null, "Breakfast", "Cottage cheese and apple bowl", 24.0m, "1 serving (about 315 g)" },
                    { new Guid("e300000e-0000-4000-8000-000000000000"), 302m, 36.7m, 12.8m, null, "Breakfast", "Hummus and avocado toast", 12.9m, "1 serving (about 190 g)" },
                    { new Guid("e300000f-0000-4000-8000-000000000000"), 415m, 9.1m, 33.1m, null, "Breakfast", "Eggs with avocado, feta, and spinach", 21.7m, "1 serving (about 255 g)" },
                    { new Guid("e3000010-0000-4000-8000-000000000000"), 459m, 26.1m, 16.7m, null, "Lunch", "Grilled chicken fattoush", 52.2m, "1 serving (about 450 g)" },
                    { new Guid("e3000011-0000-4000-8000-000000000000"), 516m, 45.9m, 12.5m, null, "Lunch", "Chicken shawarma bowl", 53.6m, "1 serving (about 430 g)" },
                    { new Guid("e3000012-0000-4000-8000-000000000000"), 469m, 76.0m, 8.9m, null, "Lunch", "Lentil soup with pita", 26.4m, "1 serving (about 387 g)" },
                    { new Guid("e3000013-0000-4000-8000-000000000000"), 487m, 71.0m, 13.1m, null, "Lunch", "Mujaddara with yogurt and cucumber", 23.8m, "1 serving (about 460 g)" },
                    { new Guid("e3000014-0000-4000-8000-000000000000"), 375m, 21.7m, 14.8m, null, "Lunch", "Tabbouleh with grilled sea bass", 40.2m, "1 serving (about 415 g)" },
                    { new Guid("e3000015-0000-4000-8000-000000000000"), 533m, 39.6m, 25.1m, null, "Lunch", "Salmon quinoa bowl", 37.8m, "1 serving (about 430 g)" },
                    { new Guid("e3000016-0000-4000-8000-000000000000"), 531m, 33.4m, 26.3m, null, "Lunch", "Beef kafta with salad", 41.4m, "1 serving (about 390 g)" },
                    { new Guid("e3000017-0000-4000-8000-000000000000"), 364m, 24.7m, 12.9m, null, "Lunch", "Tuna and chickpea salad", 38.2m, "1 serving (about 420 g)" },
                    { new Guid("e3000018-0000-4000-8000-000000000000"), 479m, 70.7m, 14.1m, null, "Lunch", "Baked falafel-style chickpea bowl", 21.6m, "1 serving (about 395 g)" },
                    { new Guid("e3000019-0000-4000-8000-000000000000"), 517m, 56.6m, 14.8m, null, "Lunch", "Chicken pasta primavera", 42.3m, "1 serving (about 468 g)" },
                    { new Guid("e300001a-0000-4000-8000-000000000000"), 461m, 52.0m, 9.4m, null, "Lunch", "Shrimp vegetable stir-fry with rice", 42.6m, "1 serving (about 448 g)" },
                    { new Guid("e300001b-0000-4000-8000-000000000000"), 508m, 87.4m, 10.4m, null, "Lunch", "Black bean burrito bowl", 20.4m, "1 serving (about 450 g)" },
                    { new Guid("e300001c-0000-4000-8000-000000000000"), 530m, 56.0m, 22.0m, null, "Lunch", "Tofu vegetable curry with rice", 30.4m, "1 serving (about 468 g)" },
                    { new Guid("e300001d-0000-4000-8000-000000000000"), 426m, 40.4m, 23.6m, null, "Lunch", "Greek salad with chickpeas", 16.7m, "1 serving (about 410 g)" },
                    { new Guid("e300001e-0000-4000-8000-000000000000"), 340m, 41.0m, 8.9m, null, "Lunch", "Turkey and avocado sandwich", 25.4m, "1 serving (about 260 g)" },
                    { new Guid("e300001f-0000-4000-8000-000000000000"), 442m, 10.0m, 23.0m, null, "Lunch", "Grilled chicken and avocado salad", 49.4m, "1 serving (about 380 g)" },
                    { new Guid("e3000020-0000-4000-8000-000000000000"), 570m, 49.3m, 24.4m, null, "Dinner", "Baked salmon with sweet potato", 39.4m, "1 serving (about 465 g)" },
                    { new Guid("e3000021-0000-4000-8000-000000000000"), 447m, 30.4m, 12.9m, null, "Dinner", "Grilled chicken with bulgur pilaf", 52.1m, "1 serving (about 387 g)" },
                    { new Guid("e3000022-0000-4000-8000-000000000000"), 524m, 42.7m, 17.6m, null, "Dinner", "Spiced sea bass with potatoes", 48.8m, "1 serving (about 527 g)" },
                    { new Guid("e3000023-0000-4000-8000-000000000000"), 432m, 38.3m, 16.1m, null, "Dinner", "Zucchini with beef and rice", 32.0m, "1 serving (about 500 g)" },
                    { new Guid("e3000024-0000-4000-8000-000000000000"), 444m, 71.9m, 9.3m, null, "Dinner", "Lentil and vegetable stew", 22.6m, "1 serving (about 468 g)" },
                    { new Guid("e3000025-0000-4000-8000-000000000000"), 516m, 43.7m, 12.6m, null, "Dinner", "Shish tawook with brown rice", 54.3m, "1 serving (about 445 g)" },
                    { new Guid("e3000026-0000-4000-8000-000000000000"), 523m, 86.9m, 14.1m, null, "Dinner", "Eggplant and chickpea maghmour with rice", 16.5m, "1 serving (about 590 g)" },
                    { new Guid("e3000027-0000-4000-8000-000000000000"), 600m, 54.5m, 23.7m, null, "Dinner", "Beef and broccoli stir-fry", 41.3m, "1 serving (about 467 g)" },
                    { new Guid("e3000028-0000-4000-8000-000000000000"), 444m, 51.5m, 11.4m, null, "Dinner", "Shrimp and zucchini pasta", 39.4m, "1 serving (about 458 g)" },
                    { new Guid("e3000029-0000-4000-8000-000000000000"), 491m, 41.2m, 23.4m, null, "Dinner", "Tofu and mushroom quinoa", 34.7m, "1 serving (about 457 g)" },
                    { new Guid("e300002a-0000-4000-8000-000000000000"), 469m, 34.8m, 14.5m, null, "Dinner", "Baked white fish with quinoa", 48.5m, "1 serving (about 397 g)" },
                    { new Guid("e300002b-0000-4000-8000-000000000000"), 521m, 40.8m, 18.0m, null, "Dinner", "Chicken fajita plate", 49.2m, "1 serving (about 395 g)" },
                    { new Guid("e300002c-0000-4000-8000-000000000000"), 508m, 47.7m, 18.5m, null, "Dinner", "Kafta and potato bake", 36.4m, "1 serving (about 470 g)" },
                    { new Guid("e300002d-0000-4000-8000-000000000000"), 521m, 83.0m, 13.7m, null, "Dinner", "Chickpea and spinach curry with rice", 20.8m, "1 serving (about 518 g)" },
                    { new Guid("e300002e-0000-4000-8000-000000000000"), 479m, 11.5m, 29.8m, null, "Dinner", "Salmon with greens", 42.1m, "1 serving (about 368 g)" },
                    { new Guid("e300002f-0000-4000-8000-000000000000"), 432m, 5.5m, 26.5m, null, "Dinner", "Beef and mushroom skillet", 43.8m, "1 serving (about 318 g)" },
                    { new Guid("e3000030-0000-4000-8000-000000000000"), 194m, 25.0m, 10.3m, null, "Snack", "Apple with almonds", 4.7m, "1 serving (about 170 g)" },
                    { new Guid("e3000031-0000-4000-8000-000000000000"), 154m, 14.9m, 3.2m, null, "Snack", "Greek yogurt with honey", 17.0m, "1 serving (about 180 g)" },
                    { new Guid("e3000032-0000-4000-8000-000000000000"), 144m, 19.1m, 6.0m, null, "Snack", "Hummus with vegetable sticks", 6.0m, "1 serving (about 220 g)" },
                    { new Guid("e3000033-0000-4000-8000-000000000000"), 183m, 24.6m, 9.9m, null, "Snack", "Dates and walnuts", 3.0m, "1 serving (about 45 g)" },
                    { new Guid("e3000034-0000-4000-8000-000000000000"), 177m, 25.8m, 7.8m, null, "Snack", "Banana with peanut butter", 4.8m, "1 serving (about 115 g)" },
                    { new Guid("e3000035-0000-4000-8000-000000000000"), 167m, 4.0m, 10.7m, null, "Snack", "Boiled eggs and cucumber", 13.2m, "1 serving (about 180 g)" },
                    { new Guid("e3000036-0000-4000-8000-000000000000"), 101m, 7.8m, 6.2m, null, "Snack", "Labneh with fresh vegetables", 4.2m, "1 serving (about 192 g)" },
                    { new Guid("e3000037-0000-4000-8000-000000000000"), 193m, 16.7m, 6.7m, null, "Snack", "Cottage cheese with berries", 17.2m, "1 serving (about 230 g)" },
                    { new Guid("e3000038-0000-4000-8000-000000000000"), 175m, 21.9m, 7.1m, null, "Snack", "Roasted chickpeas", 7.1m, "1 serving (about 85 g)" },
                    { new Guid("e3000039-0000-4000-8000-000000000000"), 157m, 20.9m, 7.6m, null, "Snack", "Orange with almonds", 4.5m, "1 serving (about 165 g)" },
                    { new Guid("e300003a-0000-4000-8000-000000000000"), 140m, 15.0m, 8.3m, null, "Snack", "Carrots with tahini dip", 3.6m, "1 serving (about 140 g)" },
                    { new Guid("e300003b-0000-4000-8000-000000000000"), 134m, 34.5m, 0.4m, null, "Snack", "Fresh fruit salad", 1.7m, "1 serving (about 222 g)" },
                    { new Guid("e300003c-0000-4000-8000-000000000000"), 10m, 2.8m, 0.1m, null, "Drink", "Fresh mint lemonade, unsweetened", 0.3m, "1 glass (250 ml)" },
                    { new Guid("e300003d-0000-4000-8000-000000000000"), 2m, 0.0m, 0.0m, null, "Drink", "Green tea", 0.5m, "1 cup (250 ml)" },
                    { new Guid("e300003e-0000-4000-8000-000000000000"), 2m, 0.0m, 0.0m, null, "Drink", "Black coffee", 0.2m, "1 cup (240 ml)" },
                    { new Guid("e300003f-0000-4000-8000-000000000000"), 48m, 9.2m, 0.5m, null, "Drink", "Coconut water", 1.8m, "1 glass (250 ml)" },
                    { new Guid("e3000040-0000-4000-8000-000000000000"), 173m, 32.8m, 2.3m, null, "Drink", "Banana milk smoothie", 7.9m, "1 glass (300 ml)" },
                    { new Guid("e3000041-0000-4000-8000-000000000000"), 140m, 18.8m, 4.3m, null, "Drink", "Berry soy smoothie", 8.0m, "1 glass (350 ml)" },
                    { new Guid("e3000042-0000-4000-8000-000000000000"), 88m, 4.7m, 2.3m, null, "Drink", "Ayran yogurt drink", 12.0m, "1 glass (250 ml, yogurt with water)" },
                    { new Guid("e3000043-0000-4000-8000-000000000000"), 94m, 23.6m, 0.2m, null, "Drink", "Fresh orange juice", 1.8m, "1 glass (200 ml)" },
                    { new Guid("e3000044-0000-4000-8000-000000000000"), 269m, 30.5m, 12.7m, null, "Breakfast", "Chia pudding with berries", 11.4m, "1 serving (about 330 g)" },
                    { new Guid("e3000045-0000-4000-8000-000000000000"), 314m, 51.7m, 7.7m, null, "Breakfast", "Quinoa breakfast bowl with apple", 11.4m, "1 serving (about 360 g)" }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "FoodAllergens",
                columns: new[] { "AllergenID", "FoodID" },
                values: new object[,]
                {
                    { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000001-0000-4000-8000-000000000000") },
                    { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000002-0000-4000-8000-000000000000") },
                    { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000003-0000-4000-8000-000000000000") },
                    { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000006-0000-4000-8000-000000000000") },
                    { new Guid("a100000a-0000-4000-8000-000000000000"), new Guid("f200000d-0000-4000-8000-000000000000") },
                    { new Guid("a100000a-0000-4000-8000-000000000000"), new Guid("f200000e-0000-4000-8000-000000000000") },
                    { new Guid("a1000003-0000-4000-8000-000000000000"), new Guid("f2000012-0000-4000-8000-000000000000") },
                    { new Guid("a1000003-0000-4000-8000-000000000000"), new Guid("f2000013-0000-4000-8000-000000000000") },
                    { new Guid("a1000003-0000-4000-8000-000000000000"), new Guid("f2000014-0000-4000-8000-000000000000") },
                    { new Guid("a1000004-0000-4000-8000-000000000000"), new Guid("f2000015-0000-4000-8000-000000000000") },
                    { new Guid("a1000002-0000-4000-8000-000000000000"), new Guid("f2000016-0000-4000-8000-000000000000") },
                    { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f2000017-0000-4000-8000-000000000000") },
                    { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f2000018-0000-4000-8000-000000000000") },
                    { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f2000019-0000-4000-8000-000000000000") },
                    { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f200001a-0000-4000-8000-000000000000") },
                    { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f200001b-0000-4000-8000-000000000000") },
                    { new Guid("a1000009-0000-4000-8000-000000000000"), new Guid("f200001c-0000-4000-8000-000000000000") },
                    { new Guid("a1000006-0000-4000-8000-000000000000"), new Guid("f200002e-0000-4000-8000-000000000000") },
                    { new Guid("a1000006-0000-4000-8000-000000000000"), new Guid("f200002f-0000-4000-8000-000000000000") },
                    { new Guid("a1000007-0000-4000-8000-000000000000"), new Guid("f2000030-0000-4000-8000-000000000000") },
                    { new Guid("a100000a-0000-4000-8000-000000000000"), new Guid("f2000032-0000-4000-8000-000000000000") },
                    { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f200003b-0000-4000-8000-000000000000") },
                    { new Guid("a1000009-0000-4000-8000-000000000000"), new Guid("f200003c-0000-4000-8000-000000000000") },
                    { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000041-0000-4000-8000-000000000000") }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "MealCuisines",
                columns: new[] { "CuisineID", "MealID" },
                values: new object[,]
                {
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") },
                    { new Guid("c1000006-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("c1000008-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") },
                    { new Guid("c1000006-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("c1000007-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") },
                    { new Guid("c100000c-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("c100000e-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("c100000a-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("c100000b-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("c100000e-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("c1000006-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("c1000004-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") },
                    { new Guid("c1000005-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("c100000c-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("c1000007-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") },
                    { new Guid("c100000d-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("c100000a-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("c100000b-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("c1000008-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("c1000006-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("c100000d-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("c100000e-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("c1000001-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("c1000005-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "MealDietaryPreferences",
                columns: new[] { "DietaryPreferenceID", "MealID" },
                values: new object[,]
                {
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") },
                    { new Guid("d1000001-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "MealIngredients",
                columns: new[] { "FoodID", "MealID", "QuantityGrams" },
                values: new object[,]
                {
                    { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000018-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000"), 3m },
                    { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f200000c-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000"), 70m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000032-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f2000002-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f200001b-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200002e-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200002f-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f2000031-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000028-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f200001c-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000030-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000002-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000038-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f200001a-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000033-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000"), 3m },
                    { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200002f-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000031-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f200003b-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f200000d-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f2000019-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f200000b-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000"), 250m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200000b-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000003-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000013-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000012-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000"), 130m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000011-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000"), 130m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000014-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000006-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000"), 160m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000015-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000039-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f200003a-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001c-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000019-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f2000033-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f2000040-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000008-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f2000012-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000003-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000009-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000013-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000"), 180m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000011-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f2000009-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200000b-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000"), 130m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000024-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000010-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000"), 130m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f2000006-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000015-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001c-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000028-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f2000013-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000"), 170m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000"), 7m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000"), 140m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000039-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000009-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f2000011-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000"), 40m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000012-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000"), 170m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f2000010-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000"), 8m },
                    { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f2000028-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200002e-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000"), 20m },
                    { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000"), 170m },
                    { new Guid("f2000031-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200000d-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200002d-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f200002f-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000030-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000018-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000"), 50m },
                    { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000"), 2m },
                    { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200003b-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f200002e-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f2000037-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000"), 15m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000"), 60m },
                    { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000"), 2m },
                    { new Guid("f2000037-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000"), 80m },
                    { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000"), 5m },
                    { new Guid("f200003d-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000"), 250m },
                    { new Guid("f200003e-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000"), 240m },
                    { new Guid("f200003f-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000"), 250m },
                    { new Guid("f200001b-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000"), 250m },
                    { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000"), 120m },
                    { new Guid("f2000037-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000038-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000"), 30m },
                    { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000"), 200m },
                    { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000"), 150m },
                    { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000"), 100m },
                    { new Guid("f2000038-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000"), 10m },
                    { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000"), 100m }
                });

            migrationBuilder.CreateIndex(
                name: "IX_MealCuisines_CuisineID",
                schema: "public",
                table: "MealCuisines",
                column: "CuisineID");

            migrationBuilder.CreateIndex(
                name: "IX_MealDietaryPreferences_DietaryPreferenceID",
                schema: "public",
                table: "MealDietaryPreferences",
                column: "DietaryPreferenceID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MealCuisines",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MealDietaryPreferences",
                schema: "public");

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000001-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000002-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000003-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000006-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a100000a-0000-4000-8000-000000000000"), new Guid("f200000d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a100000a-0000-4000-8000-000000000000"), new Guid("f200000e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000003-0000-4000-8000-000000000000"), new Guid("f2000012-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000003-0000-4000-8000-000000000000"), new Guid("f2000013-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000003-0000-4000-8000-000000000000"), new Guid("f2000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000004-0000-4000-8000-000000000000"), new Guid("f2000015-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000002-0000-4000-8000-000000000000"), new Guid("f2000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f2000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f2000018-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f2000019-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f200001a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f200001b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000009-0000-4000-8000-000000000000"), new Guid("f200001c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000006-0000-4000-8000-000000000000"), new Guid("f200002e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000006-0000-4000-8000-000000000000"), new Guid("f200002f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000007-0000-4000-8000-000000000000"), new Guid("f2000030-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a100000a-0000-4000-8000-000000000000"), new Guid("f2000032-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000001-0000-4000-8000-000000000000"), new Guid("f200003b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000009-0000-4000-8000-000000000000"), new Guid("f200003c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "FoodAllergens",
                keyColumns: new[] { "AllergenID", "FoodID" },
                keyValues: new object[] { new Guid("a1000008-0000-4000-8000-000000000000"), new Guid("f2000041-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000018-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e3000001-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000c-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000002-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000032-0000-4000-8000-000000000000"), new Guid("e3000003-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000002-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001b-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002e-0000-4000-8000-000000000000"), new Guid("e3000004-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002f-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000031-0000-4000-8000-000000000000"), new Guid("e3000005-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000006-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000028-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000007-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001c-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000008-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000030-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e3000009-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000002-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000038-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e300000a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001a-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000033-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e300000b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e300000c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002f-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000031-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003b-0000-4000-8000-000000000000"), new Guid("e300000d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000d-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e300000e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000019-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300000f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000010-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000011-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000b-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e3000012-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000b-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000013-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000003-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000013-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000014-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000012-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e3000015-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000001-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000011-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000016-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000014-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000017-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000021-0000-4000-8000-000000000000"), new Guid("e3000018-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000006-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000019-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000015-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e300001a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000039-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003a-0000-4000-8000-000000000000"), new Guid("e300001b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001c-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300001c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000019-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000033-0000-4000-8000-000000000000"), new Guid("e300001d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000040-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000041-0000-4000-8000-000000000000"), new Guid("e300001e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000020-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300001f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000008-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000012-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000020-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000003-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000021-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000009-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000013-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000022-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000011-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000023-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000009-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000b-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e3000024-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e3000025-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000024-0000-4000-8000-000000000000"), new Guid("e3000026-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000005-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000010-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e3000027-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000006-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000015-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000025-0000-4000-8000-000000000000"), new Guid("e3000028-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001c-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000028-0000-4000-8000-000000000000"), new Guid("e3000029-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000013-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300002a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000f-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000023-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000034-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000039-0000-4000-8000-000000000000"), new Guid("e300002b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000009-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000011-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300002c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000004-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000022-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000012-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000027-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300002e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000010-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000026-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000028-0000-4000-8000-000000000000"), new Guid("e300002f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002e-0000-4000-8000-000000000000"), new Guid("e3000030-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000031-0000-4000-8000-000000000000"), new Guid("e3000031-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000d-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e3000032-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002d-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002f-0000-4000-8000-000000000000"), new Guid("e3000033-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000030-0000-4000-8000-000000000000"), new Guid("e3000034-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000016-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000035-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000018-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001e-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001f-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e3000036-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003b-0000-4000-8000-000000000000"), new Guid("e3000037-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000a-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001d-0000-4000-8000-000000000000"), new Guid("e3000038-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002e-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000037-0000-4000-8000-000000000000"), new Guid("e3000039-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200000e-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000035-0000-4000-8000-000000000000"), new Guid("e300003a-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000037-0000-4000-8000-000000000000"), new Guid("e300003b-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000029-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000036-0000-4000-8000-000000000000"), new Guid("e300003c-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003d-0000-4000-8000-000000000000"), new Guid("e300003d-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003e-0000-4000-8000-000000000000"), new Guid("e300003e-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003f-0000-4000-8000-000000000000"), new Guid("e300003f-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200001b-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002a-0000-4000-8000-000000000000"), new Guid("e3000040-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e3000041-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000017-0000-4000-8000-000000000000"), new Guid("e3000042-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000037-0000-4000-8000-000000000000"), new Guid("e3000043-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002c-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000038-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e3000044-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000007-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200002b-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f2000038-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "MealIngredients",
                keyColumns: new[] { "FoodID", "MealID" },
                keyValues: new object[] { new Guid("f200003c-0000-4000-8000-000000000000"), new Guid("e3000045-0000-4000-8000-000000000000") });

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000001-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000002-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000003-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000004-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000005-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000006-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000007-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000008-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000009-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200000a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200000b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200000c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200000d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200000e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200000f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000010-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000011-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000012-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000013-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000014-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000015-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000016-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000017-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000018-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000019-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200001a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200001b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200001c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200001d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200001e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200001f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000020-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000021-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000022-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000023-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000024-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000025-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000026-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000027-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000028-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000029-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200002a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200002b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200002c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200002d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200002e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200002f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000030-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000031-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000032-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000033-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000034-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000035-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000036-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000037-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000038-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000039-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200003a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200003b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200003c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200003d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200003e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f200003f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000040-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Foods",
                keyColumn: "FoodID",
                keyValue: new Guid("f2000041-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000001-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000002-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000003-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000004-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000005-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000006-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000007-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000008-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000009-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300000a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300000b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300000c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300000d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300000e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300000f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000010-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000011-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000012-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000013-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000014-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000015-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000016-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000017-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000018-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000019-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300001a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300001b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300001c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300001d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300001e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300001f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000020-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000021-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000022-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000023-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000024-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000025-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000026-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000027-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000028-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000029-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300002a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300002b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300002c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300002d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300002e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300002f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000030-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000031-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000032-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000033-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000034-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000035-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000036-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000037-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000038-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000039-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300003a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300003b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300003c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300003d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300003e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e300003f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000040-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000041-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000042-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000043-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000044-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Meals",
                keyColumn: "MealID",
                keyValue: new Guid("e3000045-0000-4000-8000-000000000000"));
        }
    }
}
