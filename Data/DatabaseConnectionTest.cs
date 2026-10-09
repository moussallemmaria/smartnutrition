
using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data
{
    public static class DatabaseConnectionTest
    {
        public static async Task<bool> TestAsync(
            ApplicationDbContext dbContext)
        {
            return await dbContext.Database.CanConnectAsync();
        }
    }
}
