using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

internal static class ProfessionalModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Clinic>(entity =>
        {
            entity.ToTable("Clinics", "public");
            entity.HasKey(clinic => clinic.ClinicID);
            entity.Property(clinic => clinic.ClinicID).ValueGeneratedNever();
            entity.Property(clinic => clinic.ClinicName).HasMaxLength(160).IsRequired();
            entity.HasIndex(clinic => clinic.ManagerUserID);
            entity.HasOne<User>().WithMany().HasForeignKey(clinic => clinic.ManagerUserID);
            // FR-075: the database sets it (trigger clinics_protect_billing_start); EF never sends it on insert.
            entity.Property(clinic => clinic.BillingStartMonth)
                .HasDefaultValueSql("(date_trunc('month', now() AT TIME ZONE 'Asia/Beirut') + interval '1 month')::date");
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Clinics_BillingStartMonth",
                "\"BillingStartMonth\" = date_trunc('month', \"BillingStartMonth\")::date"));
        });

        modelBuilder.Entity<Dietitian>(entity =>
        {
            entity.ToTable("Dietitians", "public");
            entity.HasKey(dietitian => dietitian.DietitianID);
            entity.Property(dietitian => dietitian.DietitianID).ValueGeneratedNever();
            entity.Property(dietitian => dietitian.Specialization).HasMaxLength(120);
            entity.Property(dietitian => dietitian.VerificationStatus).HasMaxLength(25).IsRequired();
            entity.Property(dietitian => dietitian.ConsultationPrice).HasPrecision(10, 2);
            entity.Property(dietitian => dietitian.ConsultationCurrency).HasMaxLength(3).IsFixedLength();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Dietitians_Verification",
                CheckSql.In("VerificationStatus", DomainRules.VerificationStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Dietitians_Price",
                CheckSql.NullOrNonNegative("ConsultationPrice")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Dietitians_PriceCurrency",
                CheckSql.BothNullOrBothPresent("ConsultationPrice", "ConsultationCurrency")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Dietitians_CurrencyCode",
                CheckSql.NullOrCurrencyCode("ConsultationCurrency")));
            entity.HasIndex(dietitian => dietitian.VerificationStatus);
            entity.HasOne<User>().WithOne().HasForeignKey<Dietitian>(dietitian => dietitian.DietitianID);
            entity.HasOne<Clinic>().WithMany().HasForeignKey(dietitian => dietitian.ClinicID);
        });

        modelBuilder.Entity<DietitianLanguage>(entity =>
        {
            entity.ToTable("DietitianLanguages", "public");
            entity.HasKey(language => new { language.DietitianID, language.LanguageName });
            entity.Property(language => language.LanguageName).HasMaxLength(40);
            entity.HasOne<Dietitian>().WithMany().HasForeignKey(language => language.DietitianID);
        });

        modelBuilder.Entity<DietitianAvailability>(entity =>
        {
            entity.ToTable("DietitianAvailability", "public");
            entity.HasKey(window => window.AvailabilityID);
            entity.Property(window => window.AvailabilityID).ValueGeneratedNever();
            entity.Property(window => window.Mode).HasMaxLength(20).IsRequired();
            entity.Property(window => window.Status).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("CK_DietitianAvailability_Time", "\"StartsAt\" < \"EndsAt\""));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianAvailability_Mode",
                CheckSql.In("Mode", DomainRules.AvailabilityModes.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianAvailability_Status",
                CheckSql.In("Status", DomainRules.AvailabilityStatuses.All)));
            entity.HasIndex(window => new { window.DietitianID, window.StartsAt });
            entity.HasOne<Dietitian>().WithMany().HasForeignKey(window => window.DietitianID);
        });

        modelBuilder.Entity<ClientAssignment>(entity =>
        {
            entity.ToTable("ClientAssignments", "public");
            entity.HasKey(assignment => new { assignment.DietitianID, assignment.UserID });
            entity.Property(assignment => assignment.AssignedAt).IsRequired();
            entity.Property(assignment => assignment.Status).HasMaxLength(25).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ClientAssignments_Status",
                CheckSql.In("Status", DomainRules.AssignmentStatuses.All)));
            entity.HasOne<Dietitian>().WithMany().HasForeignKey(assignment => assignment.DietitianID);
            entity.HasOne<User>().WithMany().HasForeignKey(assignment => assignment.UserID);
        });

        modelBuilder.Entity<Appointment>(entity =>
        {
            entity.ToTable("Appointments", "public");
            entity.HasKey(appointment => appointment.AppointmentID);
            entity.Property(appointment => appointment.AppointmentID).ValueGeneratedNever();
            entity.Property(appointment => appointment.Mode).HasMaxLength(20).IsRequired();
            entity.Property(appointment => appointment.Status).HasMaxLength(25).IsRequired();
            entity.Property(appointment => appointment.ConsultationPriceSnapshot).HasPrecision(10, 2);
            entity.Property(appointment => appointment.ConsultationCurrency)
                .HasMaxLength(3)
                .IsFixedLength()
                .IsRequired();
            entity.Property(appointment => appointment.RequiredDepositAmount)
                .HasPrecision(10, 2)
                .HasComputedColumnSql(
                    "ROUND(\"ConsultationPriceSnapshot\" * 0.5, 2)",
                    stored: true);
            // FR-068: nullable (rows created before FR-068 stay NULL); the trigger in
            // Scripts/ApplyAppointmentHoldTimestamp.sql overwrites it with clock_timestamp() on insert.
            entity.Property(appointment => appointment.CreatedAt)
                .HasDefaultValueSql("clock_timestamp()");
            entity.ToTable(table => table.HasCheckConstraint("CK_Appointments_Time", "\"StartsAt\" < \"EndsAt\""));
            entity.ToTable(table => table.HasCheckConstraint("CK_Appointments_Mode", CheckSql.In("Mode", DomainRules.AppointmentModes.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Appointments_Status",
                CheckSql.In("Status", DomainRules.AppointmentStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Appointments_Price",
                CheckSql.NonNegative("ConsultationPriceSnapshot")));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Appointments_CurrencyCode",
                CheckSql.CurrencyCode("ConsultationCurrency")));
            // FR-073: clinic ownership recorded at creation. The constant default covers existing rows
            // (Unresolved, no clinic); the trigger in Scripts/ApplyAppointmentClinicOwnership.sql sets
            // both values on every insert and makes them immutable.
            entity.Property(appointment => appointment.ClinicAttribution)
                .HasMaxLength(20)
                .IsRequired()
                .HasDefaultValue(DomainRules.ClinicAttributions.Unresolved);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Appointments_ClinicAttribution",
                CheckSql.In("ClinicAttribution", DomainRules.ClinicAttributions.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Appointments_ClinicAttributionClinic",
                "(\"ClinicAttribution\" = 'Booking' AND \"ClinicID\" IS NOT NULL) OR (\"ClinicAttribution\" IN ('Independent', 'Unresolved') AND \"ClinicID\" IS NULL)"));
            entity.HasIndex(appointment => new { appointment.ClinicID, appointment.StartsAt })
                .HasFilter("\"ClinicID\" IS NOT NULL");
            entity.HasOne<Clinic>().WithMany().HasForeignKey(appointment => appointment.ClinicID);
            entity.HasIndex(appointment => new { appointment.DietitianID, appointment.StartsAt });
            entity.HasIndex(appointment => new { appointment.UserID, appointment.StartsAt });
            entity.HasOne<User>().WithMany().HasForeignKey(appointment => appointment.UserID);
            entity.HasOne<Dietitian>().WithMany().HasForeignKey(appointment => appointment.DietitianID);
            entity.HasOne(appointment => appointment.RescheduledFrom)
                .WithMany()
                .HasForeignKey(appointment => appointment.RescheduledFromAppointmentID);
        });

        // FR-076: dietitian applications (see Scripts/ApplyDietitianApplications.sql for the triggers and grants).
        // No foreign key to Users for the applicant: the applicant has no Users row before approval. The database
        // has FK_DietitianApplications_auth_users (ApplicantUserID -> auth.users), outside EF like FK_Users_auth_users_id.
        modelBuilder.Entity<DietitianApplication>(entity =>
        {
            entity.ToTable("DietitianApplications", "public");
            entity.HasKey(application => application.ApplicationID);
            entity.Property(application => application.ApplicationID).ValueGeneratedNever();
            entity.Property(application => application.FullName).HasMaxLength(120).IsRequired();
            entity.Property(application => application.Email).HasMaxLength(254).IsRequired();
            entity.Property(application => application.Specialization).HasMaxLength(120).IsRequired();
            entity.Property(application => application.Languages).HasMaxLength(300).IsRequired();
            entity.Property(application => application.ProfessionalDescription).HasMaxLength(1000);
            entity.Property(application => application.Status).HasMaxLength(20).IsRequired();
            entity.Property(application => application.RejectionReason).HasMaxLength(500);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianApplications_Status",
                CheckSql.In("Status", DomainRules.DietitianApplicationStatuses.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianApplications_Modes",
                "\"OffersOnline\" OR \"OffersInPerson\""));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianApplications_Review",
                "(\"Status\" = 'Pending' AND \"ReviewedByUserID\" IS NULL AND \"ReviewedAt\" IS NULL AND \"RejectionReason\" IS NULL)"
                + " OR (\"Status\" = 'Approved' AND \"ReviewedByUserID\" IS NOT NULL AND \"ReviewedAt\" IS NOT NULL AND \"RejectionReason\" IS NULL)"
                + " OR (\"Status\" = 'Rejected' AND \"ReviewedByUserID\" IS NOT NULL AND \"ReviewedAt\" IS NOT NULL AND \"RejectionReason\" IS NOT NULL)"));
            entity.HasIndex(application => application.ApplicantUserID, "UX_DietitianApplications_OnePendingPerApplicant")
                .IsUnique()
                .HasFilter("\"Status\" = 'Pending'");
            entity.HasIndex(application => application.ApplicantUserID, "UX_DietitianApplications_OneApprovedPerApplicant")
                .IsUnique()
                .HasFilter("\"Status\" = 'Approved'");
            entity.HasIndex(application => new { application.Status, application.SubmittedAt });
            entity.HasOne<User>().WithMany().HasForeignKey(application => application.ReviewedByUserID)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // FR-073: append-only membership history (written by the database trigger only).
        modelBuilder.Entity<DietitianClinicChange>(entity =>
        {
            entity.ToTable("DietitianClinicChanges", "public");
            entity.HasKey(change => change.ChangeID);
            entity.Property(change => change.ChangeID).HasDefaultValueSql("gen_random_uuid()");
            entity.Property(change => change.ChangedAt).HasDefaultValueSql("clock_timestamp()");
            entity.Property(change => change.Source).HasMaxLength(20).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianClinicChanges_Source",
                CheckSql.In("Source", DomainRules.ClinicChangeSources.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianClinicChanges_Shape",
                "(\"Source\" = 'ClinicAdmin' AND \"ChangedByUserID\" IS NOT NULL AND \"PreviousClinicID\" IS DISTINCT FROM \"NewClinicID\") OR (\"Source\" = 'Baseline' AND \"ChangedByUserID\" IS NULL AND \"PreviousClinicID\" IS NULL AND \"NewClinicID\" IS NOT NULL)"));
            entity.HasIndex(change => new { change.DietitianID, change.ChangedAt });
            entity.HasIndex(change => change.PreviousClinicID);
            entity.HasIndex(change => change.NewClinicID);
            entity.HasOne<Dietitian>().WithMany().HasForeignKey(change => change.DietitianID);
            entity.HasOne<Clinic>().WithMany().HasForeignKey(change => change.PreviousClinicID);
            entity.HasOne<Clinic>().WithMany().HasForeignKey(change => change.NewClinicID);
            entity.HasOne<User>().WithMany().HasForeignKey(change => change.ChangedByUserID);
        });

        // FR-073: append-only availability audit (written by the database trigger only). AvailabilityID has
        // no foreign key so the history outlives a window that is ever hard-deleted.
        modelBuilder.Entity<DietitianAvailabilityChange>(entity =>
        {
            entity.ToTable("DietitianAvailabilityChanges", "public");
            entity.HasKey(change => change.ChangeID);
            entity.Property(change => change.ChangeID).HasDefaultValueSql("gen_random_uuid()");
            entity.Property(change => change.ChangedAt).HasDefaultValueSql("clock_timestamp()");
            entity.Property(change => change.Action).HasMaxLength(20).IsRequired();
            entity.Property(change => change.ActorType).HasMaxLength(20).IsRequired();
            entity.Property(change => change.PreviousMode).HasMaxLength(20);
            entity.Property(change => change.PreviousStatus).HasMaxLength(25);
            entity.Property(change => change.NewMode).HasMaxLength(20);
            entity.Property(change => change.NewStatus).HasMaxLength(25);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianAvailabilityChanges_Action",
                CheckSql.In("Action", DomainRules.AvailabilityChangeActions.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianAvailabilityChanges_ActorType",
                CheckSql.In("ActorType", DomainRules.AvailabilityChangeActors.All)));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_DietitianAvailabilityChanges_Actor",
                "(\"ActorType\" IN ('Dietitian', 'ClinicAdmin', 'Admin') AND \"ActorUserID\" IS NOT NULL) OR (\"ActorType\" IN ('Backend', 'Database') AND \"ActorUserID\" IS NULL)"));
            entity.HasIndex(change => new { change.AvailabilityID, change.ChangedAt });
            entity.HasIndex(change => new { change.DietitianID, change.ChangedAt });
            entity.HasOne<Dietitian>().WithMany().HasForeignKey(change => change.DietitianID);
            entity.HasOne<User>().WithMany().HasForeignKey(change => change.ActorUserID);
        });
    }
}
