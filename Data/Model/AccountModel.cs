using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

internal static class AccountModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users", "public");
            entity.HasKey(user => user.UserID);
            entity.Property(user => user.UserID)
                .ValueGeneratedNever()
                .HasColumnName("UserID");
            entity.Property(user => user.FullName).HasMaxLength(120).IsRequired();
            entity.Property(user => user.Email).HasMaxLength(254).IsRequired();
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.Role).HasMaxLength(25).IsRequired();
            entity.Property(user => user.CreatedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Users_Role",
                CheckSql.In("Role", DomainRules.Roles.All)));
        });

        modelBuilder.Entity<UserProfile>(entity =>
        {
            entity.ToTable("UserProfiles", "public");
            entity.HasKey(profile => profile.UserID);
            entity.Property(profile => profile.UserID).ValueGeneratedNever();
            entity.Property(profile => profile.Gender).HasMaxLength(30);
            entity.Property(profile => profile.HeightCm).HasPrecision(5, 2);
            entity.Property(profile => profile.WeightKg).HasPrecision(6, 2);
            entity.Property(profile => profile.ActivityLevel).HasMaxLength(30);
            entity.Property(profile => profile.WorkoutType).HasMaxLength(80);
            entity.Property(profile => profile.Goal).HasMaxLength(40);
            entity.Property(profile => profile.DailyBudget).HasPrecision(10, 2);
            entity.Property(profile => profile.BudgetCurrency).HasMaxLength(3).IsFixedLength();
            entity.Property(profile => profile.TimeZone)
                .HasMaxLength(64)
                .IsRequired()
                .HasDefaultValue("Asia/Beirut");
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_UserProfiles_Height",
                CheckSql.NullOrPositive("HeightCm")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_UserProfiles_Weight",
                CheckSql.NullOrPositive("WeightKg")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_UserProfiles_Budget",
                CheckSql.NullOrNonNegative("DailyBudget")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_UserProfiles_BudgetCurrency",
                CheckSql.BothNullOrBothPresent("DailyBudget", "BudgetCurrency")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_UserProfiles_BudgetCurrencyCode",
                CheckSql.NullOrCurrencyCode("BudgetCurrency")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_UserProfiles_MealsPerDay",
                "\"PreferredMealsPerDay\" IS NULL OR \"PreferredMealsPerDay\" > 0"));
            entity.HasOne(profile => profile.User)
                .WithOne(user => user.Profile)
                .HasForeignKey<UserProfile>(profile => profile.UserID);
        });

        modelBuilder.Entity<Allergen>(entity =>
        {
            entity.ToTable("Allergens", "public");
            entity.HasKey(allergen => allergen.AllergenID);
            entity.Property(allergen => allergen.AllergenID).ValueGeneratedNever();
            entity.Property(allergen => allergen.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(allergen => allergen.Name).IsUnique();
            entity.HasData(ProfileLookupSeed.Allergens);
        });

        modelBuilder.Entity<UserAllergy>(entity =>
        {
            entity.ToTable("UserAllergies", "public");
            entity.HasKey(link => new { link.UserID, link.AllergenID });
            entity.HasOne<User>().WithMany().HasForeignKey(link => link.UserID);
            entity.HasOne<Allergen>().WithMany().HasForeignKey(link => link.AllergenID);
        });

        modelBuilder.Entity<DietaryPreference>(entity =>
        {
            entity.ToTable("DietaryPreferences", "public");
            entity.HasKey(preference => preference.DietaryPreferenceID);
            entity.Property(preference => preference.DietaryPreferenceID).ValueGeneratedNever();
            entity.Property(preference => preference.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(preference => preference.Name).IsUnique();
            entity.HasData(ProfileLookupSeed.DietaryPreferences);
        });

        modelBuilder.Entity<UserDietaryPreference>(entity =>
        {
            entity.ToTable("UserDietaryPreferences", "public");
            entity.HasKey(link => new { link.UserID, link.DietaryPreferenceID });
            entity.HasOne<User>().WithMany().HasForeignKey(link => link.UserID);
            entity.HasOne<DietaryPreference>().WithMany()
                .HasForeignKey(link => link.DietaryPreferenceID)
                .HasConstraintName("FK_UserDietaryPreferences_Preferences");
        });

        modelBuilder.Entity<Cuisine>(entity =>
        {
            entity.ToTable("Cuisines", "public");
            entity.HasKey(cuisine => cuisine.CuisineID);
            entity.Property(cuisine => cuisine.CuisineID).ValueGeneratedNever();
            entity.Property(cuisine => cuisine.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(cuisine => cuisine.Name).IsUnique();
            entity.HasData(ProfileLookupSeed.Cuisines);
        });

        modelBuilder.Entity<UserCuisine>(entity =>
        {
            entity.ToTable("UserCuisines", "public");
            entity.HasKey(link => new { link.UserID, link.CuisineID });
            entity.HasOne<User>().WithMany().HasForeignKey(link => link.UserID);
            entity.HasOne<Cuisine>().WithMany().HasForeignKey(link => link.CuisineID);
        });

        modelBuilder.Entity<UserFoodDislike>(entity =>
        {
            entity.ToTable("UserFoodDislikes", "public");
            entity.HasKey(dislike => dislike.DislikeID);
            entity.Property(dislike => dislike.DislikeID).ValueGeneratedNever();
            entity.Property(dislike => dislike.CustomName).HasMaxLength(160);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_UserFoodDislikes_Target",
                "(\"FoodID\" IS NOT NULL AND \"CustomName\" IS NULL) OR (\"FoodID\" IS NULL AND \"CustomName\" IS NOT NULL)"));
            entity.HasIndex(dislike => new { dislike.UserID, dislike.FoodID })
                .IsUnique()
                .HasFilter("\"FoodID\" IS NOT NULL")
                .HasDatabaseName("IX_UserFoodDislikes_User_Food");
            entity.HasIndex(dislike => new { dislike.UserID, dislike.CustomName })
                .IsUnique()
                .HasFilter("\"CustomName\" IS NOT NULL")
                .HasDatabaseName("IX_UserFoodDislikes_User_CustomName");
            entity.HasOne<User>().WithMany().HasForeignKey(dislike => dislike.UserID);
            entity.HasOne<Food>().WithMany().HasForeignKey(dislike => dislike.FoodID);
        });

        modelBuilder.Entity<MedicalCondition>(entity =>
        {
            entity.ToTable("MedicalConditions", "public");
            entity.HasKey(condition => condition.ConditionID);
            entity.Property(condition => condition.ConditionID).ValueGeneratedNever();
            entity.Property(condition => condition.ConditionName).HasMaxLength(120).IsRequired();
            entity.Property(condition => condition.ReviewStatus).HasMaxLength(25).IsRequired();
            entity.Property(condition => condition.RecordedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_MedicalConditions_ReviewStatus",
                CheckSql.In("ReviewStatus", DomainRules.ReviewStatuses.All)));
            entity.HasIndex(condition => condition.UserID);
            entity.HasOne<User>().WithMany().HasForeignKey(condition => condition.UserID);
        });

        modelBuilder.Entity<GoalChange>(entity =>
        {
            entity.ToTable("GoalChanges", "public");
            entity.HasKey(change => change.GoalChangeID);
            entity.Property(change => change.GoalChangeID).ValueGeneratedNever();
            entity.Property(change => change.PreviousGoal).HasMaxLength(40);
            entity.Property(change => change.NewGoal).HasMaxLength(40).IsRequired();
            entity.Property(change => change.ChangedAt).IsRequired();
            entity.HasIndex(change => change.UserID);
            entity.HasOne<User>().WithMany().HasForeignKey(change => change.UserID);
        });

        modelBuilder.Entity<PlatformSetting>(entity =>
        {
            entity.ToTable("PlatformSettings", "public");
            entity.HasKey(setting => setting.SettingKey);
            entity.Property(setting => setting.SettingKey).HasMaxLength(80);
            entity.Property(setting => setting.SettingValue).IsRequired();
            entity.Property(setting => setting.UpdatedAt).IsRequired();
        });

        modelBuilder.Entity<AccountDeletionRequest>(entity =>
        {
            entity.ToTable("AccountDeletionRequests", "public");
            entity.HasKey(request => request.DeletionRequestID);
            entity.Property(request => request.DeletionRequestID).ValueGeneratedNever();
            entity.Property(request => request.RequestedAt).IsRequired();
            entity.Property(request => request.Status).HasMaxLength(20).IsRequired();
            entity.Property(request => request.FailureCode).HasMaxLength(80);
            entity.Property(request => request.ProgressCheckpoint).HasMaxLength(40);
            entity.Property(request => request.SubjectFingerprint).HasMaxLength(64);
            entity.HasIndex(request => request.SubjectFingerprint);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_AccountDeletionRequests_Status",
                CheckSql.In("Status", DeletionRequestStatuses.All)));
            entity.HasIndex(request => new { request.UserID, request.RequestedAt });
            entity.HasIndex(request => request.UserID)
                .IsUnique()
                .HasFilter("\"Status\" IN ('Pending', 'Processing', 'Failed')");
            entity.HasOne<User>().WithMany().HasForeignKey(request => request.UserID)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
