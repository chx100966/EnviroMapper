using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder api)
    {
        var users = api.MapGroup("/users").WithTags("Users").RequireAuthorization(Policies.Admin);

        users.MapGet("/", async (AppDbContext db) =>
            (await db.Users.OrderBy(u => u.Email).ToListAsync()).Select(UserDto.From));

        users.MapPost("/", async (CreateUserRequest request, AppDbContext db, IPasswordHasher<User> hasher) =>
        {
            var errors = new Dictionary<string, string[]>();
            var email = (request.Email ?? "").Trim().ToLowerInvariant();
            if (!email.Contains('@') || email.Length > 256)
            {
                errors["email"] = ["Podaj poprawny adres e-mail."];
            }
            if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Length > 128)
            {
                errors["displayName"] = ["Podaj nazwę (do 128 znaków)."];
            }
            if ((request.Password ?? "").Length < AuthEndpoints.MinPasswordLength)
            {
                errors["password"] = [$"Hasło musi mieć co najmniej {AuthEndpoints.MinPasswordLength} znaków."];
            }
            if (!Roles.All.Contains(request.Role))
            {
                errors["role"] = [$"Rola: {string.Join(" lub ", Roles.All)}."];
            }
            if (errors.Count == 0 && await db.Users.AnyAsync(u => u.Email == email))
            {
                errors["email"] = ["Użytkownik z tym adresem już istnieje."];
            }
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var user = new User { Email = email, DisplayName = request.DisplayName.Trim(), Role = request.Role };
            user.PasswordHash = hasher.HashPassword(user, request.Password!);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return Results.Created($"/api/users/{user.Id}", UserDto.From(user));
        });

        users.MapDelete("/{id:guid}", async (Guid id, HttpContext http, AppDbContext db) =>
        {
            if (id == http.User.UserId())
            {
                return Results.Problem("Nie możesz usunąć własnego konta.", statusCode: StatusCodes.Status409Conflict);
            }
            var deleted = await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync();
            return deleted > 0 ? Results.NoContent() : Results.NotFound();
        });
    }
}
