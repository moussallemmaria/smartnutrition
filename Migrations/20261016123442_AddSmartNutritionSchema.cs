using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SmartNutrition.Migrations
{
    /// <inheritdoc />
    public partial class AddSmartNutritionSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActivityLogs",
                schema: "public",
                columns: table => new
                {
                    ActivityID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    ActivityDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ActivityType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    DurationMinutes = table.Column<int>(type: "integer", nullable: true),
                    Steps = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityLogs", x => x.ActivityID);
                    table.CheckConstraint("CK_ActivityLogs_Duration", "\"DurationMinutes\" IS NULL OR \"DurationMinutes\" > 0");
                    table.CheckConstraint("CK_ActivityLogs_Steps", "\"Steps\" IS NULL OR \"Steps\" >= 0");
                    table.ForeignKey(
                        name: "FK_ActivityLogs_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AiConversations",
                schema: "public",
                columns: table => new
                {
                    ConversationID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiConversations", x => x.ConversationID);
                    table.ForeignKey(
                        name: "FK_AiConversations_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Allergens",
                schema: "public",
                columns: table => new
                {
                    AllergenID = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Allergens", x => x.AllergenID);
                });

            migrationBuilder.CreateTable(
                name: "BodyAssessments",
                schema: "public",
                columns: table => new
                {
                    BodyAssessmentID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EstimateSummary = table.Column<string>(type: "text", nullable: true),
                    PhotoRetentionChoice = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BodyAssessments", x => x.BodyAssessmentID);
                    table.ForeignKey(
                        name: "FK_BodyAssessments_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Clinics",
                schema: "public",
                columns: table => new
                {
                    ClinicID = table.Column<Guid>(type: "uuid", nullable: false),
                    ClinicName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Address = table.Column<string>(type: "text", nullable: true),
                    ManagerUserID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Clinics", x => x.ClinicID);
                    table.ForeignKey(
                        name: "FK_Clinics_Users_ManagerUserID",
                        column: x => x.ManagerUserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Cuisines",
                schema: "public",
                columns: table => new
                {
                    CuisineID = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cuisines", x => x.CuisineID);
                });

            migrationBuilder.CreateTable(
                name: "DietaryPreferences",
                schema: "public",
                columns: table => new
                {
                    DietaryPreferenceID = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DietaryPreferences", x => x.DietaryPreferenceID);
                });

            migrationBuilder.CreateTable(
                name: "Foods",
                schema: "public",
                columns: table => new
                {
                    FoodID = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CaloriesPer100g = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    ProteinPer100g = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    CarbsPer100g = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    FatPer100g = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Foods", x => x.FoodID);
                    table.CheckConstraint("CK_Foods_Calories", "\"CaloriesPer100g\" IS NULL OR \"CaloriesPer100g\" >= 0");
                    table.CheckConstraint("CK_Foods_Carbs", "\"CarbsPer100g\" IS NULL OR \"CarbsPer100g\" >= 0");
                    table.CheckConstraint("CK_Foods_Fat", "\"FatPer100g\" IS NULL OR \"FatPer100g\" >= 0");
                    table.CheckConstraint("CK_Foods_Protein", "\"ProteinPer100g\" IS NULL OR \"ProteinPer100g\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "GoalChanges",
                schema: "public",
                columns: table => new
                {
                    GoalChangeID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    PreviousGoal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    NewGoal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalChanges", x => x.GoalChangeID);
                    table.ForeignKey(
                        name: "FK_GoalChanges_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Meals",
                schema: "public",
                columns: table => new
                {
                    MealID = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    MealType = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    Calories = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    ProteinG = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    CarbsG = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    FatG = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    ServingSize = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Instructions = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Meals", x => x.MealID);
                    table.CheckConstraint("CK_Meals_Calories", "\"Calories\" IS NULL OR \"Calories\" >= 0");
                    table.CheckConstraint("CK_Meals_Carbs", "\"CarbsG\" IS NULL OR \"CarbsG\" >= 0");
                    table.CheckConstraint("CK_Meals_Fat", "\"FatG\" IS NULL OR \"FatG\" >= 0");
                    table.CheckConstraint("CK_Meals_MealType", "\"MealType\" IN ('Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink')");
                    table.CheckConstraint("CK_Meals_Protein", "\"ProteinG\" IS NULL OR \"ProteinG\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "MedicalConditions",
                schema: "public",
                columns: table => new
                {
                    ConditionID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    ConditionName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ReviewStatus = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    AutomaticPlanningAllowed = table.Column<bool>(type: "boolean", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalConditions", x => x.ConditionID);
                    table.CheckConstraint("CK_MedicalConditions_ReviewStatus", "\"ReviewStatus\" IN ('Pending', 'Reviewed')");
                    table.ForeignKey(
                        name: "FK_MedicalConditions_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NotificationPreferences",
                schema: "public",
                columns: table => new
                {
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    NotificationType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    PreferredTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationPreferences", x => new { x.UserID, x.NotificationType });
                    table.CheckConstraint("CK_NotificationPreferences_Type", "\"NotificationType\" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress')");
                    table.ForeignKey(
                        name: "FK_NotificationPreferences_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Notifications",
                schema: "public",
                columns: table => new
                {
                    NotificationID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    Message = table.Column<string>(type: "text", nullable: false),
                    NotificationType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ScheduledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notifications", x => x.NotificationID);
                    table.CheckConstraint("CK_Notifications_Type", "\"NotificationType\" IN ('Meal', 'Water', 'Drink', 'Appointment', 'PlanningReview', 'PlanGenerated', 'Progress')");
                    table.ForeignKey(
                        name: "FK_Notifications_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NutritionAssessments",
                schema: "public",
                columns: table => new
                {
                    AssessmentID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EstimatedBMI = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    EstimatedTDEE = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    CalorieTarget = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    ProteinTargetG = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    CarbTargetG = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    FatTargetG = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    WaterTargetMl = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NutritionAssessments", x => x.AssessmentID);
                    table.CheckConstraint("CK_NutritionAssessments_BMI", "\"EstimatedBMI\" > 0");
                    table.CheckConstraint("CK_NutritionAssessments_Calories", "\"CalorieTarget\" > 0");
                    table.CheckConstraint("CK_NutritionAssessments_Carbs", "\"CarbTargetG\" >= 0");
                    table.CheckConstraint("CK_NutritionAssessments_Fat", "\"FatTargetG\" >= 0");
                    table.CheckConstraint("CK_NutritionAssessments_Protein", "\"ProteinTargetG\" >= 0");
                    table.CheckConstraint("CK_NutritionAssessments_TDEE", "\"EstimatedTDEE\" > 0");
                    table.CheckConstraint("CK_NutritionAssessments_Water", "\"WaterTargetMl\" > 0");
                    table.ForeignKey(
                        name: "FK_NutritionAssessments_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlatformSettings",
                schema: "public",
                columns: table => new
                {
                    SettingKey = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SettingValue = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformSettings", x => x.SettingKey);
                });

            migrationBuilder.CreateTable(
                name: "ProgressRecords",
                schema: "public",
                columns: table => new
                {
                    ProgressID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    WeightKg = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgressRecords", x => x.ProgressID);
                    table.CheckConstraint("CK_ProgressRecords_Weight", "\"WeightKg\" IS NULL OR \"WeightKg\" > 0");
                    table.ForeignKey(
                        name: "FK_ProgressRecords_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Restaurants",
                schema: "public",
                columns: table => new
                {
                    RestaurantID = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Location = table.Column<string>(type: "text", nullable: true),
                    ExternalReference = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Restaurants", x => x.RestaurantID);
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionPlans",
                schema: "public",
                columns: table => new
                {
                    SubscriptionPlanID = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPlans", x => x.SubscriptionPlanID);
                });

            migrationBuilder.CreateTable(
                name: "UserProfiles",
                schema: "public",
                columns: table => new
                {
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    Gender = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    HeightCm = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    WeightKg = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                    ActivityLevel = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    WorkoutType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Goal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    DailyBudget = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    PreferredMealsPerDay = table.Column<short>(type: "smallint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserProfiles", x => x.UserID);
                    table.CheckConstraint("CK_UserProfiles_Budget", "\"DailyBudget\" IS NULL OR \"DailyBudget\" >= 0");
                    table.CheckConstraint("CK_UserProfiles_Height", "\"HeightCm\" IS NULL OR \"HeightCm\" > 0");
                    table.CheckConstraint("CK_UserProfiles_MealsPerDay", "\"PreferredMealsPerDay\" IS NULL OR \"PreferredMealsPerDay\" > 0");
                    table.CheckConstraint("CK_UserProfiles_Weight", "\"WeightKg\" IS NULL OR \"WeightKg\" > 0");
                    table.ForeignKey(
                        name: "FK_UserProfiles_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WaterLogs",
                schema: "public",
                columns: table => new
                {
                    WaterLogID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    ConsumedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AmountMl = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaterLogs", x => x.WaterLogID);
                    table.CheckConstraint("CK_WaterLogs_Amount", "\"AmountMl\" > 0");
                    table.ForeignKey(
                        name: "FK_WaterLogs_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WeeklyNutritionReports",
                schema: "public",
                columns: table => new
                {
                    ReportID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    WeekStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    WeekEndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Summary = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WeeklyNutritionReports", x => x.ReportID);
                    table.CheckConstraint("CK_WeeklyNutritionReports_Dates", "\"WeekStartDate\" <= \"WeekEndDate\"");
                    table.ForeignKey(
                        name: "FK_WeeklyNutritionReports_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AiMessages",
                schema: "public",
                columns: table => new
                {
                    MessageID = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationID = table.Column<Guid>(type: "uuid", nullable: false),
                    Sender = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiMessages", x => x.MessageID);
                    table.CheckConstraint("CK_AiMessages_Outcome", "\"Outcome\" IN ('Answered', 'Refused')");
                    table.CheckConstraint("CK_AiMessages_Sender", "\"Sender\" IN ('User', 'Assistant')");
                    table.ForeignKey(
                        name: "FK_AiMessages_AiConversations_ConversationID",
                        column: x => x.ConversationID,
                        principalSchema: "public",
                        principalTable: "AiConversations",
                        principalColumn: "ConversationID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserAllergies",
                schema: "public",
                columns: table => new
                {
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    AllergenID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAllergies", x => new { x.UserID, x.AllergenID });
                    table.ForeignKey(
                        name: "FK_UserAllergies_Allergens_AllergenID",
                        column: x => x.AllergenID,
                        principalSchema: "public",
                        principalTable: "Allergens",
                        principalColumn: "AllergenID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserAllergies_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Dietitians",
                schema: "public",
                columns: table => new
                {
                    DietitianID = table.Column<Guid>(type: "uuid", nullable: false),
                    Specialization = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    VerificationStatus = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    ConsultationPrice = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    ClinicID = table.Column<Guid>(type: "uuid", nullable: true),
                    OffersOnline = table.Column<bool>(type: "boolean", nullable: false),
                    OffersInPerson = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Dietitians", x => x.DietitianID);
                    table.CheckConstraint("CK_Dietitians_Price", "\"ConsultationPrice\" IS NULL OR \"ConsultationPrice\" >= 0");
                    table.CheckConstraint("CK_Dietitians_Verification", "\"VerificationStatus\" IN ('Pending', 'Verified', 'Rejected')");
                    table.ForeignKey(
                        name: "FK_Dietitians_Clinics_ClinicID",
                        column: x => x.ClinicID,
                        principalSchema: "public",
                        principalTable: "Clinics",
                        principalColumn: "ClinicID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Dietitians_Users_DietitianID",
                        column: x => x.DietitianID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserCuisines",
                schema: "public",
                columns: table => new
                {
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    CuisineID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserCuisines", x => new { x.UserID, x.CuisineID });
                    table.ForeignKey(
                        name: "FK_UserCuisines_Cuisines_CuisineID",
                        column: x => x.CuisineID,
                        principalSchema: "public",
                        principalTable: "Cuisines",
                        principalColumn: "CuisineID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserCuisines_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserDietaryPreferences",
                schema: "public",
                columns: table => new
                {
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    DietaryPreferenceID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserDietaryPreferences", x => new { x.UserID, x.DietaryPreferenceID });
                    table.ForeignKey(
                        name: "FK_UserDietaryPreferences_Preferences",
                        column: x => x.DietaryPreferenceID,
                        principalSchema: "public",
                        principalTable: "DietaryPreferences",
                        principalColumn: "DietaryPreferenceID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserDietaryPreferences_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodAllergens",
                schema: "public",
                columns: table => new
                {
                    FoodID = table.Column<Guid>(type: "uuid", nullable: false),
                    AllergenID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodAllergens", x => new { x.FoodID, x.AllergenID });
                    table.ForeignKey(
                        name: "FK_FoodAllergens_Allergens_AllergenID",
                        column: x => x.AllergenID,
                        principalSchema: "public",
                        principalTable: "Allergens",
                        principalColumn: "AllergenID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodAllergens_Foods_FoodID",
                        column: x => x.FoodID,
                        principalSchema: "public",
                        principalTable: "Foods",
                        principalColumn: "FoodID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserFoodDislikes",
                schema: "public",
                columns: table => new
                {
                    DislikeID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodID = table.Column<Guid>(type: "uuid", nullable: true),
                    CustomName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserFoodDislikes", x => x.DislikeID);
                    table.CheckConstraint("CK_UserFoodDislikes_Target", "(\"FoodID\" IS NOT NULL AND \"CustomName\" IS NULL) OR (\"FoodID\" IS NULL AND \"CustomName\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_UserFoodDislikes_Foods_FoodID",
                        column: x => x.FoodID,
                        principalSchema: "public",
                        principalTable: "Foods",
                        principalColumn: "FoodID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserFoodDislikes_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodLogs",
                schema: "public",
                columns: table => new
                {
                    FoodLogID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    MealID = table.Column<Guid>(type: "uuid", nullable: true),
                    ConsumedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    QuantityGrams = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    EstimatedCalories = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    Source = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    ConfirmedByUser = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodLogs", x => x.FoodLogID);
                    table.CheckConstraint("CK_FoodLogs_Calories", "\"EstimatedCalories\" IS NULL OR \"EstimatedCalories\" >= 0");
                    table.CheckConstraint("CK_FoodLogs_Quantity", "\"QuantityGrams\" > 0");
                    table.CheckConstraint("CK_FoodLogs_Source", "\"Source\" IN ('Manual', 'Plan', 'AI')");
                    table.ForeignKey(
                        name: "FK_FoodLogs_Meals_MealID",
                        column: x => x.MealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodLogs_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MealIngredients",
                schema: "public",
                columns: table => new
                {
                    MealID = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodID = table.Column<Guid>(type: "uuid", nullable: false),
                    QuantityGrams = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealIngredients", x => new { x.MealID, x.FoodID });
                    table.CheckConstraint("CK_MealIngredients_Quantity", "\"QuantityGrams\" > 0");
                    table.ForeignKey(
                        name: "FK_MealIngredients_Foods_FoodID",
                        column: x => x.FoodID,
                        principalSchema: "public",
                        principalTable: "Foods",
                        principalColumn: "FoodID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealIngredients_Meals_MealID",
                        column: x => x.MealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserFavoriteMeals",
                schema: "public",
                columns: table => new
                {
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    MealID = table.Column<Guid>(type: "uuid", nullable: false),
                    SavedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserFavoriteMeals", x => new { x.UserID, x.MealID });
                    table.ForeignKey(
                        name: "FK_UserFavoriteMeals_Meals_MealID",
                        column: x => x.MealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserFavoriteMeals_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MealPlans",
                schema: "public",
                columns: table => new
                {
                    PlanID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessmentID = table.Column<Guid>(type: "uuid", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    AdaptationLevel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    EstimatedCost = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealPlans", x => x.PlanID);
                    table.CheckConstraint("CK_MealPlans_Adaptation", "\"AdaptationLevel\" IN ('Basic', 'Advanced')");
                    table.CheckConstraint("CK_MealPlans_Cost", "\"EstimatedCost\" IS NULL OR \"EstimatedCost\" >= 0");
                    table.CheckConstraint("CK_MealPlans_Dates", "\"StartDate\" <= \"EndDate\"");
                    table.CheckConstraint("CK_MealPlans_Status", "\"Status\" IN ('Draft', 'Active', 'Completed')");
                    table.ForeignKey(
                        name: "FK_MealPlans_NutritionAssessments_AssessmentID",
                        column: x => x.AssessmentID,
                        principalSchema: "public",
                        principalTable: "NutritionAssessments",
                        principalColumn: "AssessmentID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealPlans_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MediaFiles",
                schema: "public",
                columns: table => new
                {
                    MediaID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    BodyAssessmentID = table.Column<Guid>(type: "uuid", nullable: true),
                    ProgressRecordID = table.Column<Guid>(type: "uuid", nullable: true),
                    StoragePath = table.Column<string>(type: "text", nullable: false),
                    MediaType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaFiles", x => x.MediaID);
                    table.CheckConstraint("CK_MediaFiles_MediaType", "\"MediaType\" IN ('BodyPhoto', 'FoodPhoto', 'ProgressPhoto')");
                    table.ForeignKey(
                        name: "FK_MediaFiles_BodyAssessments_BodyAssessmentID",
                        column: x => x.BodyAssessmentID,
                        principalSchema: "public",
                        principalTable: "BodyAssessments",
                        principalColumn: "BodyAssessmentID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MediaFiles_ProgressRecords_ProgressRecordID",
                        column: x => x.ProgressRecordID,
                        principalSchema: "public",
                        principalTable: "ProgressRecords",
                        principalColumn: "ProgressID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MediaFiles_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProgressMeasurements",
                schema: "public",
                columns: table => new
                {
                    MeasurementID = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgressID = table.Column<Guid>(type: "uuid", nullable: false),
                    MeasurementName = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ValueCm = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgressMeasurements", x => x.MeasurementID);
                    table.CheckConstraint("CK_ProgressMeasurements_Value", "\"ValueCm\" > 0");
                    table.ForeignKey(
                        name: "FK_ProgressMeasurements_ProgressRecords_ProgressID",
                        column: x => x.ProgressID,
                        principalSchema: "public",
                        principalTable: "ProgressRecords",
                        principalColumn: "ProgressID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RestaurantDishes",
                schema: "public",
                columns: table => new
                {
                    DishID = table.Column<Guid>(type: "uuid", nullable: false),
                    RestaurantID = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    EstimatedCalories = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    Price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    LastUpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RestaurantDishes", x => x.DishID);
                    table.CheckConstraint("CK_RestaurantDishes_Calories", "\"EstimatedCalories\" IS NULL OR \"EstimatedCalories\" >= 0");
                    table.CheckConstraint("CK_RestaurantDishes_Price", "\"Price\" IS NULL OR \"Price\" >= 0");
                    table.ForeignKey(
                        name: "FK_RestaurantDishes_Restaurants_RestaurantID",
                        column: x => x.RestaurantID,
                        principalSchema: "public",
                        principalTable: "Restaurants",
                        principalColumn: "RestaurantID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlanEntitlements",
                schema: "public",
                columns: table => new
                {
                    EntitlementID = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriptionPlanID = table.Column<Guid>(type: "uuid", nullable: false),
                    FeatureCode = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    AccessMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UsageLimit = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanEntitlements", x => x.EntitlementID);
                    table.CheckConstraint("CK_PlanEntitlements_Access", "\"AccessMode\" IN ('Included', 'Limited', 'Unavailable', 'Basic', 'Advanced', 'Optimized', 'Detailed')");
                    table.CheckConstraint("CK_PlanEntitlements_Feature", "\"FeatureCode\" IN ('NutritionAssessment', 'BasicMealPlan', 'DailyMealSwap', 'MultipleMealSwaps', 'MultiDayPlanEditing', 'AiAssistant', 'FoodPhotoAnalysis', 'AdaptiveMealPlan', 'GroceryList', 'RestaurantRecommendations', 'BudgetOptimization', 'ProgressAnalytics', 'WeeklyNutritionReport')");
                    table.CheckConstraint("CK_PlanEntitlements_Limit", "\"UsageLimit\" IS NULL OR \"UsageLimit\" >= 0");
                    table.ForeignKey(
                        name: "FK_PlanEntitlements_SubscriptionPlans_SubscriptionPlanID",
                        column: x => x.SubscriptionPlanID,
                        principalSchema: "public",
                        principalTable: "SubscriptionPlans",
                        principalColumn: "SubscriptionPlanID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Subscriptions",
                schema: "public",
                columns: table => new
                {
                    SubscriptionID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriptionPlanID = table.Column<Guid>(type: "uuid", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscriptions", x => x.SubscriptionID);
                    table.CheckConstraint("CK_Subscriptions_Dates", "\"StartDate\" <= \"EndDate\"");
                    table.CheckConstraint("CK_Subscriptions_Status", "\"Status\" IN ('Active', 'Expired', 'Cancelled')");
                    table.ForeignKey(
                        name: "FK_Subscriptions_SubscriptionPlans_SubscriptionPlanID",
                        column: x => x.SubscriptionPlanID,
                        principalSchema: "public",
                        principalTable: "SubscriptionPlans",
                        principalColumn: "SubscriptionPlanID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Subscriptions_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Appointments",
                schema: "public",
                columns: table => new
                {
                    AppointmentID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    DietitianID = table.Column<Guid>(type: "uuid", nullable: false),
                    StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    ConsultationPriceSnapshot = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    RequiredDepositAmount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false, computedColumnSql: "ROUND(\"ConsultationPriceSnapshot\" * 0.5, 2)", stored: true),
                    RescheduledFromAppointmentID = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Appointments", x => x.AppointmentID);
                    table.CheckConstraint("CK_Appointments_Mode", "\"Mode\" IN ('Online', 'InPerson')");
                    table.CheckConstraint("CK_Appointments_Price", "\"ConsultationPriceSnapshot\" >= 0");
                    table.CheckConstraint("CK_Appointments_Status", "\"Status\" IN ('PendingDeposit', 'Booked', 'Cancelled', 'Completed', 'Rescheduled')");
                    table.CheckConstraint("CK_Appointments_Time", "\"StartsAt\" < \"EndsAt\"");
                    table.ForeignKey(
                        name: "FK_Appointments_Appointments_RescheduledFromAppointmentID",
                        column: x => x.RescheduledFromAppointmentID,
                        principalSchema: "public",
                        principalTable: "Appointments",
                        principalColumn: "AppointmentID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Appointments_Dietitians_DietitianID",
                        column: x => x.DietitianID,
                        principalSchema: "public",
                        principalTable: "Dietitians",
                        principalColumn: "DietitianID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Appointments_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClientAssignments",
                schema: "public",
                columns: table => new
                {
                    DietitianID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientAssignments", x => new { x.DietitianID, x.UserID });
                    table.CheckConstraint("CK_ClientAssignments_Status", "\"Status\" IN ('Active', 'Ended')");
                    table.ForeignKey(
                        name: "FK_ClientAssignments_Dietitians_DietitianID",
                        column: x => x.DietitianID,
                        principalSchema: "public",
                        principalTable: "Dietitians",
                        principalColumn: "DietitianID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClientAssignments_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DietitianAvailability",
                schema: "public",
                columns: table => new
                {
                    AvailabilityID = table.Column<Guid>(type: "uuid", nullable: false),
                    DietitianID = table.Column<Guid>(type: "uuid", nullable: false),
                    StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DietitianAvailability", x => x.AvailabilityID);
                    table.CheckConstraint("CK_DietitianAvailability_Mode", "\"Mode\" IN ('Online', 'InPerson', 'Either')");
                    table.CheckConstraint("CK_DietitianAvailability_Status", "\"Status\" IN ('Open', 'Removed')");
                    table.CheckConstraint("CK_DietitianAvailability_Time", "\"StartsAt\" < \"EndsAt\"");
                    table.ForeignKey(
                        name: "FK_DietitianAvailability_Dietitians_DietitianID",
                        column: x => x.DietitianID,
                        principalSchema: "public",
                        principalTable: "Dietitians",
                        principalColumn: "DietitianID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DietitianLanguages",
                schema: "public",
                columns: table => new
                {
                    DietitianID = table.Column<Guid>(type: "uuid", nullable: false),
                    LanguageName = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DietitianLanguages", x => new { x.DietitianID, x.LanguageName });
                    table.ForeignKey(
                        name: "FK_DietitianLanguages_Dietitians_DietitianID",
                        column: x => x.DietitianID,
                        principalSchema: "public",
                        principalTable: "Dietitians",
                        principalColumn: "DietitianID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GroceryLists",
                schema: "public",
                columns: table => new
                {
                    GroceryListID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanID = table.Column<Guid>(type: "uuid", nullable: false),
                    ListType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroceryLists", x => x.GroceryListID);
                    table.CheckConstraint("CK_GroceryLists_Type", "\"ListType\" IN ('Basic', 'Optimized')");
                    table.ForeignKey(
                        name: "FK_GroceryLists_MealPlans_PlanID",
                        column: x => x.PlanID,
                        principalSchema: "public",
                        principalTable: "MealPlans",
                        principalColumn: "PlanID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroceryLists_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlanDays",
                schema: "public",
                columns: table => new
                {
                    PlanDayID = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanID = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsFlexibleDay = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanDays", x => x.PlanDayID);
                    table.ForeignKey(
                        name: "FK_PlanDays_MealPlans_PlanID",
                        column: x => x.PlanID,
                        principalSchema: "public",
                        principalTable: "MealPlans",
                        principalColumn: "PlanID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlanQuestionnaires",
                schema: "public",
                columns: table => new
                {
                    QuestionnaireID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    PreviousPlanID = table.Column<Guid>(type: "uuid", nullable: true),
                    ResultingPlanID = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanQuestionnaires", x => x.QuestionnaireID);
                    table.CheckConstraint("CK_PlanQuestionnaires_Completed", "\"Status\" <> 'Completed' OR \"CompletedAt\" IS NOT NULL");
                    table.CheckConstraint("CK_PlanQuestionnaires_Status", "\"Status\" IN ('Pending', 'Completed')");
                    table.ForeignKey(
                        name: "FK_PlanQuestionnaires_MealPlans_PreviousPlanID",
                        column: x => x.PreviousPlanID,
                        principalSchema: "public",
                        principalTable: "MealPlans",
                        principalColumn: "PlanID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PlanQuestionnaires_MealPlans_ResultingPlanID",
                        column: x => x.ResultingPlanID,
                        principalSchema: "public",
                        principalTable: "MealPlans",
                        principalColumn: "PlanID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PlanQuestionnaires_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodPhotoAnalyses",
                schema: "public",
                columns: table => new
                {
                    AnalysisID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaID = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FoodLogID = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodPhotoAnalyses", x => x.AnalysisID);
                    table.CheckConstraint("CK_FoodPhotoAnalyses_Confirmed", "\"Status\" <> 'Confirmed' OR \"FoodLogID\" IS NOT NULL");
                    table.CheckConstraint("CK_FoodPhotoAnalyses_Status", "\"Status\" IN ('PendingConfirmation', 'Confirmed', 'Discarded')");
                    table.ForeignKey(
                        name: "FK_FoodPhotoAnalyses_FoodLogs_FoodLogID",
                        column: x => x.FoodLogID,
                        principalSchema: "public",
                        principalTable: "FoodLogs",
                        principalColumn: "FoodLogID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodPhotoAnalyses_MediaFiles_MediaID",
                        column: x => x.MediaID,
                        principalSchema: "public",
                        principalTable: "MediaFiles",
                        principalColumn: "MediaID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodPhotoAnalyses_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DishAllergens",
                schema: "public",
                columns: table => new
                {
                    DishID = table.Column<Guid>(type: "uuid", nullable: false),
                    AllergenID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DishAllergens", x => new { x.DishID, x.AllergenID });
                    table.ForeignKey(
                        name: "FK_DishAllergens_Allergens_AllergenID",
                        column: x => x.AllergenID,
                        principalSchema: "public",
                        principalTable: "Allergens",
                        principalColumn: "AllergenID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DishAllergens_RestaurantDishes_DishID",
                        column: x => x.DishID,
                        principalSchema: "public",
                        principalTable: "RestaurantDishes",
                        principalColumn: "DishID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                schema: "public",
                columns: table => new
                {
                    PaymentID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    AppointmentID = table.Column<Guid>(type: "uuid", nullable: true),
                    SubscriptionID = table.Column<Guid>(type: "uuid", nullable: true),
                    ClinicID = table.Column<Guid>(type: "uuid", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    Method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Purpose = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Provider = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ProviderReference = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.PaymentID);
                    table.CheckConstraint("CK_Payments_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_Payments_Method", "\"Method\" IN ('Card', 'Whish', 'OMT')");
                    table.CheckConstraint("CK_Payments_Purpose", "\"Purpose\" IN ('AppointmentDeposit', 'Subscription', 'ClinicPlatformFee')");
                    table.CheckConstraint("CK_Payments_PurposeTarget", "(\"Purpose\" = 'AppointmentDeposit' AND \"AppointmentID\" IS NOT NULL AND \"SubscriptionID\" IS NULL AND \"ClinicID\" IS NULL)\r\nOR (\"Purpose\" = 'Subscription' AND \"SubscriptionID\" IS NOT NULL AND \"AppointmentID\" IS NULL AND \"ClinicID\" IS NULL)\r\nOR (\"Purpose\" = 'ClinicPlatformFee' AND \"ClinicID\" IS NOT NULL AND \"AppointmentID\" IS NULL AND \"SubscriptionID\" IS NULL)");
                    table.CheckConstraint("CK_Payments_Status", "\"Status\" IN ('Pending', 'Succeeded', 'Failed', 'Refunded')");
                    table.ForeignKey(
                        name: "FK_Payments_Appointments_AppointmentID",
                        column: x => x.AppointmentID,
                        principalSchema: "public",
                        principalTable: "Appointments",
                        principalColumn: "AppointmentID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payments_Clinics_ClinicID",
                        column: x => x.ClinicID,
                        principalSchema: "public",
                        principalTable: "Clinics",
                        principalColumn: "ClinicID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payments_Subscriptions_SubscriptionID",
                        column: x => x.SubscriptionID,
                        principalSchema: "public",
                        principalTable: "Subscriptions",
                        principalColumn: "SubscriptionID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payments_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GroceryListItems",
                schema: "public",
                columns: table => new
                {
                    ItemID = table.Column<Guid>(type: "uuid", nullable: false),
                    GroceryListID = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodID = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    QuantityGrams = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    IsChecked = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroceryListItems", x => x.ItemID);
                    table.CheckConstraint("CK_GroceryListItems_Quantity", "\"QuantityGrams\" > 0");
                    table.ForeignKey(
                        name: "FK_GroceryListItems_Foods_FoodID",
                        column: x => x.FoodID,
                        principalSchema: "public",
                        principalTable: "Foods",
                        principalColumn: "FoodID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroceryListItems_GroceryLists_GroceryListID",
                        column: x => x.GroceryListID,
                        principalSchema: "public",
                        principalTable: "GroceryLists",
                        principalColumn: "GroceryListID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MealSlots",
                schema: "public",
                columns: table => new
                {
                    SlotID = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanDayID = table.Column<Guid>(type: "uuid", nullable: false),
                    SlotType = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    PreparationMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SelectedMealID = table.Column<Guid>(type: "uuid", nullable: true),
                    SelectedDishID = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealSlots", x => x.SlotID);
                    table.CheckConstraint("CK_MealSlots_PreparationMode", "\"PreparationMode\" IN ('Home', 'Restaurant')");
                    table.CheckConstraint("CK_MealSlots_SlotType", "\"SlotType\" IN ('Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink')");
                    table.CheckConstraint("CK_MealSlots_Status", "\"Status\" IN ('Planned', 'Completed', 'Skipped')");
                    table.ForeignKey(
                        name: "FK_MealSlots_Meals_SelectedMealID",
                        column: x => x.SelectedMealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealSlots_PlanDays_PlanDayID",
                        column: x => x.PlanDayID,
                        principalSchema: "public",
                        principalTable: "PlanDays",
                        principalColumn: "PlanDayID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealSlots_RestaurantDishes_SelectedDishID",
                        column: x => x.SelectedDishID,
                        principalSchema: "public",
                        principalTable: "RestaurantDishes",
                        principalColumn: "DishID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlanQuestionnaireAnswers",
                schema: "public",
                columns: table => new
                {
                    AnswerID = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionnaireID = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    AnswerText = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanQuestionnaireAnswers", x => x.AnswerID);
                    table.ForeignKey(
                        name: "FK_PlanQuestionnaireAnswers_PlanQuestionnaires_QuestionnaireID",
                        column: x => x.QuestionnaireID,
                        principalSchema: "public",
                        principalTable: "PlanQuestionnaires",
                        principalColumn: "QuestionnaireID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodPhotoAnalysisItems",
                schema: "public",
                columns: table => new
                {
                    ItemID = table.Column<Guid>(type: "uuid", nullable: false),
                    AnalysisID = table.Column<Guid>(type: "uuid", nullable: false),
                    FoodID = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    QuantityGrams = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: true),
                    EstimatedCalories = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    IsUserCorrected = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodPhotoAnalysisItems", x => x.ItemID);
                    table.CheckConstraint("CK_FoodPhotoAnalysisItems_Calories", "\"EstimatedCalories\" IS NULL OR \"EstimatedCalories\" >= 0");
                    table.CheckConstraint("CK_FoodPhotoAnalysisItems_Quantity", "\"QuantityGrams\" IS NULL OR \"QuantityGrams\" > 0");
                    table.ForeignKey(
                        name: "FK_FoodPhotoAnalysisItems_FoodPhotoAnalyses_AnalysisID",
                        column: x => x.AnalysisID,
                        principalSchema: "public",
                        principalTable: "FoodPhotoAnalyses",
                        principalColumn: "AnalysisID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodPhotoAnalysisItems_Foods_FoodID",
                        column: x => x.FoodID,
                        principalSchema: "public",
                        principalTable: "Foods",
                        principalColumn: "FoodID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClinicPlatformFees",
                schema: "public",
                columns: table => new
                {
                    FeeID = table.Column<Guid>(type: "uuid", nullable: false),
                    ClinicID = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodEnd = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    PaymentID = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicPlatformFees", x => x.FeeID);
                    table.CheckConstraint("CK_ClinicPlatformFees_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_ClinicPlatformFees_Dates", "\"PeriodStart\" <= \"PeriodEnd\"");
                    table.CheckConstraint("CK_ClinicPlatformFees_Status", "\"Status\" IN ('Due', 'Paid', 'Waived')");
                    table.ForeignKey(
                        name: "FK_ClinicPlatformFees_Clinics_ClinicID",
                        column: x => x.ClinicID,
                        principalSchema: "public",
                        principalTable: "Clinics",
                        principalColumn: "ClinicID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicPlatformFees_Payments_PaymentID",
                        column: x => x.PaymentID,
                        principalSchema: "public",
                        principalTable: "Payments",
                        principalColumn: "PaymentID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MealChanges",
                schema: "public",
                columns: table => new
                {
                    ChangeID = table.Column<Guid>(type: "uuid", nullable: false),
                    SlotID = table.Column<Guid>(type: "uuid", nullable: false),
                    UserID = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PreviousMealID = table.Column<Guid>(type: "uuid", nullable: false),
                    NewMealID = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealChanges", x => x.ChangeID);
                    table.ForeignKey(
                        name: "FK_MealChanges_MealSlots_SlotID",
                        column: x => x.SlotID,
                        principalSchema: "public",
                        principalTable: "MealSlots",
                        principalColumn: "SlotID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealChanges_Meals_NewMealID",
                        column: x => x.NewMealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealChanges_Meals_PreviousMealID",
                        column: x => x.PreviousMealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealChanges_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "public",
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MealOptions",
                schema: "public",
                columns: table => new
                {
                    SlotID = table.Column<Guid>(type: "uuid", nullable: false),
                    MealID = table.Column<Guid>(type: "uuid", nullable: false),
                    OptionRank = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealOptions", x => new { x.SlotID, x.MealID });
                    table.CheckConstraint("CK_MealOptions_Rank", "\"OptionRank\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_MealOptions_MealSlots_SlotID",
                        column: x => x.SlotID,
                        principalSchema: "public",
                        principalTable: "MealSlots",
                        principalColumn: "SlotID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MealOptions_Meals_MealID",
                        column: x => x.MealID,
                        principalSchema: "public",
                        principalTable: "Meals",
                        principalColumn: "MealID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RestaurantSlotOptions",
                schema: "public",
                columns: table => new
                {
                    SlotID = table.Column<Guid>(type: "uuid", nullable: false),
                    DishID = table.Column<Guid>(type: "uuid", nullable: false),
                    OptionRank = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RestaurantSlotOptions", x => new { x.SlotID, x.DishID });
                    table.CheckConstraint("CK_RestaurantSlotOptions_Rank", "\"OptionRank\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_RestaurantSlotOptions_MealSlots_SlotID",
                        column: x => x.SlotID,
                        principalSchema: "public",
                        principalTable: "MealSlots",
                        principalColumn: "SlotID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RestaurantSlotOptions_RestaurantDishes_DishID",
                        column: x => x.DishID,
                        principalSchema: "public",
                        principalTable: "RestaurantDishes",
                        principalColumn: "DishID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "SubscriptionPlans",
                columns: new[] { "SubscriptionPlanID", "Code", "Name" },
                values: new object[,]
                {
                    { new Guid("f0000001-0000-4000-8000-000000000000"), "Free", "Free" },
                    { new Guid("f0000002-0000-4000-8000-000000000000"), "Premium", "Premium" }
                });

            migrationBuilder.InsertData(
                schema: "public",
                table: "PlanEntitlements",
                columns: new[] { "EntitlementID", "AccessMode", "FeatureCode", "SubscriptionPlanID", "UsageLimit" },
                values: new object[,]
                {
                    { new Guid("f0000001-0000-4000-8000-000000000001"), "Included", "NutritionAssessment", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000002"), "Included", "BasicMealPlan", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000003"), "Limited", "DailyMealSwap", new Guid("f0000001-0000-4000-8000-000000000000"), 1 },
                    { new Guid("f0000001-0000-4000-8000-000000000004"), "Unavailable", "MultipleMealSwaps", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000005"), "Unavailable", "MultiDayPlanEditing", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000006"), "Limited", "AiAssistant", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000007"), "Limited", "FoodPhotoAnalysis", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000008"), "Basic", "AdaptiveMealPlan", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000009"), "Basic", "GroceryList", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000010"), "Limited", "RestaurantRecommendations", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000011"), "Basic", "BudgetOptimization", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000012"), "Basic", "ProgressAnalytics", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000001-0000-4000-8000-000000000013"), "Unavailable", "WeeklyNutritionReport", new Guid("f0000001-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000001"), "Included", "NutritionAssessment", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000002"), "Included", "BasicMealPlan", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000003"), "Included", "DailyMealSwap", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000004"), "Included", "MultipleMealSwaps", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000005"), "Included", "MultiDayPlanEditing", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000006"), "Included", "AiAssistant", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000007"), "Included", "FoodPhotoAnalysis", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000008"), "Advanced", "AdaptiveMealPlan", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000009"), "Optimized", "GroceryList", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000010"), "Advanced", "RestaurantRecommendations", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000011"), "Advanced", "BudgetOptimization", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000012"), "Detailed", "ProgressAnalytics", new Guid("f0000002-0000-4000-8000-000000000000"), null },
                    { new Guid("f0000002-0000-4000-8000-000000000013"), "Included", "WeeklyNutritionReport", new Guid("f0000002-0000-4000-8000-000000000000"), null }
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Role",
                schema: "public",
                table: "Users",
                sql: "\"Role\" IN ('User', 'Dietitian', 'ClinicAdmin', 'Admin')");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_UserID_ActivityDate",
                schema: "public",
                table: "ActivityLogs",
                columns: new[] { "UserID", "ActivityDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AiConversations_UserID_CreatedAt",
                schema: "public",
                table: "AiConversations",
                columns: new[] { "UserID", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiMessages_ConversationID_CreatedAt",
                schema: "public",
                table: "AiMessages",
                columns: new[] { "ConversationID", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Allergens_Name",
                schema: "public",
                table: "Allergens",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Appointments_DietitianID_StartsAt",
                schema: "public",
                table: "Appointments",
                columns: new[] { "DietitianID", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Appointments_RescheduledFromAppointmentID",
                schema: "public",
                table: "Appointments",
                column: "RescheduledFromAppointmentID");

            migrationBuilder.CreateIndex(
                name: "IX_Appointments_UserID_StartsAt",
                schema: "public",
                table: "Appointments",
                columns: new[] { "UserID", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BodyAssessments_UserID_CreatedAt",
                schema: "public",
                table: "BodyAssessments",
                columns: new[] { "UserID", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ClientAssignments_UserID",
                schema: "public",
                table: "ClientAssignments",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPlatformFees_ClinicID_PeriodStart",
                schema: "public",
                table: "ClinicPlatformFees",
                columns: new[] { "ClinicID", "PeriodStart" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPlatformFees_PaymentID",
                schema: "public",
                table: "ClinicPlatformFees",
                column: "PaymentID");

            migrationBuilder.CreateIndex(
                name: "IX_Clinics_ManagerUserID",
                schema: "public",
                table: "Clinics",
                column: "ManagerUserID");

            migrationBuilder.CreateIndex(
                name: "IX_Cuisines_Name",
                schema: "public",
                table: "Cuisines",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DietaryPreferences_Name",
                schema: "public",
                table: "DietaryPreferences",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DietitianAvailability_DietitianID_StartsAt",
                schema: "public",
                table: "DietitianAvailability",
                columns: new[] { "DietitianID", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Dietitians_ClinicID",
                schema: "public",
                table: "Dietitians",
                column: "ClinicID");

            migrationBuilder.CreateIndex(
                name: "IX_Dietitians_VerificationStatus",
                schema: "public",
                table: "Dietitians",
                column: "VerificationStatus");

            migrationBuilder.CreateIndex(
                name: "IX_DishAllergens_AllergenID",
                schema: "public",
                table: "DishAllergens",
                column: "AllergenID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodAllergens_AllergenID",
                schema: "public",
                table: "FoodAllergens",
                column: "AllergenID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodLogs_MealID",
                schema: "public",
                table: "FoodLogs",
                column: "MealID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodLogs_UserID_ConsumedAt",
                schema: "public",
                table: "FoodLogs",
                columns: new[] { "UserID", "ConsumedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodPhotoAnalyses_FoodLogID",
                schema: "public",
                table: "FoodPhotoAnalyses",
                column: "FoodLogID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodPhotoAnalyses_MediaID",
                schema: "public",
                table: "FoodPhotoAnalyses",
                column: "MediaID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodPhotoAnalyses_UserID_CreatedAt",
                schema: "public",
                table: "FoodPhotoAnalyses",
                columns: new[] { "UserID", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodPhotoAnalysisItems_AnalysisID",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                column: "AnalysisID");

            migrationBuilder.CreateIndex(
                name: "IX_FoodPhotoAnalysisItems_FoodID",
                schema: "public",
                table: "FoodPhotoAnalysisItems",
                column: "FoodID");

            migrationBuilder.CreateIndex(
                name: "IX_Foods_Name",
                schema: "public",
                table: "Foods",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_GoalChanges_UserID",
                schema: "public",
                table: "GoalChanges",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_GroceryListItems_FoodID",
                schema: "public",
                table: "GroceryListItems",
                column: "FoodID");

            migrationBuilder.CreateIndex(
                name: "IX_GroceryListItems_GroceryListID",
                schema: "public",
                table: "GroceryListItems",
                column: "GroceryListID");

            migrationBuilder.CreateIndex(
                name: "IX_GroceryLists_PlanID",
                schema: "public",
                table: "GroceryLists",
                column: "PlanID");

            migrationBuilder.CreateIndex(
                name: "IX_GroceryLists_UserID",
                schema: "public",
                table: "GroceryLists",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_MealChanges_NewMealID",
                schema: "public",
                table: "MealChanges",
                column: "NewMealID");

            migrationBuilder.CreateIndex(
                name: "IX_MealChanges_PreviousMealID",
                schema: "public",
                table: "MealChanges",
                column: "PreviousMealID");

            migrationBuilder.CreateIndex(
                name: "IX_MealChanges_SlotID",
                schema: "public",
                table: "MealChanges",
                column: "SlotID");

            migrationBuilder.CreateIndex(
                name: "IX_MealChanges_UserID_ChangedAt",
                schema: "public",
                table: "MealChanges",
                columns: new[] { "UserID", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MealIngredients_FoodID",
                schema: "public",
                table: "MealIngredients",
                column: "FoodID");

            migrationBuilder.CreateIndex(
                name: "IX_MealOptions_MealID",
                schema: "public",
                table: "MealOptions",
                column: "MealID");

            migrationBuilder.CreateIndex(
                name: "IX_MealPlans_AssessmentID",
                schema: "public",
                table: "MealPlans",
                column: "AssessmentID");

            migrationBuilder.CreateIndex(
                name: "IX_MealPlans_UserID_StartDate",
                schema: "public",
                table: "MealPlans",
                columns: new[] { "UserID", "StartDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Meals_Name",
                schema: "public",
                table: "Meals",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_MealSlots_PlanDayID",
                schema: "public",
                table: "MealSlots",
                column: "PlanDayID");

            migrationBuilder.CreateIndex(
                name: "IX_MealSlots_SelectedDishID",
                schema: "public",
                table: "MealSlots",
                column: "SelectedDishID");

            migrationBuilder.CreateIndex(
                name: "IX_MealSlots_SelectedMealID",
                schema: "public",
                table: "MealSlots",
                column: "SelectedMealID");

            migrationBuilder.CreateIndex(
                name: "IX_MediaFiles_BodyAssessmentID",
                schema: "public",
                table: "MediaFiles",
                column: "BodyAssessmentID");

            migrationBuilder.CreateIndex(
                name: "IX_MediaFiles_ProgressRecordID",
                schema: "public",
                table: "MediaFiles",
                column: "ProgressRecordID");

            migrationBuilder.CreateIndex(
                name: "IX_MediaFiles_UserID",
                schema: "public",
                table: "MediaFiles",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalConditions_UserID",
                schema: "public",
                table: "MedicalConditions",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserID_ScheduledAt",
                schema: "public",
                table: "Notifications",
                columns: new[] { "UserID", "ScheduledAt" });

            migrationBuilder.CreateIndex(
                name: "IX_NutritionAssessments_UserID_AssessedAt",
                schema: "public",
                table: "NutritionAssessments",
                columns: new[] { "UserID", "AssessedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_AppointmentID",
                schema: "public",
                table: "Payments",
                column: "AppointmentID");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ClinicID",
                schema: "public",
                table: "Payments",
                column: "ClinicID");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_SubscriptionID",
                schema: "public",
                table: "Payments",
                column: "SubscriptionID");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_UserID_CreatedAt",
                schema: "public",
                table: "Payments",
                columns: new[] { "UserID", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanDays_PlanID_PlanDate",
                schema: "public",
                table: "PlanDays",
                columns: new[] { "PlanID", "PlanDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanEntitlements_SubscriptionPlanID_FeatureCode",
                schema: "public",
                table: "PlanEntitlements",
                columns: new[] { "SubscriptionPlanID", "FeatureCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanQuestionnaireAnswers_QuestionnaireID_QuestionCode",
                schema: "public",
                table: "PlanQuestionnaireAnswers",
                columns: new[] { "QuestionnaireID", "QuestionCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanQuestionnaires_PreviousPlanID",
                schema: "public",
                table: "PlanQuestionnaires",
                column: "PreviousPlanID");

            migrationBuilder.CreateIndex(
                name: "IX_PlanQuestionnaires_ResultingPlanID",
                schema: "public",
                table: "PlanQuestionnaires",
                column: "ResultingPlanID");

            migrationBuilder.CreateIndex(
                name: "IX_PlanQuestionnaires_UserID",
                schema: "public",
                table: "PlanQuestionnaires",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_ProgressMeasurements_ProgressID_MeasurementName",
                schema: "public",
                table: "ProgressMeasurements",
                columns: new[] { "ProgressID", "MeasurementName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProgressRecords_UserID_RecordedOn",
                schema: "public",
                table: "ProgressRecords",
                columns: new[] { "UserID", "RecordedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_RestaurantDishes_RestaurantID",
                schema: "public",
                table: "RestaurantDishes",
                column: "RestaurantID");

            migrationBuilder.CreateIndex(
                name: "IX_Restaurants_Name",
                schema: "public",
                table: "Restaurants",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_RestaurantSlotOptions_DishID",
                schema: "public",
                table: "RestaurantSlotOptions",
                column: "DishID");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPlans_Code",
                schema: "public",
                table: "SubscriptionPlans",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_OneActive",
                schema: "public",
                table: "Subscriptions",
                column: "UserID",
                unique: true,
                filter: "\"Status\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_SubscriptionPlanID",
                schema: "public",
                table: "Subscriptions",
                column: "SubscriptionPlanID");

            migrationBuilder.CreateIndex(
                name: "IX_UserAllergies_AllergenID",
                schema: "public",
                table: "UserAllergies",
                column: "AllergenID");

            migrationBuilder.CreateIndex(
                name: "IX_UserCuisines_CuisineID",
                schema: "public",
                table: "UserCuisines",
                column: "CuisineID");

            migrationBuilder.CreateIndex(
                name: "IX_UserDietaryPreferences_DietaryPreferenceID",
                schema: "public",
                table: "UserDietaryPreferences",
                column: "DietaryPreferenceID");

            migrationBuilder.CreateIndex(
                name: "IX_UserFavoriteMeals_MealID",
                schema: "public",
                table: "UserFavoriteMeals",
                column: "MealID");

            migrationBuilder.CreateIndex(
                name: "IX_UserFoodDislikes_FoodID",
                schema: "public",
                table: "UserFoodDislikes",
                column: "FoodID");

            migrationBuilder.CreateIndex(
                name: "IX_UserFoodDislikes_User_CustomName",
                schema: "public",
                table: "UserFoodDislikes",
                columns: new[] { "UserID", "CustomName" },
                unique: true,
                filter: "\"CustomName\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UserFoodDislikes_User_Food",
                schema: "public",
                table: "UserFoodDislikes",
                columns: new[] { "UserID", "FoodID" },
                unique: true,
                filter: "\"FoodID\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WaterLogs_UserID_ConsumedAt",
                schema: "public",
                table: "WaterLogs",
                columns: new[] { "UserID", "ConsumedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WeeklyNutritionReports_UserID_WeekStartDate",
                schema: "public",
                table: "WeeklyNutritionReports",
                columns: new[] { "UserID", "WeekStartDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivityLogs",
                schema: "public");

            migrationBuilder.DropTable(
                name: "AiMessages",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ClientAssignments",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ClinicPlatformFees",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DietitianAvailability",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DietitianLanguages",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DishAllergens",
                schema: "public");

            migrationBuilder.DropTable(
                name: "FoodAllergens",
                schema: "public");

            migrationBuilder.DropTable(
                name: "FoodPhotoAnalysisItems",
                schema: "public");

            migrationBuilder.DropTable(
                name: "GoalChanges",
                schema: "public");

            migrationBuilder.DropTable(
                name: "GroceryListItems",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MealChanges",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MealIngredients",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MealOptions",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MedicalConditions",
                schema: "public");

            migrationBuilder.DropTable(
                name: "NotificationPreferences",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Notifications",
                schema: "public");

            migrationBuilder.DropTable(
                name: "PlanEntitlements",
                schema: "public");

            migrationBuilder.DropTable(
                name: "PlanQuestionnaireAnswers",
                schema: "public");

            migrationBuilder.DropTable(
                name: "PlatformSettings",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ProgressMeasurements",
                schema: "public");

            migrationBuilder.DropTable(
                name: "RestaurantSlotOptions",
                schema: "public");

            migrationBuilder.DropTable(
                name: "UserAllergies",
                schema: "public");

            migrationBuilder.DropTable(
                name: "UserCuisines",
                schema: "public");

            migrationBuilder.DropTable(
                name: "UserDietaryPreferences",
                schema: "public");

            migrationBuilder.DropTable(
                name: "UserFavoriteMeals",
                schema: "public");

            migrationBuilder.DropTable(
                name: "UserFoodDislikes",
                schema: "public");

            migrationBuilder.DropTable(
                name: "UserProfiles",
                schema: "public");

            migrationBuilder.DropTable(
                name: "WaterLogs",
                schema: "public");

            migrationBuilder.DropTable(
                name: "WeeklyNutritionReports",
                schema: "public");

            migrationBuilder.DropTable(
                name: "AiConversations",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Payments",
                schema: "public");

            migrationBuilder.DropTable(
                name: "FoodPhotoAnalyses",
                schema: "public");

            migrationBuilder.DropTable(
                name: "GroceryLists",
                schema: "public");

            migrationBuilder.DropTable(
                name: "PlanQuestionnaires",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MealSlots",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Allergens",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Cuisines",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DietaryPreferences",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Foods",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Appointments",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Subscriptions",
                schema: "public");

            migrationBuilder.DropTable(
                name: "FoodLogs",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MediaFiles",
                schema: "public");

            migrationBuilder.DropTable(
                name: "PlanDays",
                schema: "public");

            migrationBuilder.DropTable(
                name: "RestaurantDishes",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Dietitians",
                schema: "public");

            migrationBuilder.DropTable(
                name: "SubscriptionPlans",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Meals",
                schema: "public");

            migrationBuilder.DropTable(
                name: "BodyAssessments",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ProgressRecords",
                schema: "public");

            migrationBuilder.DropTable(
                name: "MealPlans",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Restaurants",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Clinics",
                schema: "public");

            migrationBuilder.DropTable(
                name: "NutritionAssessments",
                schema: "public");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Role",
                schema: "public",
                table: "Users");
        }
    }
}
