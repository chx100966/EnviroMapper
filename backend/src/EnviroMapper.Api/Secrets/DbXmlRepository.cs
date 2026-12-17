using System.Xml.Linq;
using EnviroMapper.Api.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Options;

namespace EnviroMapper.Api.Secrets;

/// <summary>
/// Keeps the Data Protection key ring in the app database (table data_protection_keys), so every
/// API instance and every restart decrypts the same secrets.
/// </summary>
public sealed class DbXmlRepository(IServiceScopeFactory scopes) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return db.DataProtectionKeys.Select(k => k.Xml).ToList().Select(XElement.Parse).ToList();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.DataProtectionKeys.Add(new DataProtectionKey { FriendlyName = friendlyName, Xml = element.ToString(SaveOptions.DisableFormatting) });
        db.SaveChanges();
    }
}

public static class DataProtectionSetup
{
    /// <summary>
    /// Data Protection with the key ring in the database. shortcut: the ring itself is not
    /// encrypted here, so a full database dump holds both keys and secrets; in AWS protect it
    /// with KMS (ProtectKeysWith… via the ECS task role, infra task) before production.
    /// </summary>
    public static IServiceCollection AddEnviroMapperDataProtection(this IServiceCollection services)
    {
        services.AddDataProtection().SetApplicationName("EnviroMapper");
        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp =>
            new ConfigureOptions<KeyManagementOptions>(o => o.XmlRepository = new DbXmlRepository(sp.GetRequiredService<IServiceScopeFactory>())));
        return services;
    }
}
