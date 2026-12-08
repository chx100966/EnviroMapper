using EnviroMapper.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Auth;

/// <summary>
/// Creates the first administrator from Seed:AdminEmail / Seed:AdminPassword when the database has
/// no users yet. Does nothing once any user exists, so changing the settings later has no effect.
/// </summary>
public static class AdminSeeder
{
    public static async Task SeedAsync(AppDbContext db, IConfiguration configuration, IPasswordHasher<User> hasher, ILogger logger)
    {
        if (await db.Users.AnyAsync())
        {
            return;
        }

        var email = configuration["Seed:AdminEmail"];
        var password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("No users yet and Seed:AdminEmail / Seed:AdminPassword are not set: nobody can sign in");
            return;
        }

        var admin = new User { Email = email.Trim().ToLowerInvariant(), DisplayName = "Administrator", Role = Roles.Admin };
        admin.PasswordHash = hasher.HashPassword(admin, password);
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        logger.LogInformation("Created the first administrator {Email}", admin.Email);
    }
}
