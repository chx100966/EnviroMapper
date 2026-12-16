using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using EnviroMapper.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace EnviroMapper.Api.Auth;

public sealed class JwtOptions
{
    public const string Issuer = "enviromapper";
    public const string Audience = "enviromapper";

    /// <summary>Jwt__SecretKey: HMAC-SHA256 signing key, at least 32 characters (SSM api/jwt-signing-key).</summary>
    public string SecretKey { get; set; } = "";
    public int LifetimeHours { get; set; } = 8;

    public SymmetricSecurityKey SigningKey()
    {
        if (Encoding.UTF8.GetByteCount(SecretKey) < 32)
        {
            throw new InvalidOperationException("Jwt:SecretKey must be set and at least 32 characters long");
        }
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SecretKey));
    }
}

public sealed class JwtTokens(JwtOptions options, TimeProvider time)
{
    public (string Token, DateTimeOffset ExpiresAt) Issue(User user)
    {
        var now = time.GetUtcNow();
        var expires = now.AddHours(options.LifetimeHours);
        var token = new JwtSecurityToken(
            JwtOptions.Issuer,
            JwtOptions.Audience,
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim("name", user.DisplayName),
                new Claim("role", user.Role),
            ],
            notBefore: now.UtcDateTime,
            expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(options.SigningKey(), SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    /// <summary>
    /// Whether a signed, unexpired token still speaks for a user: the user exists and has the role
    /// the token claims. Without this check a deleted administrator keeps admin rights until the
    /// token expires (Jwt:LifetimeHours).
    /// </summary>
    public static async Task<bool> IsCurrentAsync(ClaimsPrincipal principal, AppDbContext db)
    {
        if (!Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id))
        {
            return false;
        }
        var role = principal.FindFirstValue("role");
        return await db.Users.AnyAsync(u => u.Id == id && u.Role == role);
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid UserId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? throw new InvalidOperationException("token without sub"));
}
