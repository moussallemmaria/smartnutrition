using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class SeedProfileLookups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "public",
                table: "Allergens",
                columns: new[] { "AllergenID", "Name" },
                values: new object[,]
                {
                    { new Guid("a1000001-0000-4000-8000-000000000000"), "Milk" },
                    { new Guid("a1000002-0000-4000-8000-000000000000"), "Eggs" },
                    { new Guid("a1000003-0000-4000-8000-000000000000"), "Fish" },
                    { new Guid("a1000004-0000-4000-8000-000000000000"), "Crustacean shellfish" },
                    { new Guid("a1000005-0000-4000-8000-000000000000"), "Molluscs" },
                    { new Guid("a1000006-0000-4000-8000-000000000000"), "Tree nuts" },
                    { new Guid("a1000007-0000-4000-8000-000000000000"), "Peanuts" },
                    { new Guid("a1000008-0000-4000-8000-000000000000"), "Gluten" },
                    { new Guid("a1000009-0000-4000-8000-000000000000"), "Soy" },
                    { new Guid("a100000a-0000-4000-8000-000000000000"), "Sesame" },
                    { new Guid("a100000b-0000-4000-8000-000000000000"), "Mustard" },
                    { new Guid("a100000c-0000-4000-8000-000000000000"), "Celery" },
                    { new Guid("a100000d-0000-4000-8000-000000000000"), "Lupin" },
                    { new Guid("a100000e-0000-4000-8000-000000000000"), "Sulphites" }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "Cuisines",
                columns: new[] { "CuisineID", "Name" },
                values: new object[,]
                {
                    { new Guid("c1000001-0000-4000-8000-000000000000"), "Lebanese" },
                    { new Guid("c1000002-0000-4000-8000-000000000000"), "Middle Eastern" },
                    { new Guid("c1000003-0000-4000-8000-000000000000"), "Mediterranean" },
                    { new Guid("c1000004-0000-4000-8000-000000000000"), "Armenian" },
                    { new Guid("c1000005-0000-4000-8000-000000000000"), "Turkish" },
                    { new Guid("c1000006-0000-4000-8000-000000000000"), "Greek" },
                    { new Guid("c1000007-0000-4000-8000-000000000000"), "Italian" },
                    { new Guid("c1000008-0000-4000-8000-000000000000"), "French" },
                    { new Guid("c1000009-0000-4000-8000-000000000000"), "American" },
                    { new Guid("c100000a-0000-4000-8000-000000000000"), "Mexican" },
                    { new Guid("c100000b-0000-4000-8000-000000000000"), "Indian" },
                    { new Guid("c100000c-0000-4000-8000-000000000000"), "Chinese" },
                    { new Guid("c100000d-0000-4000-8000-000000000000"), "Japanese" },
                    { new Guid("c100000e-0000-4000-8000-000000000000"), "Thai" },
                    { new Guid("c100000f-0000-4000-8000-000000000000"), "Korean" }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "DietaryPreferences",
                columns: new[] { "DietaryPreferenceID", "Name" },
                values: new object[,]
                {
                    { new Guid("d1000001-0000-4000-8000-000000000000"), "Vegetarian" },
                    { new Guid("d1000002-0000-4000-8000-000000000000"), "Vegan" },
                    { new Guid("d1000003-0000-4000-8000-000000000000"), "Pescatarian" },
                    { new Guid("d1000004-0000-4000-8000-000000000000"), "Halal" },
                    { new Guid("d1000005-0000-4000-8000-000000000000"), "Kosher" },
                    { new Guid("d1000006-0000-4000-8000-000000000000"), "Gluten-free" },
                    { new Guid("d1000007-0000-4000-8000-000000000000"), "Dairy-free" },
                    { new Guid("d1000008-0000-4000-8000-000000000000"), "Lactose-free" },
                    { new Guid("d1000009-0000-4000-8000-000000000000"), "Low-carb" },
                    { new Guid("d100000a-0000-4000-8000-000000000000"), "Keto" },
                    { new Guid("d100000b-0000-4000-8000-000000000000"), "High-protein" },
                    { new Guid("d100000c-0000-4000-8000-000000000000"), "Low-sodium" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000001-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000002-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000003-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000004-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000005-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000006-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000007-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000008-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a1000009-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a100000a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a100000b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a100000c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a100000d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Allergens",
                keyColumn: "AllergenID",
                keyValue: new Guid("a100000e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000001-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000002-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000003-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000004-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000005-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000006-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000007-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000008-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c1000009-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c100000a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c100000b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c100000c-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c100000d-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c100000e-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "Cuisines",
                keyColumn: "CuisineID",
                keyValue: new Guid("c100000f-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000001-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000002-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000003-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000004-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000005-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000006-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000007-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000008-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d1000009-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d100000a-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d100000b-0000-4000-8000-000000000000"));

            migrationBuilder.DeleteData(
                schema: "public",
                table: "DietaryPreferences",
                keyColumn: "DietaryPreferenceID",
                keyValue: new Guid("d100000c-0000-4000-8000-000000000000"));
        }
    }
}
