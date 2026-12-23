
using System.ComponentModel.DataAnnotations;

namespace SmartNutrition.Data
{
    public class User
    {
        // Matches auth.users.id. The foreign key is proposed in
        // Scripts/ProposedSupabaseAuthRlsAndStorage.sql, not in an EF migration.
        [Key]
        public Guid UserID { get; set; }

        public UserProfile? Profile { get; set; }

        [Required]
        [MaxLength(120)]
        public string FullName { get; set; } = string.Empty;

        [Required]
        [MaxLength(254)]
        public string Email { get; set; } = string.Empty;

        [Required]
        [MaxLength(25)]
        public string Role { get; set; } = "User";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // FR-077 account suspension (Scripts/ApplyUserAccountSuspension.sql). Active, or Suspended with the time and
        // the System Administrator responsible; both are cleared on reactivation (history is in AdminAuditLog).
        // Only the trusted backend, acting for a declared Admin, can change these; the role is never changed with them.
        [Required]
        [MaxLength(20)]
        public string AccountStatus { get; set; } = DomainRules.AccountStatuses.Active;

        public DateTime? SuspendedAt { get; set; }

        public Guid? SuspendedByUserID { get; set; }
    }
}
