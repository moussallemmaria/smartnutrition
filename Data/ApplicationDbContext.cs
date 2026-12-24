using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<User> Users => Set<User>();
        public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
        public DbSet<Allergen> Allergens => Set<Allergen>();
        public DbSet<UserAllergy> UserAllergies => Set<UserAllergy>();
        public DbSet<DietaryPreference> DietaryPreferences => Set<DietaryPreference>();
        public DbSet<UserDietaryPreference> UserDietaryPreferences => Set<UserDietaryPreference>();
        public DbSet<Cuisine> Cuisines => Set<Cuisine>();
        public DbSet<UserCuisine> UserCuisines => Set<UserCuisine>();
        public DbSet<UserFoodDislike> UserFoodDislikes => Set<UserFoodDislike>();
        public DbSet<MedicalCondition> MedicalConditions => Set<MedicalCondition>();
        public DbSet<GoalChange> GoalChanges => Set<GoalChange>();
        public DbSet<AccountDeletionRequest> AccountDeletionRequests => Set<AccountDeletionRequest>();
        public DbSet<PlatformSetting> PlatformSettings => Set<PlatformSetting>();
        public DbSet<AdminAuditEntry> AdminAuditLog => Set<AdminAuditEntry>();

        public DbSet<Food> Foods => Set<Food>();
        public DbSet<FoodPrice> FoodPrices => Set<FoodPrice>();
        public DbSet<FoodAllergen> FoodAllergens => Set<FoodAllergen>();
        public DbSet<Meal> Meals => Set<Meal>();
        public DbSet<MealIngredient> MealIngredients => Set<MealIngredient>();
        public DbSet<MealDietaryPreference> MealDietaryPreferences => Set<MealDietaryPreference>();
        public DbSet<MealCuisine> MealCuisines => Set<MealCuisine>();
        public DbSet<UserFavoriteMeal> UserFavoriteMeals => Set<UserFavoriteMeal>();
        public DbSet<Restaurant> Restaurants => Set<Restaurant>();
        public DbSet<RestaurantDish> RestaurantDishes => Set<RestaurantDish>();
        public DbSet<DishAllergen> DishAllergens => Set<DishAllergen>();

        public DbSet<NutritionAssessment> NutritionAssessments => Set<NutritionAssessment>();
        public DbSet<BodyAssessment> BodyAssessments => Set<BodyAssessment>();
        public DbSet<MediaFile> MediaFiles => Set<MediaFile>();
        public DbSet<BodyPhotoStorageCleanup> BodyPhotoStorageCleanups => Set<BodyPhotoStorageCleanup>();
        public DbSet<MealPlan> MealPlans => Set<MealPlan>();
        public DbSet<PlanDay> PlanDays => Set<PlanDay>();
        public DbSet<ScheduledWaterIntake> ScheduledWaterIntakes => Set<ScheduledWaterIntake>();
        public DbSet<MealSlot> MealSlots => Set<MealSlot>();
        public DbSet<MealOption> MealOptions => Set<MealOption>();
        public DbSet<MealChange> MealChanges => Set<MealChange>();
        public DbSet<DailyMealSwapQuota> DailyMealSwapQuotas => Set<DailyMealSwapQuota>();
        public DbSet<RestaurantSlotOption> RestaurantSlotOptions => Set<RestaurantSlotOption>();
        public DbSet<PlanQuestionnaire> PlanQuestionnaires => Set<PlanQuestionnaire>();
        public DbSet<PlanQuestionnaireAnswer> PlanQuestionnaireAnswers => Set<PlanQuestionnaireAnswer>();

        public DbSet<FoodLog> FoodLogs => Set<FoodLog>();
        public DbSet<FoodLogItem> FoodLogItems => Set<FoodLogItem>();
        public DbSet<WaterLog> WaterLogs => Set<WaterLog>();
        public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
        public DbSet<ProgressRecord> ProgressRecords => Set<ProgressRecord>();
        public DbSet<ProgressMeasurement> ProgressMeasurements => Set<ProgressMeasurement>();
        public DbSet<FoodPhotoAnalysis> FoodPhotoAnalyses => Set<FoodPhotoAnalysis>();
        public DbSet<FoodPhotoAnalysisItem> FoodPhotoAnalysisItems => Set<FoodPhotoAnalysisItem>();
        public DbSet<GroceryList> GroceryLists => Set<GroceryList>();
        public DbSet<GroceryListItem> GroceryListItems => Set<GroceryListItem>();
        public DbSet<AiConversation> AiConversations => Set<AiConversation>();
        public DbSet<AiMessage> AiMessages => Set<AiMessage>();
        public DbSet<WeeklyNutritionReport> WeeklyNutritionReports => Set<WeeklyNutritionReport>();

        public DbSet<Clinic> Clinics => Set<Clinic>();
        public DbSet<Dietitian> Dietitians => Set<Dietitian>();
        public DbSet<DietitianLanguage> DietitianLanguages => Set<DietitianLanguage>();
        public DbSet<DietitianAvailability> DietitianAvailability => Set<DietitianAvailability>();
        public DbSet<ClientAssignment> ClientAssignments => Set<ClientAssignment>();
        public DbSet<Appointment> Appointments => Set<Appointment>();
        public DbSet<DietitianClinicChange> DietitianClinicChanges => Set<DietitianClinicChange>();
        public DbSet<DietitianApplication> DietitianApplications => Set<DietitianApplication>();
        public DbSet<DietitianAvailabilityChange> DietitianAvailabilityChanges => Set<DietitianAvailabilityChange>();

        public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
        public DbSet<PlanEntitlement> PlanEntitlements => Set<PlanEntitlement>();
        public DbSet<FeatureUsageEvent> FeatureUsageEvents => Set<FeatureUsageEvent>();
        public DbSet<Subscription> Subscriptions => Set<Subscription>();
        public DbSet<SubscriptionPeriod> SubscriptionPeriods => Set<SubscriptionPeriod>();
        public DbSet<Payment> Payments => Set<Payment>();
        public DbSet<PaymentCallbackEvent> PaymentCallbackEvents => Set<PaymentCallbackEvent>();
        public DbSet<PaymentConfirmationEmail> PaymentConfirmationEmails => Set<PaymentConfirmationEmail>();
        public DbSet<ClinicPlatformFee> ClinicPlatformFees => Set<ClinicPlatformFee>();
        public DbSet<PlatformFeeSchedule> PlatformFeeSchedules => Set<PlatformFeeSchedule>();
        public DbSet<Notification> Notifications => Set<Notification>();
        public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            AccountModel.Configure(modelBuilder);
            CatalogModel.Configure(modelBuilder);
            TrackingModel.Configure(modelBuilder);
            PlanningModel.Configure(modelBuilder);
            ProfessionalModel.Configure(modelBuilder);
            BillingModel.Configure(modelBuilder);

            foreach (var property in modelBuilder.Model.GetEntityTypes()
                .SelectMany(entity => entity.GetProperties()))
            {
                if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                {
                    property.SetColumnType("timestamp with time zone");
                }
            }

            // Keep historical and health records from being removed through a parent delete.
            // A deletion request is the exception: removing the user row clears that link.
            // FR-069: so is the payment callback log, so FR-004 can still delete a user's payment rows;
            // the log row stays and only loses its PaymentID. FR-070: the confirmation email marker is removed with its payment.
            foreach (var foreignKey in modelBuilder.Model.GetEntityTypes()
                .SelectMany(entity => entity.GetForeignKeys()))
            {
                if (foreignKey.DeclaringEntityType.ClrType == typeof(AccountDeletionRequest)
                    || foreignKey.DeclaringEntityType.ClrType == typeof(PaymentCallbackEvent)
                    || foreignKey.DeclaringEntityType.ClrType == typeof(PaymentConfirmationEmail))
                {
                    continue;
                }

                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }
    }
}
