CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016120848_CreateUsersTable') THEN
    CREATE TABLE public."Users" (
        "UserID" uuid NOT NULL,
        "FullName" character varying(120) NOT NULL,
        "Email" character varying(254) NOT NULL,
        "Role" character varying(25) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Users" PRIMARY KEY ("UserID")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016120848_CreateUsersTable') THEN
    CREATE UNIQUE INDEX "IX_Users_Email" ON public."Users" ("Email");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016120848_CreateUsersTable') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261016120848_CreateUsersTable', '9.0.0');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."ActivityLogs" (
        "ActivityID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "ActivityDate" date NOT NULL,
        "ActivityType" character varying(80) NOT NULL,
        "DurationMinutes" integer,
        "Steps" integer,
        CONSTRAINT "PK_ActivityLogs" PRIMARY KEY ("ActivityID"),
        CONSTRAINT "CK_ActivityLogs_Duration" CHECK ("DurationMinutes" IS NULL OR "DurationMinutes" > 0),
        CONSTRAINT "CK_ActivityLogs_Steps" CHECK ("Steps" IS NULL OR "Steps" >= 0),
        CONSTRAINT "FK_ActivityLogs_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."AiConversations" (
        "ConversationID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_AiConversations" PRIMARY KEY ("ConversationID"),
        CONSTRAINT "FK_AiConversations_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Allergens" (
        "AllergenID" uuid NOT NULL,
        "Name" character varying(100) NOT NULL,
        CONSTRAINT "PK_Allergens" PRIMARY KEY ("AllergenID")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."BodyAssessments" (
        "BodyAssessmentID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "EstimateSummary" text,
        "PhotoRetentionChoice" boolean NOT NULL,
        CONSTRAINT "PK_BodyAssessments" PRIMARY KEY ("BodyAssessmentID"),
        CONSTRAINT "FK_BodyAssessments_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Clinics" (
        "ClinicID" uuid NOT NULL,
        "ClinicName" character varying(160) NOT NULL,
        "Address" text,
        "ManagerUserID" uuid NOT NULL,
        CONSTRAINT "PK_Clinics" PRIMARY KEY ("ClinicID"),
        CONSTRAINT "FK_Clinics_Users_ManagerUserID" FOREIGN KEY ("ManagerUserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Cuisines" (
        "CuisineID" uuid NOT NULL,
        "Name" character varying(100) NOT NULL,
        CONSTRAINT "PK_Cuisines" PRIMARY KEY ("CuisineID")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."DietaryPreferences" (
        "DietaryPreferenceID" uuid NOT NULL,
        "Name" character varying(100) NOT NULL,
        CONSTRAINT "PK_DietaryPreferences" PRIMARY KEY ("DietaryPreferenceID")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Foods" (
        "FoodID" uuid NOT NULL,
        "Name" character varying(160) NOT NULL,
        "CaloriesPer100g" numeric(8,2),
        "ProteinPer100g" numeric(8,2),
        "CarbsPer100g" numeric(8,2),
        "FatPer100g" numeric(8,2),
        CONSTRAINT "PK_Foods" PRIMARY KEY ("FoodID"),
        CONSTRAINT "CK_Foods_Calories" CHECK ("CaloriesPer100g" IS NULL OR "CaloriesPer100g" >= 0),
        CONSTRAINT "CK_Foods_Carbs" CHECK ("CarbsPer100g" IS NULL OR "CarbsPer100g" >= 0),
        CONSTRAINT "CK_Foods_Fat" CHECK ("FatPer100g" IS NULL OR "FatPer100g" >= 0),
        CONSTRAINT "CK_Foods_Protein" CHECK ("ProteinPer100g" IS NULL OR "ProteinPer100g" >= 0)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."GoalChanges" (
        "GoalChangeID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "PreviousGoal" character varying(40),
        "NewGoal" character varying(40) NOT NULL,
        "ChangedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_GoalChanges" PRIMARY KEY ("GoalChangeID"),
        CONSTRAINT "FK_GoalChanges_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Meals" (
        "MealID" uuid NOT NULL,
        "Name" character varying(160) NOT NULL,
        "MealType" character varying(25) NOT NULL,
        "Calories" numeric(8,2),
        "ProteinG" numeric(8,2),
        "CarbsG" numeric(8,2),
        "FatG" numeric(8,2),
        "ServingSize" character varying(80),
        "Instructions" text,
        CONSTRAINT "PK_Meals" PRIMARY KEY ("MealID"),
        CONSTRAINT "CK_Meals_Calories" CHECK ("Calories" IS NULL OR "Calories" >= 0),
        CONSTRAINT "CK_Meals_Carbs" CHECK ("CarbsG" IS NULL OR "CarbsG" >= 0),
        CONSTRAINT "CK_Meals_Fat" CHECK ("FatG" IS NULL OR "FatG" >= 0),
        CONSTRAINT "CK_Meals_MealType" CHECK ("MealType" IN ('Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink')),
        CONSTRAINT "CK_Meals_Protein" CHECK ("ProteinG" IS NULL OR "ProteinG" >= 0)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."MedicalConditions" (
        "ConditionID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "ConditionName" character varying(120) NOT NULL,
        "ReviewStatus" character varying(25) NOT NULL,
        "AutomaticPlanningAllowed" boolean NOT NULL,
        "RecordedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_MedicalConditions" PRIMARY KEY ("ConditionID"),
        CONSTRAINT "CK_MedicalConditions_ReviewStatus" CHECK ("ReviewStatus" IN ('Pending', 'Reviewed')),
        CONSTRAINT "FK_MedicalConditions_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."NotificationPreferences" (
        "UserID" uuid NOT NULL,
        "NotificationType" character varying(40) NOT NULL,
        "IsEnabled" boolean NOT NULL,
        "PreferredTime" time without time zone,
        CONSTRAINT "PK_NotificationPreferences" PRIMARY KEY ("UserID", "NotificationType"),
        CONSTRAINT "CK_NotificationPreferences_Type" CHECK ("NotificationType" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress')),
        CONSTRAINT "FK_NotificationPreferences_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Notifications" (
        "NotificationID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "Message" text NOT NULL,
        "NotificationType" character varying(40) NOT NULL,
        "ScheduledAt" timestamp with time zone,
        "SentAt" timestamp with time zone,
        CONSTRAINT "PK_Notifications" PRIMARY KEY ("NotificationID"),
        CONSTRAINT "CK_Notifications_Type" CHECK ("NotificationType" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress')),
        CONSTRAINT "FK_Notifications_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."NutritionAssessments" (
        "AssessmentID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "AssessedAt" timestamp with time zone NOT NULL,
        "EstimatedBMI" numeric(5,2) NOT NULL,
        "EstimatedTDEE" numeric(8,2) NOT NULL,
        "CalorieTarget" numeric(8,2) NOT NULL,
        "ProteinTargetG" numeric(8,2) NOT NULL,
        "CarbTargetG" numeric(8,2) NOT NULL,
        "FatTargetG" numeric(8,2) NOT NULL,
        "WaterTargetMl" integer NOT NULL,
        CONSTRAINT "PK_NutritionAssessments" PRIMARY KEY ("AssessmentID"),
        CONSTRAINT "CK_NutritionAssessments_BMI" CHECK ("EstimatedBMI" > 0),
        CONSTRAINT "CK_NutritionAssessments_Calories" CHECK ("CalorieTarget" > 0),
        CONSTRAINT "CK_NutritionAssessments_Carbs" CHECK ("CarbTargetG" >= 0),
        CONSTRAINT "CK_NutritionAssessments_Fat" CHECK ("FatTargetG" >= 0),
        CONSTRAINT "CK_NutritionAssessments_Protein" CHECK ("ProteinTargetG" >= 0),
        CONSTRAINT "CK_NutritionAssessments_TDEE" CHECK ("EstimatedTDEE" > 0),
        CONSTRAINT "CK_NutritionAssessments_Water" CHECK ("WaterTargetMl" > 0),
        CONSTRAINT "FK_NutritionAssessments_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."PlatformSettings" (
        "SettingKey" character varying(80) NOT NULL,
        "SettingValue" text NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_PlatformSettings" PRIMARY KEY ("SettingKey")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."ProgressRecords" (
        "ProgressID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "RecordedOn" date NOT NULL,
        "WeightKg" numeric(6,2),
        "Notes" text,
        CONSTRAINT "PK_ProgressRecords" PRIMARY KEY ("ProgressID"),
        CONSTRAINT "CK_ProgressRecords_Weight" CHECK ("WeightKg" IS NULL OR "WeightKg" > 0),
        CONSTRAINT "FK_ProgressRecords_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Restaurants" (
        "RestaurantID" uuid NOT NULL,
        "Name" character varying(160) NOT NULL,
        "Location" text,
        "ExternalReference" character varying(160),
        CONSTRAINT "PK_Restaurants" PRIMARY KEY ("RestaurantID")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."SubscriptionPlans" (
        "SubscriptionPlanID" uuid NOT NULL,
        "Code" character varying(20) NOT NULL,
        "Name" character varying(80) NOT NULL,
        CONSTRAINT "PK_SubscriptionPlans" PRIMARY KEY ("SubscriptionPlanID")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."UserProfiles" (
        "UserID" uuid NOT NULL,
        "DateOfBirth" date,
        "Gender" character varying(30),
        "HeightCm" numeric(5,2),
        "WeightKg" numeric(6,2),
        "ActivityLevel" character varying(30),
        "WorkoutType" character varying(80),
        "Goal" character varying(40),
        "DailyBudget" numeric(10,2),
        "PreferredMealsPerDay" smallint,
        CONSTRAINT "PK_UserProfiles" PRIMARY KEY ("UserID"),
        CONSTRAINT "CK_UserProfiles_Budget" CHECK ("DailyBudget" IS NULL OR "DailyBudget" >= 0),
        CONSTRAINT "CK_UserProfiles_Height" CHECK ("HeightCm" IS NULL OR "HeightCm" > 0),
        CONSTRAINT "CK_UserProfiles_MealsPerDay" CHECK ("PreferredMealsPerDay" IS NULL OR "PreferredMealsPerDay" > 0),
        CONSTRAINT "CK_UserProfiles_Weight" CHECK ("WeightKg" IS NULL OR "WeightKg" > 0),
        CONSTRAINT "FK_UserProfiles_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."WaterLogs" (
        "WaterLogID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "ConsumedAt" timestamp with time zone NOT NULL,
        "AmountMl" integer NOT NULL,
        CONSTRAINT "PK_WaterLogs" PRIMARY KEY ("WaterLogID"),
        CONSTRAINT "CK_WaterLogs_Amount" CHECK ("AmountMl" > 0),
        CONSTRAINT "FK_WaterLogs_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."WeeklyNutritionReports" (
        "ReportID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "WeekStartDate" date NOT NULL,
        "WeekEndDate" date NOT NULL,
        "Summary" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_WeeklyNutritionReports" PRIMARY KEY ("ReportID"),
        CONSTRAINT "CK_WeeklyNutritionReports_Dates" CHECK ("WeekStartDate" <= "WeekEndDate"),
        CONSTRAINT "FK_WeeklyNutritionReports_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."AiMessages" (
        "MessageID" uuid NOT NULL,
        "ConversationID" uuid NOT NULL,
        "Sender" character varying(20) NOT NULL,
        "Outcome" character varying(20) NOT NULL,
        "Body" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_AiMessages" PRIMARY KEY ("MessageID"),
        CONSTRAINT "CK_AiMessages_Outcome" CHECK ("Outcome" IN ('Answered', 'Refused')),
        CONSTRAINT "CK_AiMessages_Sender" CHECK ("Sender" IN ('User', 'Assistant')),
        CONSTRAINT "FK_AiMessages_AiConversations_ConversationID" FOREIGN KEY ("ConversationID") REFERENCES public."AiConversations" ("ConversationID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."UserAllergies" (
        "UserID" uuid NOT NULL,
        "AllergenID" uuid NOT NULL,
        CONSTRAINT "PK_UserAllergies" PRIMARY KEY ("UserID", "AllergenID"),
        CONSTRAINT "FK_UserAllergies_Allergens_AllergenID" FOREIGN KEY ("AllergenID") REFERENCES public."Allergens" ("AllergenID") ON DELETE RESTRICT,
        CONSTRAINT "FK_UserAllergies_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Dietitians" (
        "DietitianID" uuid NOT NULL,
        "Specialization" character varying(120),
        "VerificationStatus" character varying(25) NOT NULL,
        "ConsultationPrice" numeric(10,2),
        "ClinicID" uuid,
        "OffersOnline" boolean NOT NULL,
        "OffersInPerson" boolean NOT NULL,
        CONSTRAINT "PK_Dietitians" PRIMARY KEY ("DietitianID"),
        CONSTRAINT "CK_Dietitians_Price" CHECK ("ConsultationPrice" IS NULL OR "ConsultationPrice" >= 0),
        CONSTRAINT "CK_Dietitians_Verification" CHECK ("VerificationStatus" IN ('Pending', 'Verified', 'Rejected')),
        CONSTRAINT "FK_Dietitians_Clinics_ClinicID" FOREIGN KEY ("ClinicID") REFERENCES public."Clinics" ("ClinicID") ON DELETE RESTRICT,
        CONSTRAINT "FK_Dietitians_Users_DietitianID" FOREIGN KEY ("DietitianID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."UserCuisines" (
        "UserID" uuid NOT NULL,
        "CuisineID" uuid NOT NULL,
        CONSTRAINT "PK_UserCuisines" PRIMARY KEY ("UserID", "CuisineID"),
        CONSTRAINT "FK_UserCuisines_Cuisines_CuisineID" FOREIGN KEY ("CuisineID") REFERENCES public."Cuisines" ("CuisineID") ON DELETE RESTRICT,
        CONSTRAINT "FK_UserCuisines_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."UserDietaryPreferences" (
        "UserID" uuid NOT NULL,
        "DietaryPreferenceID" uuid NOT NULL,
        CONSTRAINT "PK_UserDietaryPreferences" PRIMARY KEY ("UserID", "DietaryPreferenceID"),
        CONSTRAINT "FK_UserDietaryPreferences_Preferences" FOREIGN KEY ("DietaryPreferenceID") REFERENCES public."DietaryPreferences" ("DietaryPreferenceID") ON DELETE RESTRICT,
        CONSTRAINT "FK_UserDietaryPreferences_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."FoodAllergens" (
        "FoodID" uuid NOT NULL,
        "AllergenID" uuid NOT NULL,
        CONSTRAINT "PK_FoodAllergens" PRIMARY KEY ("FoodID", "AllergenID"),
        CONSTRAINT "FK_FoodAllergens_Allergens_AllergenID" FOREIGN KEY ("AllergenID") REFERENCES public."Allergens" ("AllergenID") ON DELETE RESTRICT,
        CONSTRAINT "FK_FoodAllergens_Foods_FoodID" FOREIGN KEY ("FoodID") REFERENCES public."Foods" ("FoodID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."UserFoodDislikes" (
        "DislikeID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "FoodID" uuid,
        "CustomName" character varying(160),
        CONSTRAINT "PK_UserFoodDislikes" PRIMARY KEY ("DislikeID"),
        CONSTRAINT "CK_UserFoodDislikes_Target" CHECK (("FoodID" IS NOT NULL AND "CustomName" IS NULL) OR ("FoodID" IS NULL AND "CustomName" IS NOT NULL)),
        CONSTRAINT "FK_UserFoodDislikes_Foods_FoodID" FOREIGN KEY ("FoodID") REFERENCES public."Foods" ("FoodID") ON DELETE RESTRICT,
        CONSTRAINT "FK_UserFoodDislikes_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."FoodLogs" (
        "FoodLogID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "MealID" uuid,
        "ConsumedAt" timestamp with time zone NOT NULL,
        "QuantityGrams" numeric(9,2) NOT NULL,
        "EstimatedCalories" numeric(8,2),
        "Source" character varying(25) NOT NULL,
        "ConfirmedByUser" boolean NOT NULL,
        CONSTRAINT "PK_FoodLogs" PRIMARY KEY ("FoodLogID"),
        CONSTRAINT "CK_FoodLogs_Calories" CHECK ("EstimatedCalories" IS NULL OR "EstimatedCalories" >= 0),
        CONSTRAINT "CK_FoodLogs_Quantity" CHECK ("QuantityGrams" > 0),
        CONSTRAINT "CK_FoodLogs_Source" CHECK ("Source" IN ('Manual', 'Plan', 'AI')),
        CONSTRAINT "FK_FoodLogs_Meals_MealID" FOREIGN KEY ("MealID") REFERENCES public."Meals" ("MealID") ON DELETE RESTRICT,
        CONSTRAINT "FK_FoodLogs_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."MealIngredients" (
        "MealID" uuid NOT NULL,
        "FoodID" uuid NOT NULL,
        "QuantityGrams" numeric(9,2) NOT NULL,
        CONSTRAINT "PK_MealIngredients" PRIMARY KEY ("MealID", "FoodID"),
        CONSTRAINT "CK_MealIngredients_Quantity" CHECK ("QuantityGrams" > 0),
        CONSTRAINT "FK_MealIngredients_Foods_FoodID" FOREIGN KEY ("FoodID") REFERENCES public."Foods" ("FoodID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealIngredients_Meals_MealID" FOREIGN KEY ("MealID") REFERENCES public."Meals" ("MealID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."UserFavoriteMeals" (
        "UserID" uuid NOT NULL,
        "MealID" uuid NOT NULL,
        "SavedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_UserFavoriteMeals" PRIMARY KEY ("UserID", "MealID"),
        CONSTRAINT "FK_UserFavoriteMeals_Meals_MealID" FOREIGN KEY ("MealID") REFERENCES public."Meals" ("MealID") ON DELETE RESTRICT,
        CONSTRAINT "FK_UserFavoriteMeals_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."MealPlans" (
        "PlanID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "AssessmentID" uuid NOT NULL,
        "StartDate" date NOT NULL,
        "EndDate" date NOT NULL,
        "Status" character varying(25) NOT NULL,
        "AdaptationLevel" character varying(20) NOT NULL,
        "EstimatedCost" numeric(10,2),
        CONSTRAINT "PK_MealPlans" PRIMARY KEY ("PlanID"),
        CONSTRAINT "CK_MealPlans_Adaptation" CHECK ("AdaptationLevel" IN ('Basic', 'Advanced')),
        CONSTRAINT "CK_MealPlans_Cost" CHECK ("EstimatedCost" IS NULL OR "EstimatedCost" >= 0),
        CONSTRAINT "CK_MealPlans_Dates" CHECK ("StartDate" <= "EndDate"),
        CONSTRAINT "CK_MealPlans_Status" CHECK ("Status" IN ('Draft', 'Active', 'Completed')),
        CONSTRAINT "FK_MealPlans_NutritionAssessments_AssessmentID" FOREIGN KEY ("AssessmentID") REFERENCES public."NutritionAssessments" ("AssessmentID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealPlans_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."MediaFiles" (
        "MediaID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "BodyAssessmentID" uuid,
        "ProgressRecordID" uuid,
        "StoragePath" text NOT NULL,
        "MediaType" character varying(30) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_MediaFiles" PRIMARY KEY ("MediaID"),
        CONSTRAINT "CK_MediaFiles_MediaType" CHECK ("MediaType" IN ('BodyPhoto', 'FoodPhoto', 'ProgressPhoto')),
        CONSTRAINT "FK_MediaFiles_BodyAssessments_BodyAssessmentID" FOREIGN KEY ("BodyAssessmentID") REFERENCES public."BodyAssessments" ("BodyAssessmentID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MediaFiles_ProgressRecords_ProgressRecordID" FOREIGN KEY ("ProgressRecordID") REFERENCES public."ProgressRecords" ("ProgressID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MediaFiles_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."ProgressMeasurements" (
        "MeasurementID" uuid NOT NULL,
        "ProgressID" uuid NOT NULL,
        "MeasurementName" character varying(40) NOT NULL,
        "ValueCm" numeric(6,2) NOT NULL,
        CONSTRAINT "PK_ProgressMeasurements" PRIMARY KEY ("MeasurementID"),
        CONSTRAINT "CK_ProgressMeasurements_Value" CHECK ("ValueCm" > 0),
        CONSTRAINT "FK_ProgressMeasurements_ProgressRecords_ProgressID" FOREIGN KEY ("ProgressID") REFERENCES public."ProgressRecords" ("ProgressID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."RestaurantDishes" (
        "DishID" uuid NOT NULL,
        "RestaurantID" uuid NOT NULL,
        "Name" character varying(160) NOT NULL,
        "EstimatedCalories" numeric(8,2),
        "Price" numeric(10,2),
        "LastUpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_RestaurantDishes" PRIMARY KEY ("DishID"),
        CONSTRAINT "CK_RestaurantDishes_Calories" CHECK ("EstimatedCalories" IS NULL OR "EstimatedCalories" >= 0),
        CONSTRAINT "CK_RestaurantDishes_Price" CHECK ("Price" IS NULL OR "Price" >= 0),
        CONSTRAINT "FK_RestaurantDishes_Restaurants_RestaurantID" FOREIGN KEY ("RestaurantID") REFERENCES public."Restaurants" ("RestaurantID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."PlanEntitlements" (
        "EntitlementID" uuid NOT NULL,
        "SubscriptionPlanID" uuid NOT NULL,
        "FeatureCode" character varying(60) NOT NULL,
        "AccessMode" character varying(20) NOT NULL,
        "UsageLimit" integer,
        CONSTRAINT "PK_PlanEntitlements" PRIMARY KEY ("EntitlementID"),
        CONSTRAINT "CK_PlanEntitlements_Access" CHECK ("AccessMode" IN ('Included', 'Limited', 'Unavailable', 'Basic', 'Advanced', 'Optimized', 'Detailed')),
        CONSTRAINT "CK_PlanEntitlements_Feature" CHECK ("FeatureCode" IN ('NutritionAssessment', 'BasicMealPlan', 'DailyMealSwap', 'MultipleMealSwaps', 'MultiDayPlanEditing', 'AiAssistant', 'FoodPhotoAnalysis', 'AdaptiveMealPlan', 'GroceryList', 'RestaurantRecommendations', 'BudgetOptimization', 'ProgressAnalytics', 'WeeklyNutritionReport')),
        CONSTRAINT "CK_PlanEntitlements_Limit" CHECK ("UsageLimit" IS NULL OR "UsageLimit" >= 0),
        CONSTRAINT "FK_PlanEntitlements_SubscriptionPlans_SubscriptionPlanID" FOREIGN KEY ("SubscriptionPlanID") REFERENCES public."SubscriptionPlans" ("SubscriptionPlanID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Subscriptions" (
        "SubscriptionID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "SubscriptionPlanID" uuid NOT NULL,
        "StartDate" date NOT NULL,
        "EndDate" date NOT NULL,
        "Status" character varying(25) NOT NULL,
        CONSTRAINT "PK_Subscriptions" PRIMARY KEY ("SubscriptionID"),
        CONSTRAINT "CK_Subscriptions_Dates" CHECK ("StartDate" <= "EndDate"),
        CONSTRAINT "CK_Subscriptions_Status" CHECK ("Status" IN ('Active', 'Expired', 'Cancelled')),
        CONSTRAINT "FK_Subscriptions_SubscriptionPlans_SubscriptionPlanID" FOREIGN KEY ("SubscriptionPlanID") REFERENCES public."SubscriptionPlans" ("SubscriptionPlanID") ON DELETE RESTRICT,
        CONSTRAINT "FK_Subscriptions_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Appointments" (
        "AppointmentID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "DietitianID" uuid NOT NULL,
        "StartsAt" timestamp with time zone NOT NULL,
        "EndsAt" timestamp with time zone NOT NULL,
        "Mode" character varying(20) NOT NULL,
        "Status" character varying(25) NOT NULL,
        "ConsultationPriceSnapshot" numeric(10,2) NOT NULL,
        "RequiredDepositAmount" numeric(10,2) GENERATED ALWAYS AS (ROUND("ConsultationPriceSnapshot" * 0.5, 2)) STORED NOT NULL,
        "RescheduledFromAppointmentID" uuid,
        CONSTRAINT "PK_Appointments" PRIMARY KEY ("AppointmentID"),
        CONSTRAINT "CK_Appointments_Mode" CHECK ("Mode" IN ('Online', 'InPerson')),
        CONSTRAINT "CK_Appointments_Price" CHECK ("ConsultationPriceSnapshot" >= 0),
        CONSTRAINT "CK_Appointments_Status" CHECK ("Status" IN ('PendingDeposit', 'Booked', 'Cancelled', 'Completed', 'Rescheduled')),
        CONSTRAINT "CK_Appointments_Time" CHECK ("StartsAt" < "EndsAt"),
        CONSTRAINT "FK_Appointments_Appointments_RescheduledFromAppointmentID" FOREIGN KEY ("RescheduledFromAppointmentID") REFERENCES public."Appointments" ("AppointmentID") ON DELETE RESTRICT,
        CONSTRAINT "FK_Appointments_Dietitians_DietitianID" FOREIGN KEY ("DietitianID") REFERENCES public."Dietitians" ("DietitianID") ON DELETE RESTRICT,
        CONSTRAINT "FK_Appointments_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."ClientAssignments" (
        "DietitianID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "AssignedAt" timestamp with time zone NOT NULL,
        "Status" character varying(25) NOT NULL,
        CONSTRAINT "PK_ClientAssignments" PRIMARY KEY ("DietitianID", "UserID"),
        CONSTRAINT "CK_ClientAssignments_Status" CHECK ("Status" IN ('Active', 'Ended')),
        CONSTRAINT "FK_ClientAssignments_Dietitians_DietitianID" FOREIGN KEY ("DietitianID") REFERENCES public."Dietitians" ("DietitianID") ON DELETE RESTRICT,
        CONSTRAINT "FK_ClientAssignments_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."DietitianAvailability" (
        "AvailabilityID" uuid NOT NULL,
        "DietitianID" uuid NOT NULL,
        "StartsAt" timestamp with time zone NOT NULL,
        "EndsAt" timestamp with time zone NOT NULL,
        "Mode" character varying(20) NOT NULL,
        "Status" character varying(25) NOT NULL,
        CONSTRAINT "PK_DietitianAvailability" PRIMARY KEY ("AvailabilityID"),
        CONSTRAINT "CK_DietitianAvailability_Mode" CHECK ("Mode" IN ('Online', 'InPerson', 'Either')),
        CONSTRAINT "CK_DietitianAvailability_Status" CHECK ("Status" IN ('Open', 'Removed')),
        CONSTRAINT "CK_DietitianAvailability_Time" CHECK ("StartsAt" < "EndsAt"),
        CONSTRAINT "FK_DietitianAvailability_Dietitians_DietitianID" FOREIGN KEY ("DietitianID") REFERENCES public."Dietitians" ("DietitianID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."DietitianLanguages" (
        "DietitianID" uuid NOT NULL,
        "LanguageName" character varying(40) NOT NULL,
        CONSTRAINT "PK_DietitianLanguages" PRIMARY KEY ("DietitianID", "LanguageName"),
        CONSTRAINT "FK_DietitianLanguages_Dietitians_DietitianID" FOREIGN KEY ("DietitianID") REFERENCES public."Dietitians" ("DietitianID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."GroceryLists" (
        "GroceryListID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "PlanID" uuid NOT NULL,
        "ListType" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_GroceryLists" PRIMARY KEY ("GroceryListID"),
        CONSTRAINT "CK_GroceryLists_Type" CHECK ("ListType" IN ('Basic', 'Optimized')),
        CONSTRAINT "FK_GroceryLists_MealPlans_PlanID" FOREIGN KEY ("PlanID") REFERENCES public."MealPlans" ("PlanID") ON DELETE RESTRICT,
        CONSTRAINT "FK_GroceryLists_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."PlanDays" (
        "PlanDayID" uuid NOT NULL,
        "PlanID" uuid NOT NULL,
        "PlanDate" date NOT NULL,
        "IsFlexibleDay" boolean NOT NULL,
        CONSTRAINT "PK_PlanDays" PRIMARY KEY ("PlanDayID"),
        CONSTRAINT "FK_PlanDays_MealPlans_PlanID" FOREIGN KEY ("PlanID") REFERENCES public."MealPlans" ("PlanID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."PlanQuestionnaires" (
        "QuestionnaireID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "PreviousPlanID" uuid,
        "ResultingPlanID" uuid,
        "Status" character varying(25) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "CompletedAt" timestamp with time zone,
        CONSTRAINT "PK_PlanQuestionnaires" PRIMARY KEY ("QuestionnaireID"),
        CONSTRAINT "CK_PlanQuestionnaires_Completed" CHECK ("Status" <> 'Completed' OR "CompletedAt" IS NOT NULL),
        CONSTRAINT "CK_PlanQuestionnaires_Status" CHECK ("Status" IN ('Pending', 'Completed')),
        CONSTRAINT "FK_PlanQuestionnaires_MealPlans_PreviousPlanID" FOREIGN KEY ("PreviousPlanID") REFERENCES public."MealPlans" ("PlanID") ON DELETE RESTRICT,
        CONSTRAINT "FK_PlanQuestionnaires_MealPlans_ResultingPlanID" FOREIGN KEY ("ResultingPlanID") REFERENCES public."MealPlans" ("PlanID") ON DELETE RESTRICT,
        CONSTRAINT "FK_PlanQuestionnaires_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."FoodPhotoAnalyses" (
        "AnalysisID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "MediaID" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "Status" character varying(25) NOT NULL,
        "ConfirmedAt" timestamp with time zone,
        "FoodLogID" uuid,
        CONSTRAINT "PK_FoodPhotoAnalyses" PRIMARY KEY ("AnalysisID"),
        CONSTRAINT "CK_FoodPhotoAnalyses_Confirmed" CHECK ("Status" <> 'Confirmed' OR "FoodLogID" IS NOT NULL),
        CONSTRAINT "CK_FoodPhotoAnalyses_Status" CHECK ("Status" IN ('PendingConfirmation', 'Confirmed', 'Discarded')),
        CONSTRAINT "FK_FoodPhotoAnalyses_FoodLogs_FoodLogID" FOREIGN KEY ("FoodLogID") REFERENCES public."FoodLogs" ("FoodLogID") ON DELETE RESTRICT,
        CONSTRAINT "FK_FoodPhotoAnalyses_MediaFiles_MediaID" FOREIGN KEY ("MediaID") REFERENCES public."MediaFiles" ("MediaID") ON DELETE RESTRICT,
        CONSTRAINT "FK_FoodPhotoAnalyses_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."DishAllergens" (
        "DishID" uuid NOT NULL,
        "AllergenID" uuid NOT NULL,
        CONSTRAINT "PK_DishAllergens" PRIMARY KEY ("DishID", "AllergenID"),
        CONSTRAINT "FK_DishAllergens_Allergens_AllergenID" FOREIGN KEY ("AllergenID") REFERENCES public."Allergens" ("AllergenID") ON DELETE RESTRICT,
        CONSTRAINT "FK_DishAllergens_RestaurantDishes_DishID" FOREIGN KEY ("DishID") REFERENCES public."RestaurantDishes" ("DishID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."Payments" (
        "PaymentID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "AppointmentID" uuid,
        "SubscriptionID" uuid,
        "ClinicID" uuid,
        "Amount" numeric(10,2) NOT NULL,
        "Currency" character(3) NOT NULL,
        "Method" character varying(20) NOT NULL,
        "Purpose" character varying(40) NOT NULL,
        "Provider" character varying(30),
        "ProviderReference" character varying(160),
        "Status" character varying(25) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Payments" PRIMARY KEY ("PaymentID"),
        CONSTRAINT "CK_Payments_Amount" CHECK ("Amount" > 0),
        CONSTRAINT "CK_Payments_Method" CHECK ("Method" IN ('Card', 'Whish', 'OMT')),
        CONSTRAINT "CK_Payments_Purpose" CHECK ("Purpose" IN ('AppointmentDeposit', 'Subscription', 'ClinicPlatformFee')),
        CONSTRAINT "CK_Payments_PurposeTarget" CHECK (("Purpose" = 'AppointmentDeposit' AND "AppointmentID" IS NOT NULL AND "SubscriptionID" IS NULL AND "ClinicID" IS NULL)
    OR ("Purpose" = 'Subscription' AND "SubscriptionID" IS NOT NULL AND "AppointmentID" IS NULL AND "ClinicID" IS NULL)
    OR ("Purpose" = 'ClinicPlatformFee' AND "ClinicID" IS NOT NULL AND "AppointmentID" IS NULL AND "SubscriptionID" IS NULL)),
        CONSTRAINT "CK_Payments_Status" CHECK ("Status" IN ('Pending', 'Succeeded', 'Failed', 'Refunded')),
        CONSTRAINT "FK_Payments_Appointments_AppointmentID" FOREIGN KEY ("AppointmentID") REFERENCES public."Appointments" ("AppointmentID") ON DELETE RESTRICT,
        CONSTRAINT "FK_Payments_Clinics_ClinicID" FOREIGN KEY ("ClinicID") REFERENCES public."Clinics" ("ClinicID") ON DELETE RESTRICT,
        CONSTRAINT "FK_Payments_Subscriptions_SubscriptionID" FOREIGN KEY ("SubscriptionID") REFERENCES public."Subscriptions" ("SubscriptionID") ON DELETE RESTRICT,
        CONSTRAINT "FK_Payments_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."GroceryListItems" (
        "ItemID" uuid NOT NULL,
        "GroceryListID" uuid NOT NULL,
        "FoodID" uuid,
        "Name" character varying(160) NOT NULL,
        "QuantityGrams" numeric(9,2) NOT NULL,
        "IsChecked" boolean NOT NULL,
        CONSTRAINT "PK_GroceryListItems" PRIMARY KEY ("ItemID"),
        CONSTRAINT "CK_GroceryListItems_Quantity" CHECK ("QuantityGrams" > 0),
        CONSTRAINT "FK_GroceryListItems_Foods_FoodID" FOREIGN KEY ("FoodID") REFERENCES public."Foods" ("FoodID") ON DELETE RESTRICT,
        CONSTRAINT "FK_GroceryListItems_GroceryLists_GroceryListID" FOREIGN KEY ("GroceryListID") REFERENCES public."GroceryLists" ("GroceryListID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."MealSlots" (
        "SlotID" uuid NOT NULL,
        "PlanDayID" uuid NOT NULL,
        "SlotType" character varying(25) NOT NULL,
        "PreparationMode" character varying(20) NOT NULL,
        "SelectedMealID" uuid,
        "SelectedDishID" uuid,
        "Status" character varying(25) NOT NULL,
        CONSTRAINT "PK_MealSlots" PRIMARY KEY ("SlotID"),
        CONSTRAINT "CK_MealSlots_PreparationMode" CHECK ("PreparationMode" IN ('Home', 'Restaurant')),
        CONSTRAINT "CK_MealSlots_SlotType" CHECK ("SlotType" IN ('Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink')),
        CONSTRAINT "CK_MealSlots_Status" CHECK ("Status" IN ('Planned', 'Completed', 'Skipped')),
        CONSTRAINT "FK_MealSlots_Meals_SelectedMealID" FOREIGN KEY ("SelectedMealID") REFERENCES public."Meals" ("MealID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealSlots_PlanDays_PlanDayID" FOREIGN KEY ("PlanDayID") REFERENCES public."PlanDays" ("PlanDayID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealSlots_RestaurantDishes_SelectedDishID" FOREIGN KEY ("SelectedDishID") REFERENCES public."RestaurantDishes" ("DishID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."PlanQuestionnaireAnswers" (
        "AnswerID" uuid NOT NULL,
        "QuestionnaireID" uuid NOT NULL,
        "QuestionCode" character varying(80) NOT NULL,
        "AnswerText" text NOT NULL,
        CONSTRAINT "PK_PlanQuestionnaireAnswers" PRIMARY KEY ("AnswerID"),
        CONSTRAINT "FK_PlanQuestionnaireAnswers_PlanQuestionnaires_QuestionnaireID" FOREIGN KEY ("QuestionnaireID") REFERENCES public."PlanQuestionnaires" ("QuestionnaireID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."FoodPhotoAnalysisItems" (
        "ItemID" uuid NOT NULL,
        "AnalysisID" uuid NOT NULL,
        "FoodID" uuid,
        "Description" character varying(160) NOT NULL,
        "QuantityGrams" numeric(9,2),
        "EstimatedCalories" numeric(8,2),
        "IsUserCorrected" boolean NOT NULL,
        "SortOrder" integer NOT NULL,
        CONSTRAINT "PK_FoodPhotoAnalysisItems" PRIMARY KEY ("ItemID"),
        CONSTRAINT "CK_FoodPhotoAnalysisItems_Calories" CHECK ("EstimatedCalories" IS NULL OR "EstimatedCalories" >= 0),
        CONSTRAINT "CK_FoodPhotoAnalysisItems_Quantity" CHECK ("QuantityGrams" IS NULL OR "QuantityGrams" > 0),
        CONSTRAINT "FK_FoodPhotoAnalysisItems_FoodPhotoAnalyses_AnalysisID" FOREIGN KEY ("AnalysisID") REFERENCES public."FoodPhotoAnalyses" ("AnalysisID") ON DELETE RESTRICT,
        CONSTRAINT "FK_FoodPhotoAnalysisItems_Foods_FoodID" FOREIGN KEY ("FoodID") REFERENCES public."Foods" ("FoodID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."ClinicPlatformFees" (
        "FeeID" uuid NOT NULL,
        "ClinicID" uuid NOT NULL,
        "PeriodStart" date NOT NULL,
        "PeriodEnd" date NOT NULL,
        "Amount" numeric(10,2) NOT NULL,
        "Currency" character(3) NOT NULL,
        "Status" character varying(25) NOT NULL,
        "PaymentID" uuid,
        CONSTRAINT "PK_ClinicPlatformFees" PRIMARY KEY ("FeeID"),
        CONSTRAINT "CK_ClinicPlatformFees_Amount" CHECK ("Amount" > 0),
        CONSTRAINT "CK_ClinicPlatformFees_Dates" CHECK ("PeriodStart" <= "PeriodEnd"),
        CONSTRAINT "CK_ClinicPlatformFees_Status" CHECK ("Status" IN ('Due', 'Paid', 'Waived')),
        CONSTRAINT "FK_ClinicPlatformFees_Clinics_ClinicID" FOREIGN KEY ("ClinicID") REFERENCES public."Clinics" ("ClinicID") ON DELETE RESTRICT,
        CONSTRAINT "FK_ClinicPlatformFees_Payments_PaymentID" FOREIGN KEY ("PaymentID") REFERENCES public."Payments" ("PaymentID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."MealChanges" (
        "ChangeID" uuid NOT NULL,
        "SlotID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "ChangedAt" timestamp with time zone NOT NULL,
        "PreviousMealID" uuid NOT NULL,
        "NewMealID" uuid NOT NULL,
        CONSTRAINT "PK_MealChanges" PRIMARY KEY ("ChangeID"),
        CONSTRAINT "FK_MealChanges_MealSlots_SlotID" FOREIGN KEY ("SlotID") REFERENCES public."MealSlots" ("SlotID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealChanges_Meals_NewMealID" FOREIGN KEY ("NewMealID") REFERENCES public."Meals" ("MealID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealChanges_Meals_PreviousMealID" FOREIGN KEY ("PreviousMealID") REFERENCES public."Meals" ("MealID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealChanges_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."MealOptions" (
        "SlotID" uuid NOT NULL,
        "MealID" uuid NOT NULL,
        "OptionRank" smallint NOT NULL,
        CONSTRAINT "PK_MealOptions" PRIMARY KEY ("SlotID", "MealID"),
        CONSTRAINT "CK_MealOptions_Rank" CHECK ("OptionRank" BETWEEN 1 AND 3),
        CONSTRAINT "FK_MealOptions_MealSlots_SlotID" FOREIGN KEY ("SlotID") REFERENCES public."MealSlots" ("SlotID") ON DELETE RESTRICT,
        CONSTRAINT "FK_MealOptions_Meals_MealID" FOREIGN KEY ("MealID") REFERENCES public."Meals" ("MealID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE TABLE public."RestaurantSlotOptions" (
        "SlotID" uuid NOT NULL,
        "DishID" uuid NOT NULL,
        "OptionRank" smallint NOT NULL,
        CONSTRAINT "PK_RestaurantSlotOptions" PRIMARY KEY ("SlotID", "DishID"),
        CONSTRAINT "CK_RestaurantSlotOptions_Rank" CHECK ("OptionRank" BETWEEN 1 AND 3),
        CONSTRAINT "FK_RestaurantSlotOptions_MealSlots_SlotID" FOREIGN KEY ("SlotID") REFERENCES public."MealSlots" ("SlotID") ON DELETE RESTRICT,
        CONSTRAINT "FK_RestaurantSlotOptions_RestaurantDishes_DishID" FOREIGN KEY ("DishID") REFERENCES public."RestaurantDishes" ("DishID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    INSERT INTO public."SubscriptionPlans" ("SubscriptionPlanID", "Code", "Name")
    VALUES ('f0000001-0000-4000-8000-000000000000', 'Free', 'Free');
    INSERT INTO public."SubscriptionPlans" ("SubscriptionPlanID", "Code", "Name")
    VALUES ('f0000002-0000-4000-8000-000000000000', 'Premium', 'Premium');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000001', 'Included', 'NutritionAssessment', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000002', 'Included', 'BasicMealPlan', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000003', 'Limited', 'DailyMealSwap', 'f0000001-0000-4000-8000-000000000000', 1);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000004', 'Unavailable', 'MultipleMealSwaps', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000005', 'Unavailable', 'MultiDayPlanEditing', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000006', 'Limited', 'AiAssistant', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000007', 'Limited', 'FoodPhotoAnalysis', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000008', 'Basic', 'AdaptiveMealPlan', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000009', 'Basic', 'GroceryList', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000010', 'Limited', 'RestaurantRecommendations', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000011', 'Basic', 'BudgetOptimization', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000012', 'Basic', 'ProgressAnalytics', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000001-0000-4000-8000-000000000013', 'Unavailable', 'WeeklyNutritionReport', 'f0000001-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000001', 'Included', 'NutritionAssessment', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000002', 'Included', 'BasicMealPlan', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000003', 'Included', 'DailyMealSwap', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000004', 'Included', 'MultipleMealSwaps', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000005', 'Included', 'MultiDayPlanEditing', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000006', 'Included', 'AiAssistant', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000007', 'Included', 'FoodPhotoAnalysis', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000008', 'Advanced', 'AdaptiveMealPlan', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000009', 'Optimized', 'GroceryList', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000010', 'Advanced', 'RestaurantRecommendations', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000011', 'Advanced', 'BudgetOptimization', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000012', 'Detailed', 'ProgressAnalytics', 'f0000002-0000-4000-8000-000000000000', NULL);
    INSERT INTO public."PlanEntitlements" ("EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit")
    VALUES ('f0000002-0000-4000-8000-000000000013', 'Included', 'WeeklyNutritionReport', 'f0000002-0000-4000-8000-000000000000', NULL);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    ALTER TABLE public."Users" ADD CONSTRAINT "CK_Users_Role" CHECK ("Role" IN ('User', 'Dietitian', 'ClinicAdmin', 'Admin'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_ActivityLogs_UserID_ActivityDate" ON public."ActivityLogs" ("UserID", "ActivityDate");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_AiConversations_UserID_CreatedAt" ON public."AiConversations" ("UserID", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_AiMessages_ConversationID_CreatedAt" ON public."AiMessages" ("ConversationID", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_Allergens_Name" ON public."Allergens" ("Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Appointments_DietitianID_StartsAt" ON public."Appointments" ("DietitianID", "StartsAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Appointments_RescheduledFromAppointmentID" ON public."Appointments" ("RescheduledFromAppointmentID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Appointments_UserID_StartsAt" ON public."Appointments" ("UserID", "StartsAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_BodyAssessments_UserID_CreatedAt" ON public."BodyAssessments" ("UserID", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_ClientAssignments_UserID" ON public."ClientAssignments" ("UserID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_ClinicPlatformFees_ClinicID_PeriodStart" ON public."ClinicPlatformFees" ("ClinicID", "PeriodStart");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_ClinicPlatformFees_PaymentID" ON public."ClinicPlatformFees" ("PaymentID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Clinics_ManagerUserID" ON public."Clinics" ("ManagerUserID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_Cuisines_Name" ON public."Cuisines" ("Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_DietaryPreferences_Name" ON public."DietaryPreferences" ("Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_DietitianAvailability_DietitianID_StartsAt" ON public."DietitianAvailability" ("DietitianID", "StartsAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Dietitians_ClinicID" ON public."Dietitians" ("ClinicID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Dietitians_VerificationStatus" ON public."Dietitians" ("VerificationStatus");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_DishAllergens_AllergenID" ON public."DishAllergens" ("AllergenID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodAllergens_AllergenID" ON public."FoodAllergens" ("AllergenID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodLogs_MealID" ON public."FoodLogs" ("MealID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodLogs_UserID_ConsumedAt" ON public."FoodLogs" ("UserID", "ConsumedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodPhotoAnalyses_FoodLogID" ON public."FoodPhotoAnalyses" ("FoodLogID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodPhotoAnalyses_MediaID" ON public."FoodPhotoAnalyses" ("MediaID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodPhotoAnalyses_UserID_CreatedAt" ON public."FoodPhotoAnalyses" ("UserID", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodPhotoAnalysisItems_AnalysisID" ON public."FoodPhotoAnalysisItems" ("AnalysisID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_FoodPhotoAnalysisItems_FoodID" ON public."FoodPhotoAnalysisItems" ("FoodID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Foods_Name" ON public."Foods" ("Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_GoalChanges_UserID" ON public."GoalChanges" ("UserID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_GroceryListItems_FoodID" ON public."GroceryListItems" ("FoodID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_GroceryListItems_GroceryListID" ON public."GroceryListItems" ("GroceryListID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_GroceryLists_PlanID" ON public."GroceryLists" ("PlanID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_GroceryLists_UserID" ON public."GroceryLists" ("UserID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealChanges_NewMealID" ON public."MealChanges" ("NewMealID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealChanges_PreviousMealID" ON public."MealChanges" ("PreviousMealID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealChanges_SlotID" ON public."MealChanges" ("SlotID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealChanges_UserID_ChangedAt" ON public."MealChanges" ("UserID", "ChangedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealIngredients_FoodID" ON public."MealIngredients" ("FoodID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealOptions_MealID" ON public."MealOptions" ("MealID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealPlans_AssessmentID" ON public."MealPlans" ("AssessmentID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealPlans_UserID_StartDate" ON public."MealPlans" ("UserID", "StartDate");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Meals_Name" ON public."Meals" ("Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealSlots_PlanDayID" ON public."MealSlots" ("PlanDayID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealSlots_SelectedDishID" ON public."MealSlots" ("SelectedDishID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MealSlots_SelectedMealID" ON public."MealSlots" ("SelectedMealID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MediaFiles_BodyAssessmentID" ON public."MediaFiles" ("BodyAssessmentID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MediaFiles_ProgressRecordID" ON public."MediaFiles" ("ProgressRecordID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MediaFiles_UserID" ON public."MediaFiles" ("UserID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_MedicalConditions_UserID" ON public."MedicalConditions" ("UserID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Notifications_UserID_ScheduledAt" ON public."Notifications" ("UserID", "ScheduledAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_NutritionAssessments_UserID_AssessedAt" ON public."NutritionAssessments" ("UserID", "AssessedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Payments_AppointmentID" ON public."Payments" ("AppointmentID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Payments_ClinicID" ON public."Payments" ("ClinicID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Payments_SubscriptionID" ON public."Payments" ("SubscriptionID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Payments_UserID_CreatedAt" ON public."Payments" ("UserID", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_PlanDays_PlanID_PlanDate" ON public."PlanDays" ("PlanID", "PlanDate");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_PlanEntitlements_SubscriptionPlanID_FeatureCode" ON public."PlanEntitlements" ("SubscriptionPlanID", "FeatureCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_PlanQuestionnaireAnswers_QuestionnaireID_QuestionCode" ON public."PlanQuestionnaireAnswers" ("QuestionnaireID", "QuestionCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_PlanQuestionnaires_PreviousPlanID" ON public."PlanQuestionnaires" ("PreviousPlanID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_PlanQuestionnaires_ResultingPlanID" ON public."PlanQuestionnaires" ("ResultingPlanID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_PlanQuestionnaires_UserID" ON public."PlanQuestionnaires" ("UserID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_ProgressMeasurements_ProgressID_MeasurementName" ON public."ProgressMeasurements" ("ProgressID", "MeasurementName");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_ProgressRecords_UserID_RecordedOn" ON public."ProgressRecords" ("UserID", "RecordedOn");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_RestaurantDishes_RestaurantID" ON public."RestaurantDishes" ("RestaurantID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Restaurants_Name" ON public."Restaurants" ("Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_RestaurantSlotOptions_DishID" ON public."RestaurantSlotOptions" ("DishID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_SubscriptionPlans_Code" ON public."SubscriptionPlans" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_Subscriptions_OneActive" ON public."Subscriptions" ("UserID") WHERE "Status" = 'Active';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_Subscriptions_SubscriptionPlanID" ON public."Subscriptions" ("SubscriptionPlanID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_UserAllergies_AllergenID" ON public."UserAllergies" ("AllergenID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_UserCuisines_CuisineID" ON public."UserCuisines" ("CuisineID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_UserDietaryPreferences_DietaryPreferenceID" ON public."UserDietaryPreferences" ("DietaryPreferenceID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_UserFavoriteMeals_MealID" ON public."UserFavoriteMeals" ("MealID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_UserFoodDislikes_FoodID" ON public."UserFoodDislikes" ("FoodID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_UserFoodDislikes_User_CustomName" ON public."UserFoodDislikes" ("UserID", "CustomName") WHERE "CustomName" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_UserFoodDislikes_User_Food" ON public."UserFoodDislikes" ("UserID", "FoodID") WHERE "FoodID" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE INDEX "IX_WaterLogs_UserID_ConsumedAt" ON public."WaterLogs" ("UserID", "ConsumedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    CREATE UNIQUE INDEX "IX_WeeklyNutritionReports_UserID_WeekStartDate" ON public."WeeklyNutritionReports" ("UserID", "WeekStartDate");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016123442_AddSmartNutritionSchema') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261016123442_AddSmartNutritionSchema', '9.0.0');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016132306_AddQuotaTimezoneAndPaymentGuards') THEN
    ALTER TABLE public."UserProfiles" ADD "TimeZone" character varying(64) NOT NULL DEFAULT 'Asia/Beirut';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016132306_AddQuotaTimezoneAndPaymentGuards') THEN
    CREATE TABLE public."DailyMealSwapQuotas" (
        "UserID" uuid NOT NULL,
        "SwapDate" date NOT NULL,
        "FreeSwapsUsed" integer NOT NULL,
        "ExtraSwapsUsed" integer NOT NULL,
        "TimeZone" character varying(64) NOT NULL,
        CONSTRAINT "PK_DailyMealSwapQuotas" PRIMARY KEY ("UserID", "SwapDate"),
        CONSTRAINT "CK_DailyMealSwapQuotas_Extra" CHECK ("ExtraSwapsUsed" >= 0),
        CONSTRAINT "CK_DailyMealSwapQuotas_Free" CHECK ("FreeSwapsUsed" IN (0, 1)),
        CONSTRAINT "FK_DailyMealSwapQuotas_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016132306_AddQuotaTimezoneAndPaymentGuards') THEN
    CREATE UNIQUE INDEX "UX_Payments_OneSucceededDeposit" ON public."Payments" ("AppointmentID") WHERE "Purpose" = 'AppointmentDeposit' AND "Status" = 'Succeeded';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016132306_AddQuotaTimezoneAndPaymentGuards') THEN
    ALTER TABLE public."MediaFiles" ADD CONSTRAINT "CK_MediaFiles_OwnedPath" CHECK ("StoragePath" ~ ('^' || "UserID"::text || '/[A-Za-z0-9._-]{1,200}$'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016132306_AddQuotaTimezoneAndPaymentGuards') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261016132306_AddQuotaTimezoneAndPaymentGuards', '9.0.0');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."RestaurantSlotOptions" DROP CONSTRAINT "CK_RestaurantSlotOptions_Rank";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    DROP INDEX public."IX_PlanQuestionnaires_PreviousPlanID";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    DROP INDEX public."IX_PlanQuestionnaires_ResultingPlanID";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."MealOptions" DROP CONSTRAINT "CK_MealOptions_Rank";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."PlanDays" ADD "WaterTargetMl" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."NutritionAssessments" ADD "EstimatedBMR" numeric(8,2) NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD "FoodLogItemID" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE TABLE public."FeatureUsageEvents" (
        "UsageEventID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "FeatureCode" character varying(60) NOT NULL,
        "UsedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_FeatureUsageEvents" PRIMARY KEY ("UsageEventID"),
        CONSTRAINT "CK_FeatureUsageEvents_Feature" CHECK ("FeatureCode" IN ('AiAssistant', 'FoodPhotoAnalysis', 'RestaurantRecommendations')),
        CONSTRAINT "FK_FeatureUsageEvents_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE TABLE public."FoodLogItems" (
        "FoodLogItemID" uuid NOT NULL,
        "FoodLogID" uuid NOT NULL,
        "FoodID" uuid,
        "Description" character varying(160) NOT NULL,
        "QuantityGrams" numeric(9,2) NOT NULL,
        "EstimatedCalories" numeric(8,2),
        "SortOrder" integer NOT NULL,
        CONSTRAINT "PK_FoodLogItems" PRIMARY KEY ("FoodLogItemID"),
        CONSTRAINT "CK_FoodLogItems_Calories" CHECK ("EstimatedCalories" IS NULL OR "EstimatedCalories" >= 0),
        CONSTRAINT "CK_FoodLogItems_Quantity" CHECK ("QuantityGrams" > 0),
        CONSTRAINT "CK_FoodLogItems_Sort" CHECK ("SortOrder" >= 0),
        CONSTRAINT "FK_FoodLogItems_FoodLogs_FoodLogID" FOREIGN KEY ("FoodLogID") REFERENCES public."FoodLogs" ("FoodLogID") ON DELETE RESTRICT,
        CONSTRAINT "FK_FoodLogItems_Foods_FoodID" FOREIGN KEY ("FoodID") REFERENCES public."Foods" ("FoodID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE TABLE public."FoodPrices" (
        "FoodPriceID" uuid NOT NULL,
        "FoodID" uuid NOT NULL,
        "PricePer100g" numeric(10,2) NOT NULL,
        "Currency" character(3) NOT NULL,
        "Source" character varying(20) NOT NULL,
        "EffectiveOn" date NOT NULL,
        CONSTRAINT "PK_FoodPrices" PRIMARY KEY ("FoodPriceID"),
        CONSTRAINT "CK_FoodPrices_Amount" CHECK ("PricePer100g" > 0),
        CONSTRAINT "CK_FoodPrices_Source" CHECK ("Source" IN ('Recorded', 'Estimate')),
        CONSTRAINT "FK_FoodPrices_Foods_FoodID" FOREIGN KEY ("FoodID") REFERENCES public."Foods" ("FoodID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE TABLE public."ScheduledWaterIntakes" (
        "ScheduledWaterID" uuid NOT NULL,
        "PlanDayID" uuid NOT NULL,
        "SortOrder" smallint NOT NULL,
        "Status" character varying(25) NOT NULL,
        "CompletedAt" timestamp with time zone,
        CONSTRAINT "PK_ScheduledWaterIntakes" PRIMARY KEY ("ScheduledWaterID"),
        CONSTRAINT "CK_ScheduledWaterIntakes_Completion" CHECK (("Status" = 'Planned' AND "CompletedAt" IS NULL)
    OR ("Status" = 'Completed' AND "CompletedAt" IS NOT NULL)),
        CONSTRAINT "CK_ScheduledWaterIntakes_Sort" CHECK ("SortOrder" > 0),
        CONSTRAINT "CK_ScheduledWaterIntakes_Status" CHECK ("Status" IN ('Planned', 'Completed')),
        CONSTRAINT "FK_ScheduledWaterIntakes_PlanDays_PlanDayID" FOREIGN KEY ("PlanDayID") REFERENCES public."PlanDays" ("PlanDayID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."RestaurantSlotOptions" ADD CONSTRAINT "CK_RestaurantSlotOptions_Rank" CHECK ("OptionRank" >= 1);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE UNIQUE INDEX "UX_PlanQuestionnaires_OnePendingPrevious" ON public."PlanQuestionnaires" ("PreviousPlanID") WHERE "PreviousPlanID" IS NOT NULL AND "Status" = 'Pending';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE UNIQUE INDEX "UX_PlanQuestionnaires_ResultingPlan" ON public."PlanQuestionnaires" ("ResultingPlanID") WHERE "ResultingPlanID" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."PlanQuestionnaires" ADD CONSTRAINT "CK_PlanQuestionnaires_Result" CHECK ("ResultingPlanID" IS NULL OR "Status" = 'Completed');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."PlanDays" ADD CONSTRAINT "CK_PlanDays_WaterTarget" CHECK ("WaterTargetMl" IS NULL OR "WaterTargetMl" > 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."NutritionAssessments" ADD CONSTRAINT "CK_NutritionAssessments_BMR" CHECK ("EstimatedBMR" > 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."MealSlots" ADD CONSTRAINT "CK_MealSlots_Selection" CHECK (("PreparationMode" = 'Home' AND "SelectedDishID" IS NULL)
    OR ("PreparationMode" = 'Restaurant' AND "SelectedMealID" IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."MealOptions" ADD CONSTRAINT "CK_MealOptions_Rank" CHECK ("OptionRank" >= 1);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE UNIQUE INDEX "UX_FoodPhotoAnalysisItems_FoodLogItem" ON public."FoodPhotoAnalysisItems" ("FoodLogItemID") WHERE "FoodLogItemID" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE INDEX "IX_FeatureUsageEvents_UserID_FeatureCode_UsedAt" ON public."FeatureUsageEvents" ("UserID", "FeatureCode", "UsedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE INDEX "IX_FoodLogItems_FoodID" ON public."FoodLogItems" ("FoodID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE UNIQUE INDEX "IX_FoodLogItems_FoodLogID_SortOrder" ON public."FoodLogItems" ("FoodLogID", "SortOrder");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE UNIQUE INDEX "IX_FoodPrices_FoodID_Currency_EffectiveOn" ON public."FoodPrices" ("FoodID", "Currency", "EffectiveOn");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    CREATE UNIQUE INDEX "IX_ScheduledWaterIntakes_PlanDayID_SortOrder" ON public."ScheduledWaterIntakes" ("PlanDayID", "SortOrder");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD CONSTRAINT "FK_FoodPhotoAnalysisItems_FoodLogItems_FoodLogItemID" FOREIGN KEY ("FoodLogItemID") REFERENCES public."FoodLogItems" ("FoodLogItemID") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016145619_AddConfirmedRequirementGaps') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261016145619_AddConfirmedRequirementGaps', '9.0.0');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."FoodPhotoAnalyses" DROP CONSTRAINT "CK_FoodPhotoAnalyses_Confirmed";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."UserProfiles" ADD "BudgetCurrency" character(3);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."ScheduledWaterIntakes" ADD "WaterLogID" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."RestaurantDishes" ADD "Currency" character(3);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealPlans" ADD "CostCurrency" character(3);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealChanges" ALTER COLUMN "PreviousMealID" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealChanges" ALTER COLUMN "NewMealID" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealChanges" ADD "NewDishID" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealChanges" ADD "PreviousDishID" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."UserProfiles" ADD CONSTRAINT "CK_UserProfiles_BudgetCurrency" CHECK (("DailyBudget" IS NULL AND "BudgetCurrency" IS NULL) OR ("DailyBudget" IS NOT NULL AND "BudgetCurrency" IS NOT NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    CREATE UNIQUE INDEX "UX_ScheduledWaterIntakes_WaterLog" ON public."ScheduledWaterIntakes" ("WaterLogID") WHERE "WaterLogID" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."ScheduledWaterIntakes" ADD CONSTRAINT "CK_ScheduledWaterIntakes_Log" CHECK ("WaterLogID" IS NULL OR "Status" = 'Completed');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."RestaurantDishes" ADD CONSTRAINT "CK_RestaurantDishes_PriceCurrency" CHECK (("Price" IS NULL AND "Currency" IS NULL) OR ("Price" IS NOT NULL AND "Currency" IS NOT NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealPlans" ADD CONSTRAINT "CK_MealPlans_CostCurrency" CHECK (("EstimatedCost" IS NULL AND "CostCurrency" IS NULL) OR ("EstimatedCost" IS NOT NULL AND "CostCurrency" IS NOT NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    CREATE INDEX "IX_MealChanges_NewDishID" ON public."MealChanges" ("NewDishID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    CREATE INDEX "IX_MealChanges_PreviousDishID" ON public."MealChanges" ("PreviousDishID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealChanges" ADD CONSTRAINT "CK_MealChanges_Targets" CHECK ((("PreviousMealID" IS NOT NULL AND "PreviousDishID" IS NULL) OR ("PreviousMealID" IS NULL AND "PreviousDishID" IS NOT NULL))
    AND (("NewMealID" IS NOT NULL AND "NewDishID" IS NULL) OR ("NewMealID" IS NULL AND "NewDishID" IS NOT NULL))
    AND ("PreviousMealID" IS DISTINCT FROM "NewMealID" OR "PreviousDishID" IS DISTINCT FROM "NewDishID"));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."FoodPhotoAnalyses" ADD CONSTRAINT "CK_FoodPhotoAnalyses_Confirmed" CHECK (("Status" = 'Confirmed' AND "FoodLogID" IS NOT NULL)
    OR ("Status" <> 'Confirmed' AND "FoodLogID" IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."FoodLogs" ADD CONSTRAINT "CK_FoodLogs_AiConfirmed" CHECK ("Source" <> 'AI' OR "ConfirmedByUser" = TRUE);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealChanges" ADD CONSTRAINT "FK_MealChanges_RestaurantDishes_NewDishID" FOREIGN KEY ("NewDishID") REFERENCES public."RestaurantDishes" ("DishID") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."MealChanges" ADD CONSTRAINT "FK_MealChanges_RestaurantDishes_PreviousDishID" FOREIGN KEY ("PreviousDishID") REFERENCES public."RestaurantDishes" ("DishID") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    ALTER TABLE public."ScheduledWaterIntakes" ADD CONSTRAINT "FK_ScheduledWaterIntakes_WaterLogs_WaterLogID" FOREIGN KEY ("WaterLogID") REFERENCES public."WaterLogs" ("WaterLogID") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016151152_AddCurrencyAndTrackingGuards') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261016151152_AddCurrencyAndTrackingGuards', '9.0.0');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."Dietitians" ADD "ConsultationCurrency" character(3);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."Appointments" ADD "ConsultationCurrency" character(3) NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."UserProfiles" ADD CONSTRAINT "CK_UserProfiles_BudgetCurrencyCode" CHECK ("BudgetCurrency" IS NULL OR "BudgetCurrency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."RestaurantDishes" ADD CONSTRAINT "CK_RestaurantDishes_CurrencyCode" CHECK ("Currency" IS NULL OR "Currency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_CurrencyCode" CHECK ("Currency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."MealPlans" ADD CONSTRAINT "CK_MealPlans_CostCurrencyCode" CHECK ("CostCurrency" IS NULL OR "CostCurrency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."FoodPrices" ADD CONSTRAINT "CK_FoodPrices_CurrencyCode" CHECK ("Currency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."Dietitians" ADD CONSTRAINT "CK_Dietitians_CurrencyCode" CHECK ("ConsultationCurrency" IS NULL OR "ConsultationCurrency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."Dietitians" ADD CONSTRAINT "CK_Dietitians_PriceCurrency" CHECK (("ConsultationPrice" IS NULL AND "ConsultationCurrency" IS NULL) OR ("ConsultationPrice" IS NOT NULL AND "ConsultationCurrency" IS NOT NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."ClinicPlatformFees" ADD CONSTRAINT "CK_ClinicPlatformFees_CurrencyCode" CHECK ("Currency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    ALTER TABLE public."Appointments" ADD CONSTRAINT "CK_Appointments_CurrencyCode" CHECK ("ConsultationCurrency" ~ '^[A-Z]{3}$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016152351_AddConsultationCurrencyCodes') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261016152351_AddConsultationCurrencyCodes', '9.0.0');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."UserProfiles" ADD "PlanningPreferences" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."RestaurantDishes" ADD "CarbsG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."RestaurantDishes" ADD "FatG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."RestaurantDishes" ADD "ProteinG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."PlanQuestionnaireAnswers" ADD "QuestionKind" character varying(20) NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."NutritionAssessments" ADD "NutritionalDirection" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."MediaFiles" ADD "BodyView" character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD "CarbsG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD "FatG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD "ProteinG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD "CarbsG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD "DishID" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD "FatG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD "MealSlotID" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD "ProteinG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogItems" ADD "CarbsG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogItems" ADD "FatG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogItems" ADD "ProteinG" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."ActivityLogs" ADD "Source" character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    CREATE TABLE public."AccountDeletionRequests" (
        "DeletionRequestID" uuid NOT NULL,
        "UserID" uuid NOT NULL,
        "RequestedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_AccountDeletionRequests" PRIMARY KEY ("DeletionRequestID"),
        CONSTRAINT "FK_AccountDeletionRequests_Users_UserID" FOREIGN KEY ("UserID") REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."RestaurantDishes" ADD CONSTRAINT "CK_RestaurantDishes_Carbs" CHECK ("CarbsG" IS NULL OR "CarbsG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."RestaurantDishes" ADD CONSTRAINT "CK_RestaurantDishes_Fat" CHECK ("FatG" IS NULL OR "FatG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."RestaurantDishes" ADD CONSTRAINT "CK_RestaurantDishes_Protein" CHECK ("ProteinG" IS NULL OR "ProteinG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."PlanQuestionnaireAnswers" ADD CONSTRAINT "CK_PlanQuestionnaireAnswers_Kind" CHECK ("QuestionKind" IN ('Core', 'Dynamic'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."MediaFiles" ADD CONSTRAINT "CK_MediaFiles_BodyView" CHECK ("BodyView" IS NULL OR ("MediaType" = 'BodyPhoto' AND "BodyView" IN ('Front', 'Side', 'Back')));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD CONSTRAINT "CK_FoodPhotoAnalysisItems_Carbs" CHECK ("CarbsG" IS NULL OR "CarbsG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD CONSTRAINT "CK_FoodPhotoAnalysisItems_Fat" CHECK ("FatG" IS NULL OR "FatG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodPhotoAnalysisItems" ADD CONSTRAINT "CK_FoodPhotoAnalysisItems_Protein" CHECK ("ProteinG" IS NULL OR "ProteinG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    CREATE INDEX "IX_FoodLogs_DishID" ON public."FoodLogs" ("DishID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    CREATE INDEX "IX_FoodLogs_MealSlotID" ON public."FoodLogs" ("MealSlotID");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD CONSTRAINT "CK_FoodLogs_Carbs" CHECK ("CarbsG" IS NULL OR "CarbsG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD CONSTRAINT "CK_FoodLogs_CatalogTarget" CHECK ("MealID" IS NULL OR "DishID" IS NULL);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD CONSTRAINT "CK_FoodLogs_Fat" CHECK ("FatG" IS NULL OR "FatG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD CONSTRAINT "CK_FoodLogs_Protein" CHECK ("ProteinG" IS NULL OR "ProteinG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogItems" ADD CONSTRAINT "CK_FoodLogItems_Carbs" CHECK ("CarbsG" IS NULL OR "CarbsG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogItems" ADD CONSTRAINT "CK_FoodLogItems_Fat" CHECK ("FatG" IS NULL OR "FatG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogItems" ADD CONSTRAINT "CK_FoodLogItems_Protein" CHECK ("ProteinG" IS NULL OR "ProteinG" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."ActivityLogs" ADD CONSTRAINT "CK_ActivityLogs_Source" CHECK ("Source" IS NULL OR "Source" IN ('Phone', 'FitnessService', 'Manual'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    CREATE INDEX "IX_AccountDeletionRequests_UserID_RequestedAt" ON public."AccountDeletionRequests" ("UserID", "RequestedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD CONSTRAINT "FK_FoodLogs_MealSlots_MealSlotID" FOREIGN KEY ("MealSlotID") REFERENCES public."MealSlots" ("SlotID") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    ALTER TABLE public."FoodLogs" ADD CONSTRAINT "FK_FoodLogs_RestaurantDishes_DishID" FOREIGN KEY ("DishID") REFERENCES public."RestaurantDishes" ("DishID") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261016153651_AddSrsStorageGaps') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261016153651_AddSrsStorageGaps', '9.0.0');
    END IF;
END $EF$;
COMMIT;