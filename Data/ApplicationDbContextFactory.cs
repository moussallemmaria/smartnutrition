using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Design;

namespace SmartNutrition.Data
{
    public class ApplicationDbContextFactory
        : IDesignTimeDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext(string[] args)
        {
            // Used only by the EF tools. This method does not read appsettings,
            // user secrets, or environment variables, so it cannot pick up a
            // hosted database. PostgreSQL 14 is Npgsql's built-in design-time
            // default and avoids querying a server for its version.
            var optionsBuilder =
                new DbContextOptionsBuilder<ApplicationDbContext>();

            optionsBuilder.UseNpgsql(
                "Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline",
                npgsql => npgsql.SetPostgresVersion(14, 0));
            optionsBuilder.AddInterceptors(new DesignTimeNoConnectionInterceptor());

            return new ApplicationDbContext(optionsBuilder.Options);
        }
    }

    // RelationalConnection calls this before DbConnection.Open. Throwing here
    // stops the socket from being created.
    internal sealed class DesignTimeNoConnectionInterceptor : DbConnectionInterceptor
    {
        private const string Message =
            "Design-time EF Core operations are not allowed to open a database connection.";

        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result)
        {
            throw new InvalidOperationException(Message);
        }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException(Message);
        }
    }
}
