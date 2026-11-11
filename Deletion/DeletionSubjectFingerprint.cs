using System.Security.Cryptography;
using System.Text;

namespace SmartNutrition.Deletion;

// Hex SHA-256 of the user id. The audit row can drop UserID and still recognize a restored account.
public static class DeletionSubjectFingerprint
{
    public static string For(Guid userId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId.ToString("D"))));
}
