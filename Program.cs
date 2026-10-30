
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Profiles;

namespace SmartNutrition
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            if (DatabaseMigrationRunner.IsRequested(args))
            {
                try
                {
                    await DatabaseMigrationRunner.ApplyPendingAsync(builder.Configuration);
                    Console.WriteLine(
                        "Pending migrations applied through "
                        + DatabaseMigrationRunner.TargetMigration
                        + ".");
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine(DatabaseMigrationRunner.DescribeFailure(exception));
                    Environment.ExitCode = 1;
                }

                return;
            }

            // Connect Entity Framework Core to Supabase PostgreSQL
            var connectionString = builder.Configuration
                .GetConnectionString("DefaultConnection");

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "The database connection string 'DefaultConnection' is missing.");
            }

            // Owner connection for postgres. It bypasses row-level security.
            // Setting a custom session variable, or SET ROLE authenticated, does
            // not by itself make auth.uid() trustworthy on this login. Controllers
            // must not use this context to read or write one user's records.
            builder.Services.AddDbContext<ApplicationDbContext>(options =>
                options.UseNpgsql(connectionString));

            // User data goes through ConnectionStrings:UserConnection, a restricted
            // login without BYPASSRLS. Until it is configured, user-data endpoints
            // answer 503. See Docs/implementation/user-scoped-database-access.md.
            builder.Services.AddSingleton<IUserDatabase, NpgsqlUserDatabase>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddScoped<ProfileService>();

            // JWT settings come from the host environment or user secrets.
            // HomeController stays public because no fallback authorization policy is set.
            builder.AddSupabaseJwtAuthentication();
            builder.Services.AddApplicationRoleAuthorization();

            // Sign-up and sign-in call Supabase Auth with the publishable key only.
            builder.AddSupabaseAuthClient();

            // Add services to the container.
            builder.Services.AddControllersWithViews();

            var app = builder.Build();


            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseRouting();
            app.UseRateLimiter();

            app.UseAuthentication();
            app.UseAuthorization();

            app.MapStaticAssets();
            app.MapControllers();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}")
                .WithStaticAssets();

            app.Run();
        }
    }
}
