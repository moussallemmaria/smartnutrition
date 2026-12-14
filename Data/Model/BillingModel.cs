using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

internal static class BillingModel
{
    private static readonly (string Feature, string FreeMode, int? FreeLimit, string PremiumMode, int? PremiumLimit)[] FeatureSeed =
    [
        (DomainRules.Features.NutritionAssessment, DomainRules.AccessModes.Included, null, DomainRules.AccessModes.Included, null),
        (DomainRules.Features.BasicMealPlan, DomainRules.AccessModes.Included, null, DomainRules.AccessModes.Included, null),
        (DomainRules.Features.DailyMealSwap, DomainRules.AccessModes.Limited, 1, DomainRules.AccessModes.Included, null),
        (DomainRules.Features.MultipleMealSwaps, DomainRules.AccessModes.Unavailable, null, DomainRules.AccessModes.Included, null),
        (DomainRules.Features.MultiDayPlanEditing, DomainRules.AccessModes.Unavailable, null, DomainRules.AccessModes.Included, null),
        // FR-023 / FR-024: Free monthly caps (calendar month). Premium stays Included/unlimited.
        (DomainRules.Features.AiAssistant, DomainRules.AccessModes.Limited, 5, DomainRules.AccessModes.Included, null),
        (DomainRules.Features.FoodPhotoAnalysis, DomainRules.AccessModes.Limited, 3, DomainRules.AccessModes.Included, null),
        (DomainRules.Features.AdaptiveMealPlan, DomainRules.AccessModes.Basic, null, DomainRules.AccessModes.Advanced, null),
        (DomainRules.Features.GroceryList, DomainRules.AccessModes.Basic, null, DomainRules.AccessModes.Optimized, null),
        (DomainRules.Features.RestaurantRecommendations, DomainRules.AccessModes.Limited, null, DomainRules.AccessModes.Advanced, null),
        (DomainRules.Features.BudgetOptimization, DomainRules.AccessModes.Basic, null, DomainRules.AccessModes.Advanced, null),
        (DomainRules.Features.ProgressAnalytics, DomainRules.AccessModes.Basic, null, DomainRules.AccessModes.Detailed, null),
        (DomainRules.Features.WeeklyNutritionReport, DomainRules.AccessModes.Unavailable, null, DomainRules.AccessModes.Included, null)
    ];

    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SubscriptionPlan>(entity =>
        {
            entity.ToTable("SubscriptionPlans", "public");
            entity.HasKey(plan => plan.SubscriptionPlanID);
            entity.Property(plan => plan.SubscriptionPlanID).ValueGeneratedNever();
            entity.Property(plan => plan.Code).HasMaxLength(20).IsRequired();
            entity.Property(plan => plan.Name).HasMaxLength(80).IsRequired();
            entity.HasIndex(plan => plan.Code).IsUnique();
            entity.HasData(
                new SubscriptionPlan
                {
                    SubscriptionPlanID = DomainRules.Plans.Free,
                    Code = "Free",
                    Name = "Free"
                },
                new SubscriptionPlan
                {
                    SubscriptionPlanID = DomainRules.Plans.Premium,
                    Code = "Premium",
                    Name = "Premium"
                });
        });

        modelBuilder.Entity<PlanEntitlement>(entity =>
        {
            entity.ToTable("PlanEntitlements", "public");
            entity.HasKey(entitlement => entitlement.EntitlementID);
            entity.Property(entitlement => entitlement.EntitlementID).ValueGeneratedNever();
            entity.Property(entitlement => entitlement.FeatureCode).HasMaxLength(60).IsRequired();
            entity.Property(entitlement => entitlement.AccessMode).HasMaxLength(20).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanEntitlements_Feature",
                CheckSql.In("FeatureCode", DomainRules.Features.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanEntitlements_Access",
                CheckSql.In("AccessMode", DomainRules.AccessModes.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PlanEntitlements_Limit",
                "\"UsageLimit\" IS NULL OR \"UsageLimit\" >= 0"));
            entity.HasIndex(entitlement => new { entitlement.SubscriptionPlanID, entitlement.FeatureCode })
                .IsUnique();
            entity.HasOne<SubscriptionPlan>().WithMany()
                .HasForeignKey(entitlement => entitlement.SubscriptionPlanID);
            entity.HasData(CreateEntitlements());
        });

