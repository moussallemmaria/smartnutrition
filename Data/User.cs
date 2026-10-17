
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
    }
}
