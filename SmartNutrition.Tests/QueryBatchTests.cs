using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>NFR-002: <see cref="QueryBatch"/> without a database. PostgreSQL is covered by the opt-in session batch tests.</summary>
public class QueryBatchTests
{
    [Fact]
    public async Task Other_providers_give_each_query_its_own_rows()
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var (own, other) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var (user, amount) in new[] { (own, 500), (own, 250), (other, 900) })
        {
            db.WaterLogs.Add(new WaterLog { WaterLogID = Guid.NewGuid(), UserID = user, AmountMl = amount });
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var batch = new QueryBatch(db);
        var rows = batch.Add(db.WaterLogs.AsNoTracking().Where(item => item.UserID == own).OrderBy(item => item.AmountMl));
        var none = batch.Add(db.ActivityLogs.AsNoTracking());
        var amounts = batch.Add(db.WaterLogs.Where(item => item.UserID == other).Select(item => item.AmountMl), row => row.GetInt32(0));

        Assert.Throws<InvalidOperationException>(() => rows.Rows);
        await batch.ExecuteAsync(default);

        Assert.Equal([250, 500], rows.Rows.Select(item => item.AmountMl));
        Assert.Empty(none.Rows);
        Assert.Equal([900], amounts.Rows);
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