        modelBuilder.Entity<FeatureUsageEvent>(entity =>
        {
            entity.ToTable("FeatureUsageEvents", "public");
            entity.HasKey(usage => usage.UsageEventID);
            entity.Property(usage => usage.UsageEventID).ValueGeneratedNever();
            entity.Property(usage => usage.FeatureCode).HasMaxLength(60).IsRequired();
            entity.Property(usage => usage.UsedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FeatureUsageEvents_Feature",
                CheckSql.In("FeatureCode", DomainRules.UsageTrackedFeatures.All)));
            entity.HasIndex(usage => new { usage.UserID, usage.FeatureCode, usage.UsedAt });
            entity.HasOne<User>().WithMany().HasForeignKey(usage => usage.UserID);
        });

        modelBuilder.Entity<Subscription>(entity =>
        {
            entity.ToTable("Subscriptions", "public");
            entity.HasKey(subscription => subscription.SubscriptionID);
            entity.Property(subscription => subscription.SubscriptionID).ValueGeneratedNever();
            entity.Property(subscription => subscription.Status).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Subscriptions_Status",
                CheckSql.In("Status", DomainRules.SubscriptionStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint("CK_Subscriptions_Dates", "\"StartDate\" <= \"EndDate\""));
            entity.HasIndex(subscription => subscription.UserID)
                .IsUnique()
                .HasFilter("\"Status\" = 'Active'")
                .HasDatabaseName("IX_Subscriptions_OneActive");
            entity.HasOne<User>().WithMany().HasForeignKey(subscription => subscription.UserID);
            entity.HasOne<SubscriptionPlan>().WithMany()
                .HasForeignKey(subscription => subscription.SubscriptionPlanID);
        });

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.ToTable("Payments", "public");
            entity.HasKey(payment => payment.PaymentID);
            entity.Property(payment => payment.PaymentID).ValueGeneratedNever();
            entity.Property(payment => payment.Amount).HasPrecision(10, 2);
            entity.Property(payment => payment.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
            entity.Property(payment => payment.Method).HasMaxLength(20).IsRequired();
            entity.Property(payment => payment.Purpose).HasMaxLength(40).IsRequired();
            entity.Property(payment => payment.Provider).HasMaxLength(30);
            entity.Property(payment => payment.ProviderReference).HasMaxLength(160);
            entity.Property(payment => payment.Status).HasMaxLength(25).IsRequired();
            entity.Property(payment => payment.CreatedAt).IsRequired();
            // FR-069 payment attempts (Scripts/ApplyPaymentAttempts.sql). Nullable, or zero, so
            // existing rows keep their values.
            entity.Property(payment => payment.StatusReason).HasMaxLength(40);
            entity.Property(payment => payment.ReversalReference).HasMaxLength(160);
            entity.Property(payment => payment.ReversalAttempts).HasDefaultValue(0);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Payments_StatusReason",
                CheckSql.In("StatusReason", DomainRules.PaymentStatusReasons.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Payments_ReversalAttempts",
                CheckSql.NonNegative("ReversalAttempts")));
            // FR-069 record loss (Scripts/ApplyPaymentRecordLost.sql): only an unresolved or reversed
            // late/duplicate payment can carry it.
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Payments_RecordLostAt",
                "\"RecordLostAt\" IS NULL OR \"Status\" IN ('RefundPending', 'Reversed')"));
            // BR-058: a provider reference is never used twice.
            entity.HasIndex(payment => new { payment.Provider, payment.ProviderReference })
                .IsUnique()
                .HasFilter("\"Provider\" IS NOT NULL AND \"ProviderReference\" IS NOT NULL")
                .HasDatabaseName("UX_Payments_ProviderReference");
            entity.ToTable(table => table.HasCheckConstraint("CK_Payments_Amount", CheckSql.Positive("Amount")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Payments_CurrencyCode",
                CheckSql.CurrencyCode("Currency")));
            entity.ToTable(table => table.HasCheckConstraint("CK_Payments_Method", CheckSql.In("Method", DomainRules.PaymentMethods.All)));
            entity.ToTable(table => table.HasCheckConstraint("CK_Payments_Purpose", CheckSql.In("Purpose", DomainRules.PaymentPurposes.All)));
            entity.ToTable(table => table.HasCheckConstraint("CK_Payments_Status", CheckSql.In("Status", DomainRules.PaymentStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Payments_PurposeTarget",
                """
                ("Purpose" = 'AppointmentDeposit' AND "AppointmentID" IS NOT NULL AND "SubscriptionID" IS NULL AND "ClinicID" IS NULL)
                OR ("Purpose" = 'Subscription' AND "SubscriptionID" IS NOT NULL AND "AppointmentID" IS NULL AND "ClinicID" IS NULL)
                OR ("Purpose" = 'ClinicPlatformFee' AND "ClinicID" IS NOT NULL AND "AppointmentID" IS NULL AND "SubscriptionID" IS NULL)
                """));
            entity.HasIndex(payment => new { payment.UserID, payment.CreatedAt });
            entity.HasIndex(payment => payment.AppointmentID)
                .HasDatabaseName("IX_Payments_AppointmentID");
            entity.HasIndex(payment => payment.AppointmentID)
                .IsUnique()
                .HasFilter("\"Purpose\" = 'AppointmentDeposit' AND \"Status\" = 'Succeeded'")
                .HasDatabaseName("UX_Payments_OneSucceededDeposit");
            // FR-069 (BR-058): at most one Pending deposit attempt per appointment. A named index, so
            // it does not replace the unnamed AppointmentID index above.
            entity.HasIndex(payment => payment.AppointmentID, "UX_Payments_OnePendingDepositAttempt")
                .IsUnique()
                .HasFilter("\"Purpose\" = 'AppointmentDeposit' AND \"Status\" = 'Pending'");
            entity.HasOne<User>().WithMany().HasForeignKey(payment => payment.UserID);
            entity.HasOne<Appointment>().WithMany().HasForeignKey(payment => payment.AppointmentID);
            entity.HasOne<Subscription>().WithMany().HasForeignKey(payment => payment.SubscriptionID);
            entity.HasOne<Clinic>().WithMany().HasForeignKey(payment => payment.ClinicID);
        });

        // FR-069 (BR-058): accepted provider callbacks, so a replay is ignored. Trusted backend only:
        // RLS is enabled with no policies and client grants are revoked in Scripts/ApplyPaymentAttempts.sql.
        modelBuilder.Entity<PaymentCallbackEvent>(entity =>
        {
            entity.ToTable("PaymentCallbackEvents", "public");
            entity.HasKey(item => item.CallbackEventID);
            entity.Property(item => item.CallbackEventID).ValueGeneratedNever();
            entity.Property(item => item.Provider).HasMaxLength(30).IsRequired();
            entity.Property(item => item.ProviderEventID).HasMaxLength(160).IsRequired();
            entity.Property(item => item.Outcome).HasMaxLength(20).IsRequired();
            entity.Property(item => item.ReceivedAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PaymentCallbackEvents_Outcome",
                CheckSql.In("Outcome", DomainRules.PaymentCallbackOutcomes.All)));
            entity.HasIndex(item => new { item.Provider, item.ProviderEventID })
                .IsUnique()
                .HasDatabaseName("UX_PaymentCallbackEvents_ProviderEvent");
            entity.HasIndex(item => item.PaymentID)
                .HasDatabaseName("IX_PaymentCallbackEvents_PaymentID");
            // FR-004: deleting a user's payment rows must not be blocked by the callback log.
            entity.HasOne<Payment>().WithMany().HasForeignKey(item => item.PaymentID)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PaymentConfirmationEmail>(entity =>
        {
            // FR-070: at most one confirmation email per payment (the key is the payment).
            entity.ToTable("PaymentConfirmationEmails", "public");
            entity.HasKey(item => item.PaymentID);
            entity.Property(item => item.PaymentID).ValueGeneratedNever();
            entity.Property(item => item.Status).HasMaxLength(10).IsRequired();
            entity.Property(item => item.CreatedAt).IsRequired();
            entity.Property(item => item.LastAttemptAt).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PaymentConfirmationEmails_Status",
                CheckSql.In("Status", DomainRules.PaymentConfirmationEmailStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_PaymentConfirmationEmails_Attempts", "\"Attempts\" >= 0"));
            // FR-004: deleting a payment row removes its email marker with it.
            entity.HasOne<Payment>().WithOne().HasForeignKey<PaymentConfirmationEmail>(item => item.PaymentID)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ClinicPlatformFee>(entity =>
        {
            entity.ToTable("ClinicPlatformFees", "public");
            entity.HasKey(fee => fee.FeeID);
            entity.Property(fee => fee.FeeID).ValueGeneratedNever();
            entity.Property(fee => fee.Amount).HasPrecision(10, 2);
            entity.Property(fee => fee.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
            entity.Property(fee => fee.Status).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_ClinicPlatformFees_Amount", CheckSql.Positive("Amount")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ClinicPlatformFees_CurrencyCode",
                CheckSql.CurrencyCode("Currency")));
            entity.ToTable(table => table.HasCheckConstraint("CK_ClinicPlatformFees_Dates", "\"PeriodStart\" <= \"PeriodEnd\""));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ClinicPlatformFees_Status",
                CheckSql.In("Status", DomainRules.ClinicFeeStatuses.All)));
            entity.HasIndex(fee => new { fee.ClinicID, fee.PeriodStart }).IsUnique();
            entity.HasOne<Clinic>().WithMany().HasForeignKey(fee => fee.ClinicID);
            entity.HasOne<Payment>().WithMany().HasForeignKey(fee => fee.PaymentID);
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.ToTable("Notifications", "public");
            entity.HasKey(notification => notification.NotificationID);
            entity.Property(notification => notification.NotificationID).ValueGeneratedNever();
            entity.Property(notification => notification.Message).IsRequired();
            entity.Property(notification => notification.NotificationType).HasMaxLength(40).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Notifications_Type",
                CheckSql.In("NotificationType", DomainRules.NotificationTypes.All)));
            entity.HasIndex(notification => new { notification.UserID, notification.ScheduledAt });
            entity.HasOne<User>().WithMany().HasForeignKey(notification => notification.UserID);
        });

        modelBuilder.Entity<NotificationPreference>(entity =>
        {
            entity.ToTable("NotificationPreferences", "public");
            entity.HasKey(preference => new { preference.UserID, preference.NotificationType });
            entity.Property(preference => preference.NotificationType).HasMaxLength(40);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_NotificationPreferences_Type",
                CheckSql.In("NotificationType", DomainRules.NotificationTypes.All)));
            entity.HasOne<User>().WithMany().HasForeignKey(preference => preference.UserID);
        });
    }

    private static PlanEntitlement[] CreateEntitlements()
    {
        var rows = new PlanEntitlement[FeatureSeed.Length * 2];
        for (var index = 0; index < FeatureSeed.Length; index++)
        {
            var feature = FeatureSeed[index];
            var number = index + 1;
            rows[index] = new PlanEntitlement
            {
                EntitlementID = Guid.Parse($"f0000001-0000-4000-8000-{number:000000000000}"),
                SubscriptionPlanID = DomainRules.Plans.Free,
                FeatureCode = feature.Feature,
                AccessMode = feature.FreeMode,
                UsageLimit = feature.FreeLimit
            };
            rows[FeatureSeed.Length + index] = new PlanEntitlement
            {
                EntitlementID = Guid.Parse($"f0000002-0000-4000-8000-{number:000000000000}"),
                SubscriptionPlanID = DomainRules.Plans.Premium,
                FeatureCode = feature.Feature,
                AccessMode = feature.PremiumMode,
                UsageLimit = feature.PremiumLimit
            };
        }

        return rows;
    }
}
