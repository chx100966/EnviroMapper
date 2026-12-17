using EnviroMapper.Contracts;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Endpoints;
using EnviroMapper.Api.Secrets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EnviroMapper.Tests;

/// <summary>AI settings and the secret store (PRACAINYNI-100, PRACAINYNI-102).</summary>
// Tests that migrate the shared app test database must not run in parallel.
[Collection("app-db")]
public class AiSettingsTests
{
    private static AiSettingsRequest Valid() => new(
        Provider: "anthropic", EscalationModel: "claude-haiku-5-5", AgentModel: "claude-sonnet-5-5",
        EscalationEnabled: true, AgentEnabled: false, UncertaintyMin: 0.4, UncertaintyMax: 0.7,
        MaxCallsPerHour: 60, MaxCallsPerDay: 500, MonthlyBudgetUsd: 10);

    [Fact]
    public void AcceptsSensibleSettings() => Assert.Empty(AiSettingsRules.Validate(Valid(), hasKey: true));

    [Fact]
    public void RefusesUnknownProviderBadModelAndBadBand()
    {
        var errors = AiSettingsRules.Validate(
            Valid() with { Provider = "skynet", EscalationModel = "", UncertaintyMin = 0.8, UncertaintyMax = 0.5 },
            hasKey: true);
        Assert.Contains("provider", errors.Keys);
        Assert.Contains("escalationModel", errors.Keys);
        Assert.Contains("uncertaintyMax", errors.Keys);
    }

    [Fact]
    public void RefusesNegativeLimits()
    {
        var errors = AiSettingsRules.Validate(Valid() with { MaxCallsPerHour = -1, MonthlyBudgetUsd = -5 }, hasKey: true);
        Assert.Contains("maxCallsPerHour", errors.Keys);
        Assert.Contains("monthlyBudgetUsd", errors.Keys);
    }

    [Fact]
    public void EnablingAiNeedsAProviderAndAKey()
    {
        Assert.Contains("provider", AiSettingsRules.Validate(Valid() with { Provider = "none" }, hasKey: true).Keys);
        Assert.Contains("apiKey", AiSettingsRules.Validate(Valid(), hasKey: false).Keys);
        Assert.Empty(AiSettingsRules.Validate(Valid() with { EscalationEnabled = false }, hasKey: false));
    }

    [Theory]
    [InlineData("sk-ant-api03-abcdefghijklmnop1234", "sk-…1234")]
    [InlineData("short", "••••")]
    public void MasksKeepOnlyTheEnds(string value, string mask) => Assert.Equal(mask, SecretStore.Mask(value));

    private sealed class CapturingLogger(List<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
        {
            lock (lines) lines.Add(format(state, e) + e);
        }
        public void Dispose() { }
    }

    private static ServiceProvider Services(List<string> logs) =>
        new ServiceCollection()
            .AddLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(new CapturingLogger(logs)))
            .AddDbContext<AppDbContext>(o => o
                .UseNpgsql(ConnectionUrls.ToNpgsqlConnectionString(AppDbFactAttribute.Url!))
                .UseSnakeCaseNamingConvention())
            .AddSingleton(TimeProvider.System)
            .AddScoped<SecretStore>()
            .AddEnviroMapperDataProtection()
            .BuildServiceProvider();

    [AppDbFact]
    public async Task SecretsAreEncryptedAtRestAndNeverLogged()
    {
        var logs = new List<string>();
        var plain = $"sk-test-{Guid.NewGuid():N}";
        await using (var sp = Services(logs))
        {
            await using var scope = sp.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();
            var store = scope.ServiceProvider.GetRequiredService<SecretStore>();
            await store.SetAsync("test.key", plain, updatedBy: null);
            Assert.Equal(plain, await store.GetAsync("test.key"));
            var info = await store.InfoAsync("test.key");
            Assert.Equal(SecretStore.Mask(plain), info!.Hint);

            var row = await db.Secrets.AsNoTracking().SingleAsync(s => s.Name == "test.key");
            Assert.DoesNotContain(plain, row.Ciphertext);
        }

        // A new provider (as after a restart) reads the key ring from the database and decrypts.
        await using (var sp = Services(logs))
        {
            await using var scope = sp.CreateAsyncScope();
            Assert.Equal(plain, await scope.ServiceProvider.GetRequiredService<SecretStore>().GetAsync("test.key"));
            Assert.True(await scope.ServiceProvider.GetRequiredService<SecretStore>().DeleteAsync("test.key"));
        }

        Assert.NotEmpty(logs);
        Assert.DoesNotContain(logs, l => l.Contains(plain, StringComparison.Ordinal));
    }
}
