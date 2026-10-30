
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Profiles;
using SmartNutrition.Sync;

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
            builder.Services.AddScoped<SyncService>();

            // JWT settings come from the host environment or user secrets.
            // HomeController stays public because no fallback authorization policy is set.
            builder.AddSupabaseJwtAuthentication();
            builder.Services.AddApplicationRoleAuthorization();

            // Sign-up and sign-in call Supabase Auth with the publishable key only.
            builder.AddSupabaseAuthClient();

            // Add services to the container.
            builder.Services.AddControllersWithViews();

            // The Expo web app runs on port 8081 and calls this API in the browser.
            if (builder.Environment.IsDevelopment())
            {
                builder.Services.AddCors(options =>
                {
                    options.AddPolicy("ExpoWeb", policy =>
                        policy.SetIsOriginAllowed(IsLocalExpoWebOrigin)
                            .AllowAnyHeader()
                            .AllowAnyMethod());
                });
            }

            var app = builder.Build();


            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseRouting();
            if (app.Environment.IsDevelopment())
            {
                app.UseCors("ExpoWeb");
            }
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

        private static bool IsLocalExpoWebOrigin(string origin)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Port != 8081)
            {
                return false;
            }

            if (uri.Host is "localhost" or "127.0.0.1")
            {
                return true;
            }

            var parts = uri.Host.Split('.');
            return parts.Length == 4
                && parts[0] == "192"
                && parts[1] == "168"
                && parts.All(part => byte.TryParse(part, out _));
        }
    }
}
