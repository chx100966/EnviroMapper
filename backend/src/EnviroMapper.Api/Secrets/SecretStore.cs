using EnviroMapper.Api.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Secrets;

public sealed record SecretInfo(string Hint, DateTimeOffset UpdatedAt);

/// <summary>
/// Secrets set in the app, encrypted in the database (table secrets) with Data Protection, never
/// in environment variables or config files. Values are decrypted only in memory when used, and
/// are never logged or returned by the API (only their mask, SecretInfo).
/// </summary>
public sealed class SecretStore(AppDbContext db, IDataProtectionProvider protection, TimeProvider time)
{
    public const string AiApiKey = "ai.api_key";

    private readonly IDataProtector protector = protection.CreateProtector("EnviroMapper.Secrets.v1");

    /// <summary>"sk-…a1b2": the first 3 and last 4 characters; short values show nothing.</summary>
    public static string Mask(string value) => value.Length < 12 ? "••••" : $"{value[..3]}…{value[^4..]}";

    public async Task SetAsync(string name, string value, Guid? updatedBy)
    {
        var secret = await db.Secrets.FindAsync(name);
        var ciphertext = protector.Protect(value);
        if (secret is null)
        {
            db.Secrets.Add(new Data.Secret { Name = name, Ciphertext = ciphertext, Hint = Mask(value), UpdatedAt = time.GetUtcNow(), UpdatedBy = updatedBy });
        }
        else
        {
            secret.Ciphertext = ciphertext;
            secret.Hint = Mask(value);
            secret.UpdatedAt = time.GetUtcNow();
            secret.UpdatedBy = updatedBy;
        }
        await db.SaveChangesAsync();
    }

    /// <summary>The decrypted value, for the code that calls the provider; null when not set.</summary>
    public async Task<string?> GetAsync(string name)
    {
        var secret = await db.Secrets.AsNoTracking().FirstOrDefaultAsync(s => s.Name == name);
        return secret is null ? null : protector.Unprotect(secret.Ciphertext);
    }

    public async Task<SecretInfo?> InfoAsync(string name) =>
        await db.Secrets.AsNoTracking().Where(s => s.Name == name)
            .Select(s => new SecretInfo(s.Hint, s.UpdatedAt)).FirstOrDefaultAsync();

    public async Task<bool> DeleteAsync(string name) =>
        await db.Secrets.Where(s => s.Name == name).ExecuteDeleteAsync() > 0;
}
