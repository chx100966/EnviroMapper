using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public static class AuthEndpoints
{
    public const int MinPasswordLength = 8;

    public static void MapAuthEndpoints(this IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        auth.MapPost("/login", async (LoginRequest request, AppDbContext db, IPasswordHasher<User> hasher, JwtTokens tokens) =>
        {
            var email = (request.Email ?? "").Trim().ToLowerInvariant();
            var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email);
            if (user is null)
            {
                return Results.Problem("Nieprawidłowy e-mail lub hasło.", statusCode: StatusCodes.Status401Unauthorized);
            }

            var check = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password ?? "");
            if (check == PasswordVerificationResult.Failed)
            {
                return Results.Problem("Nieprawidłowy e-mail lub hasło.", statusCode: StatusCodes.Status401Unauthorized);
            }
            if (check == PasswordVerificationResult.SuccessRehashNeeded)
            {
                user.PasswordHash = hasher.HashPassword(user, request.Password!);
                await db.SaveChangesAsync();
            }

            var (token, expiresAt) = tokens.Issue(user);
            return Results.Ok(new LoginResponse(token, expiresAt, UserDto.From(user)));
        }).AllowAnonymous();

        auth.MapGet("/me", async (HttpContext http, AppDbContext db) =>
            await db.Users.FindAsync(http.User.UserId()) is { } user ? Results.Ok(UserDto.From(user)) : Results.Unauthorized());

        auth.MapPost("/password", async (ChangePasswordRequest request, HttpContext http, AppDbContext db, IPasswordHasher<User> hasher) =>
        {
            var user = await db.Users.FindAsync(http.User.UserId());
            if (user is null)
            {
                return Results.Unauthorized();
            }
            if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword ?? "") == PasswordVerificationResult.Failed)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["currentPassword"] = ["Nieprawidłowe obecne hasło."] });
            }
            if ((request.NewPassword ?? "").Length < MinPasswordLength)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = [$"Hasło musi mieć co najmniej {MinPasswordLength} znaków."] });
            }
            user.PasswordHash = hasher.HashPassword(user, request.NewPassword!);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // Own alert e-mails on or off.
        auth.MapPut("/notifications", async (NotificationSettings request, HttpContext http, AppDbContext db) =>
        {
            var user = await db.Users.FindAsync(http.User.UserId());
            if (user is null)
            {
                return Results.Unauthorized();
            }
            user.NotifyByEmail = request.NotifyByEmail;
            await db.SaveChangesAsync();
            return Results.Ok(UserDto.From(user));
        });
    }
}
