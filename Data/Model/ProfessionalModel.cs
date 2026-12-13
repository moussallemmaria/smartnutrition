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
            entity.HasIndex(appointment => new { appointment.DietitianID, appointment.StartsAt });
            entity.HasIndex(appointment => new { appointment.UserID, appointment.StartsAt });
            entity.HasOne<User>().WithMany().HasForeignKey(appointment => appointment.UserID);
            entity.HasOne<Dietitian>().WithMany().HasForeignKey(appointment => appointment.DietitianID);
            entity.HasOne(appointment => appointment.RescheduledFrom)
                .WithMany()
                .HasForeignKey(appointment => appointment.RescheduledFromAppointmentID);
        });
    }
}
