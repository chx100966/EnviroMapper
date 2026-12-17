using System.Security.Claims;
using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Endpoints;
using EnviroMapper.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Tests;

/// <summary>
/// A test that needs an empty-or-test PostgreSQL database for the app schema, given as
/// TEST_APP_DB_URL (postgresql://...; created and migrated by the test); skipped when it is not set.
/// </summary>
public sealed class AppDbFactAttribute : FactAttribute
{
    public static string? Url => Environment.GetEnvironmentVariable("TEST_APP_DB_URL");

    public AppDbFactAttribute()
    {
        if (string.IsNullOrEmpty(Url))
        {
            Skip = "TEST_APP_DB_URL is not set";
        }
    }
}

/// <summary>Bugs found running the whole system (PRACAINYNI-70).</summary>
// Tests that migrate the shared app test database must not run in parallel.
[Collection("app-db")]
public class IntegrationFixTests
{
    private static async Task<AppDbContext> MigratedAppDbAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionUrls.ToNpgsqlConnectionString(AppDbFactAttribute.Url!))
            .UseSnakeCaseNamingConvention()
            .Options);
        await db.Database.MigrateAsync();
        return db;
    }

    [AppDbFact]
    public async Task Deleting_a_device_resolves_its_active_alerts()
    {
        await using var db = await MigratedAppDbAsync();
        var id = "test-" + Guid.NewGuid().ToString("N")[..12];
        var now = DateTimeOffset.UtcNow;
        db.Devices.Add(new Device { Id = id, Name = "t", Mode = "weather" });
        db.Alerts.Add(new Alert { DeviceId = id, Sensor = "temperature", Source = AlertSource.Threshold, Message = "m", StartedAt = now, LastSeenAt = now });
        await db.SaveChangesAsync();

        var result = await DeviceEndpoints.DeleteAsync(id, db, TimeProvider.System);

        Assert.Equal(StatusCodes.Status204NoContent, (result as IStatusCodeHttpResult)?.StatusCode);
        var alert = await db.Alerts.AsNoTracking().SingleAsync(a => a.DeviceId == id);
        Assert.Equal(AlertStatus.Resolved, alert.Status);
        Assert.NotNull(alert.ResolvedAt);
    }

    [AppDbFact]
    public async Task A_token_of_a_deleted_or_changed_user_is_refused()
    {
        await using var db = await MigratedAppDbAsync();
        var user = new User { Email = $"{Guid.NewGuid():N}@test.local", DisplayName = "t", Role = Roles.Admin };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        ClaimsPrincipal Token(string role) => new(new ClaimsIdentity(
            [new Claim("sub", user.Id.ToString()), new Claim("role", role)], "test"));

        Assert.True(await JwtTokens.IsCurrentAsync(Token(Roles.Admin), db));
        Assert.False(await JwtTokens.IsCurrentAsync(Token(Roles.User), db));

        await db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync();
        Assert.False(await JwtTokens.IsCurrentAsync(Token(Roles.Admin), db));
    }
}
