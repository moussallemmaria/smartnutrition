using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

internal static class CatalogModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Food>(entity =>
        {
            entity.ToTable("Foods", "public");
            entity.HasKey(food => food.FoodID);
            entity.Property(food => food.FoodID).ValueGeneratedNever();
            entity.Property(food => food.Name).HasMaxLength(160).IsRequired();
            entity.Property(food => food.CaloriesPer100g).HasPrecision(8, 2);
            entity.Property(food => food.ProteinPer100g).HasPrecision(8, 2);
            entity.Property(food => food.CarbsPer100g).HasPrecision(8, 2);
            entity.Property(food => food.FatPer100g).HasPrecision(8, 2);
            entity.ToTable(table => table.HasCheckConstraint("CK_Foods_Calories", CheckSql.NullOrNonNegative("CaloriesPer100g")));
            entity.ToTable(table => table.HasCheckConstraint("CK_Foods_Protein", CheckSql.NullOrNonNegative("ProteinPer100g")));
            entity.ToTable(table => table.HasCheckConstraint("CK_Foods_Carbs", CheckSql.NullOrNonNegative("CarbsPer100g")));
            entity.ToTable(table => table.HasCheckConstraint("CK_Foods_Fat", CheckSql.NullOrNonNegative("FatPer100g")));
            entity.HasIndex(food => food.Name);
            MapRetirement(entity, "Foods");
            entity.HasData(MealCatalogSeed.Foods);
        });

        modelBuilder.Entity<FoodPrice>(entity =>
        {
            entity.ToTable("FoodPrices", "public");
            entity.HasKey(price => price.FoodPriceID);
            entity.Property(price => price.FoodPriceID).ValueGeneratedNever();
            entity.Property(price => price.PricePer100g).HasPrecision(10, 2);
            entity.Property(price => price.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
            entity.Property(price => price.Source).HasMaxLength(20).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodPrices_Amount",
                CheckSql.Positive("PricePer100g")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodPrices_Source",
                CheckSql.In("Source", DomainRules.PriceSources.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FoodPrices_CurrencyCode",
                CheckSql.CurrencyCode("Currency")));
            entity.HasIndex(price => new { price.FoodID, price.Currency, price.EffectiveOn }).IsUnique();
            entity.HasOne<Food>().WithMany().HasForeignKey(price => price.FoodID);
        });

        modelBuilder.Entity<FoodAllergen>(entity =>
        {
            entity.ToTable("FoodAllergens", "public");
            entity.HasKey(link => new { link.FoodID, link.AllergenID });
            entity.HasOne<Food>().WithMany().HasForeignKey(link => link.FoodID);
            entity.HasOne<Allergen>().WithMany().HasForeignKey(link => link.AllergenID);
            entity.HasData(MealCatalogSeed.FoodAllergens);
        });

        modelBuilder.Entity<Meal>(entity =>
        {
            entity.ToTable("Meals", "public");
            entity.HasKey(meal => meal.MealID);
            entity.Property(meal => meal.MealID).ValueGeneratedNever();
            entity.Property(meal => meal.Name).HasMaxLength(160).IsRequired();
            entity.Property(meal => meal.MealType).HasMaxLength(25).IsRequired();
            entity.Property(meal => meal.Calories).HasPrecision(8, 2);
            entity.Property(meal => meal.ProteinG).HasPrecision(8, 2);
            entity.Property(meal => meal.CarbsG).HasPrecision(8, 2);
            entity.Property(meal => meal.FatG).HasPrecision(8, 2);
            entity.Property(meal => meal.ServingSize).HasMaxLength(80);
            entity.ToTable(table => table.HasCheckConstraint("CK_Meals_MealType", CheckSql.In("MealType", DomainRules.MealTypes.All)));
            entity.ToTable(table => table.HasCheckConstraint("CK_Meals_Calories", CheckSql.NullOrNonNegative("Calories")));
            entity.ToTable(table => table.HasCheckConstraint("CK_Meals_Protein", CheckSql.NullOrNonNegative("ProteinG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_Meals_Carbs", CheckSql.NullOrNonNegative("CarbsG")));
            entity.ToTable(table => table.HasCheckConstraint("CK_Meals_Fat", CheckSql.NullOrNonNegative("FatG")));
            entity.HasIndex(meal => meal.Name);
            MapRetirement(entity, "Meals");
            entity.HasData(MealCatalogSeed.Meals);
        });

        modelBuilder.Entity<MealIngredient>(entity =>
        {
            entity.ToTable("MealIngredients", "public");
            entity.HasKey(ingredient => new { ingredient.MealID, ingredient.FoodID });
            entity.Property(ingredient => ingredient.QuantityGrams).HasPrecision(9, 2).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MealIngredients_Quantity",
                CheckSql.Positive("QuantityGrams")));
            entity.HasOne<Meal>().WithMany().HasForeignKey(ingredient => ingredient.MealID);
            entity.HasOne<Food>().WithMany().HasForeignKey(ingredient => ingredient.FoodID);
            entity.HasData(MealCatalogSeed.MealIngredients);
        });

        modelBuilder.Entity<MealDietaryPreference>(entity =>
        {
            entity.ToTable("MealDietaryPreferences", "public");
            entity.HasKey(link => new { link.MealID, link.DietaryPreferenceID });
            entity.HasIndex(link => link.DietaryPreferenceID);
            entity.HasOne<Meal>().WithMany().HasForeignKey(link => link.MealID);
            entity.HasOne<DietaryPreference>().WithMany().HasForeignKey(link => link.DietaryPreferenceID);
            entity.HasData(MealCatalogSeed.MealDietaryPreferences);
        });

        modelBuilder.Entity<MealCuisine>(entity =>
        {
            entity.ToTable("MealCuisines", "public");
            entity.HasKey(link => new { link.MealID, link.CuisineID });
            entity.HasIndex(link => link.CuisineID);
            entity.HasOne<Meal>().WithMany().HasForeignKey(link => link.MealID);
            entity.HasOne<Cuisine>().WithMany().HasForeignKey(link => link.CuisineID);
            entity.HasData(MealCatalogSeed.MealCuisines);
        });

        modelBuilder.Entity<UserFavoriteMeal>(entity =>
        {
            entity.ToTable("UserFavoriteMeals", "public");
            entity.HasKey(favorite => new { favorite.UserID, favorite.MealID });
            entity.Property(favorite => favorite.SavedAt).IsRequired();
            entity.HasOne<User>().WithMany().HasForeignKey(favorite => favorite.UserID);
            entity.HasOne<Meal>().WithMany().HasForeignKey(favorite => favorite.MealID);
        });

        modelBuilder.Entity<Restaurant>(entity =>
        {
            entity.ToTable("Restaurants", "public");
            entity.HasKey(restaurant => restaurant.RestaurantID);
            entity.Property(restaurant => restaurant.RestaurantID).ValueGeneratedNever();
            entity.Property(restaurant => restaurant.Name).HasMaxLength(160).IsRequired();
            entity.Property(restaurant => restaurant.ExternalReference).HasMaxLength(160);
            entity.HasIndex(restaurant => restaurant.Name);
            MapRetirement(entity, "Restaurants");
        });

        modelBuilder.Entity<RestaurantDish>(entity =>
        {
            entity.ToTable("RestaurantDishes", "public");
            entity.HasKey(dish => dish.DishID);
            entity.Property(dish => dish.DishID).ValueGeneratedNever();
            entity.Property(dish => dish.Name).HasMaxLength(160).IsRequired();
            entity.Property(dish => dish.EstimatedCalories).HasPrecision(8, 2);
            entity.Property(dish => dish.ProteinG).HasPrecision(8, 2);
            entity.Property(dish => dish.CarbsG).HasPrecision(8, 2);
            entity.Property(dish => dish.FatG).HasPrecision(8, 2);
            entity.Property(dish => dish.Price).HasPrecision(10, 2);
            entity.Property(dish => dish.Currency).HasMaxLength(3).IsFixedLength();
            entity.Property(dish => dish.LastUpdatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_RestaurantDishes_Calories",
                CheckSql.NullOrNonNegative("EstimatedCalories")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_RestaurantDishes_Protein",
                CheckSql.NullOrNonNegative("ProteinG")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_RestaurantDishes_Carbs",
                CheckSql.NullOrNonNegative("CarbsG")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_RestaurantDishes_Fat",
                CheckSql.NullOrNonNegative("FatG")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_RestaurantDishes_Price",
                CheckSql.NullOrNonNegative("Price")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_RestaurantDishes_PriceCurrency",
                CheckSql.BothNullOrBothPresent("Price", "Currency")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_RestaurantDishes_CurrencyCode",
                CheckSql.NullOrCurrencyCode("Currency")));
            entity.HasIndex(dish => dish.RestaurantID);
            MapRetirement(entity, "RestaurantDishes");
            entity.HasOne<Restaurant>().WithMany().HasForeignKey(dish => dish.RestaurantID);
        });

        modelBuilder.Entity<DishAllergen>(entity =>
        {
            entity.ToTable("DishAllergens", "public");
            entity.HasKey(link => new { link.DishID, link.AllergenID });
            entity.HasOne<RestaurantDish>().WithMany().HasForeignKey(link => link.DishID);
            entity.HasOne<Allergen>().WithMany().HasForeignKey(link => link.AllergenID);
        });
    }

    // FR-077 catalog retirement, identical on the four catalog tables. Active carries no retirement time; Retired
    // always carries one. The database trigger installed by Scripts/ApplyCatalogRetirement.sql sets the time itself.
    private static void MapRetirement<TEntity>(
        Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<TEntity> entity, string table)
        where TEntity : class, ICatalogRetirable
    {
        entity.Property(item => item.CatalogStatus)
            .HasMaxLength(DomainRules.CatalogStatuses.MaxLength)
            .IsRequired()
            .HasDefaultValue(DomainRules.CatalogStatuses.Active);
        entity.ToTable(t => t.HasCheckConstraint(
            $"CK_{table}_CatalogStatus",
            CheckSql.In("CatalogStatus", DomainRules.CatalogStatuses.All)));
        entity.ToTable(t => t.HasCheckConstraint(
            $"CK_{table}_Retirement",
            "(\"CatalogStatus\" = 'Active' AND \"RetiredAt\" IS NULL) OR (\"CatalogStatus\" = 'Retired' AND \"RetiredAt\" IS NOT NULL)"));
        entity.HasIndex(item => item.CatalogStatus);
    }
}
